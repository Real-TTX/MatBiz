using System.Globalization;
using MatBiz.Bank;
using MatBiz.Bank.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Domain.Banking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>
/// Reads a statement file (<c>/bank/Import</c>) in three steps: account and file, then what is in it with the columns of a CSV file to confirm, then the import. Between the
/// steps the file waits in the installation for an hour; nothing is stored before the last one.
/// </summary>
[RequireRight(BankRights.Import)]
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class ImportModel(BankAccountService accounts, StatementImportService imports, IBizHost host) : BankPage(host)
{
    /// <summary>The columns a person can choose, in their order on the page. Several columns of a purpose stay together when the file said so.</summary>
    private static readonly string[] Columns =
    [
        nameof(CsvMappingDto.BookingDate), nameof(CsvMappingDto.Amount), nameof(CsvMappingDto.Debit), nameof(CsvMappingDto.Credit), nameof(CsvMappingDto.Name), nameof(CsvMappingDto.Payee), nameof(CsvMappingDto.Iban),
        nameof(CsvMappingDto.Purpose), nameof(CsvMappingDto.ValueDate), nameof(CsvMappingDto.Reference), nameof(CsvMappingDto.Currency), nameof(CsvMappingDto.DebitCreditMark),
    ];

    /// <summary>The account.</summary>
    [BindProperty(SupportsGet = true, Name = "account")]
    public Guid? Account { get; set; }

    /// <summary>The name of the file that waits.</summary>
    [BindProperty(SupportsGet = true, Name = "token")]
    public string? Token { get; set; }

    /// <summary>The file (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    /// <summary>The accounts to choose from.</summary>
    public IReadOnlyList<Choice> Accounts { get; private set; } = [];

    /// <summary>The name of the chosen account.</summary>
    public string AccountName { get; private set; } = string.Empty;

    /// <summary>What is in the file: the second step; null in the first.</summary>
    public StatementPreviewDto? Preview { get; private set; }

    /// <summary>The columns of the file to choose from.</summary>
    public IReadOnlyList<Choice> Headers { get; private set; } = [];

    /// <summary>The fields with the column each has now.</summary>
    public IReadOnlyList<(string Field, string Value)> Fields { get; private set; } = [];

    /// <summary>The limit of a file in MB.</summary>
    public static int MaxSizeMb => StatementLimits.Bytes / 1024 / 1024;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (Token is null)
            {
                return await FirstAsync(ct);
            }

            return await ShowAsync(await imports.PreviewAsync(Account ?? Guid.Empty, Token, ct: ct), ct);
        },
        () => FirstAsync(ct));

    /// <summary>The first step: the file comes in and waits.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (Upload is not { Length: > 0 } file)
            {
                throw new BizException("required", "bank.Error.FileRequired") { Field = "file" };
            }

            if (Account is not { } account)
            {
                throw new BizException("required", "bank.Error.AccountRequired") { Field = "account" };
            }

            if (file.Length > StatementLimits.Bytes)
            {
                throw new BizException("too_large", StatementProblem.TooLarge) { Field = "file" };
            }

            using var content = new MemoryStream((int)file.Length);
            await file.CopyToAsync(content, ct);
            var preview = await imports.PreviewAsync(account, content.ToArray(), file.FileName, ct: ct);
            if (preview.Token is { } token)
            {
                return Redirect($"{BankModule.ImportPage}?account={account:D}&token={token}");
            }

            // nothing of it can be read: another file is the only way on
            foreach (var problem in preview.Problems.Take(3))
            {
                AddError("file", problem.Text);
            }

            return await FirstAsync(ct);
        },
        () => FirstAsync(ct));

    /// <summary>The second step again with other columns.</summary>
    public Task<IActionResult> OnPostColumnsAsync(CancellationToken ct) => RunAsync(
        async () => await ShowAsync(await imports.PreviewAsync(Account ?? Guid.Empty, Token, await MappingAsync(ct), ct), ct),
        () => FirstAsync(ct));

    /// <summary>The last step.</summary>
    public Task<IActionResult> OnPostImportAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var mapping = await MappingAsync(ct);
            var done = await imports.ImportAsync(Account ?? Guid.Empty, new StatementImportInput(Token, mapping), ct);
            Flash(done.Added == 0 ? Text.T("bank.Flash.Imported.None") : Text.T(done.Matched == 0 ? "bank.Flash.Imported" : "bank.Flash.Imported.Matched", done.Added, done.Matched));
            return Redirect(Has(BankRights.Read) ? $"{BankModule.Pages}?account={Account:D}" : "/");
        },
        async () =>
        {
            try
            {
                return await ShowAsync(await imports.PreviewAsync(Account ?? Guid.Empty, Token, await MappingAsync(ct), ct), ct);
            }
            catch (BizException)
            {
                // the file is gone
                return await FirstAsync(ct);
            }
        });

    private async Task<IActionResult> FirstAsync(CancellationToken ct)
    {
        (Token, Preview) = (null, null);
        await NamesAsync(ct);
        return Accounts.Count == 0 ? Leave(BankModule.Pages) : Page();
    }

    private async Task<IActionResult> ShowAsync(StatementPreviewDto preview, CancellationToken ct)
    {
        Preview = preview;
        await NamesAsync(ct);
        Headers = [new Choice(string.Empty, Text.T("bank.Map.None")), .. preview.Headers.Select((h, i) => new Choice(i.ToString(CultureInfo.InvariantCulture), string.IsNullOrWhiteSpace(h) ? Text.T("bank.Map.Column", i + 1) : h))];
        var m = preview.Mapping ?? new CsvMappingDto();
        Fields = [.. Columns.Select(c => (c, Value(m, c)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty))];
        return Page();
    }

    private async Task NamesAsync(CancellationToken ct)
    {
        // whoever may only import sees the names of the accounts, nothing else of them
        Accounts = [.. (await accounts.ChoicesAsync(ct)).Select(a => new Choice(a.Id.ToString("D"), a.Name))];
        Account = Accounts.Any(a => a.Value == Account?.ToString("D")) ? Account : Accounts.Count > 0 && Guid.TryParse(Accounts[0].Value, CultureInfo.InvariantCulture, out var first) ? first : null;
        AccountName = Accounts.FirstOrDefault(a => a.Value == Account?.ToString("D"))?.Label ?? string.Empty;
    }

    /// <summary>The columns as the form says them; null when it has none (a file that is no CSV).</summary>
    private async Task<CsvMappingDto?> MappingAsync(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        if (!form.ContainsKey(nameof(CsvMappingDto.BookingDate)))
        {
            return null;
        }

        int? Of(string field) => int.TryParse(form[field], NumberStyles.None, CultureInfo.InvariantCulture, out var column) ? column : null;
        var purpose = Of(nameof(CsvMappingDto.Purpose));

        // the page shows the first column of the purpose and does not ask for the one that says whether a booking is final: what the headers named beside them stays
        var said = (await imports.PreviewAsync(Account ?? Guid.Empty, Token, ct: ct)).Mapping;
        return new CsvMappingDto
        {
            BookingDate = Of(nameof(CsvMappingDto.BookingDate)),
            ValueDate = Of(nameof(CsvMappingDto.ValueDate)),
            Amount = Of(nameof(CsvMappingDto.Amount)),
            Debit = Of(nameof(CsvMappingDto.Debit)),
            Credit = Of(nameof(CsvMappingDto.Credit)),
            DebitCreditMark = Of(nameof(CsvMappingDto.DebitCreditMark)),
            Name = Of(nameof(CsvMappingDto.Name)),
            Payee = Of(nameof(CsvMappingDto.Payee)),
            Iban = Of(nameof(CsvMappingDto.Iban)),
            Purpose = purpose is not { } first ? [] : said?.Purpose is { Count: > 1 } several && several[0] == first ? several : [first],
            Currency = Of(nameof(CsvMappingDto.Currency)),
            Reference = Of(nameof(CsvMappingDto.Reference)),
            Status = said?.Status,
            InvertSign = form["InvertSign"].Any(v => v == "true"),
        };
    }

    private static int? Value(CsvMappingDto m, string column) => column switch
    {
        nameof(CsvMappingDto.BookingDate) => m.BookingDate,
        nameof(CsvMappingDto.Amount) => m.Amount,
        nameof(CsvMappingDto.Debit) => m.Debit,
        nameof(CsvMappingDto.Credit) => m.Credit,
        nameof(CsvMappingDto.Name) => m.Name,
        nameof(CsvMappingDto.Payee) => m.Payee,
        nameof(CsvMappingDto.Iban) => m.Iban,
        nameof(CsvMappingDto.Purpose) => m.Purpose.Count > 0 ? m.Purpose[0] : null,
        nameof(CsvMappingDto.ValueDate) => m.ValueDate,
        nameof(CsvMappingDto.Reference) => m.Reference,
        nameof(CsvMappingDto.Currency) => m.Currency,
        nameof(CsvMappingDto.DebitCreditMark) => m.DebitCreditMark,
        _ => null,
    };
}
