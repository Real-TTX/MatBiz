using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Accounting.Business;

/// <summary>What the files of the module share (K-21): the right to take them out goes with the one to read the books.</summary>
internal abstract class LedgerFile(AccountingScope scope, string type, string labelKey, params string[] columns) : IExportSource
{
    protected AccountingScope Scope => scope;

    public string Type => type;

    public string LabelKey => labelKey;

    public string Permission => AccountingRights.Export;

    public string? ListId => type;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([.. columns.Select(c => "accounting.Column." + c)]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        scope.Demand(AccountingRights.Read, AccountingRights.Export);
        await foreach (var row in ReadAsync(query, ct))
        {
            yield return row;
        }
    }

    protected abstract IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, CancellationToken ct);

    /// <summary>The time the address names, else the fiscal year of today.</summary>
    protected async Task<(DateOnly From, DateOnly To)> TimeAsync(LedgerReportService reports, ListRequest? query, CancellationToken ct)
    {
        var from = ReportLists.DayOf(query, ReportLists.From) ?? await reports.YearStartAsync(await scope.TodayAsync(ct), ct);
        return (from, ReportLists.DayOf(query, ReportLists.To) is { } to && to >= from ? to : from.AddYears(1).AddDays(-1));
    }

    protected static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    protected static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>The journal, a row for every line.</summary>
internal sealed class JournalFile(AccountingScope scope, JournalService journal) : LedgerFile(
    scope, JournalList.Id, "accounting.Journal.Title", "Number", "Date", "TaxDay", "Text", "Reference", "Source", "Account", "AccountName", "Debit", "Credit", "Tax", "PostedAt")
{
    protected override async IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var profile = await Scope.ProfileAsync(ct);
        var zone = (await Scope.CompanyAsync(ct)).TimeZone;
        await foreach (var (entry, line) in journal.LinesAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                entry.Number, Day(entry.EntryDate), Day(entry.TaxDay), entry.Text, entry.ReferenceLabel, Scope.T("accounting.Source." + entry.Source), line.Account.Number, line.Account.Name, Money(line.Debit),
                Money(line.Credit), line.TaxRole is { } role && line.TaxCase is { } taxCase ? AccountingScope.TaxLabel(new(role, taxCase, line.TaxPercent), profile, Scope.Language) : null,
                Day(DateOnly.FromDateTime(Kernel.Home.HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(entry.CreateDate, DateTimeKind.Utc)), zone))),
            ];
        }
    }
}

/// <summary>The balances.</summary>
internal sealed class BalancesFile(AccountingScope scope, LedgerReportService reports) : LedgerFile(
    scope, ReportLists.Balances, "accounting.Reports.Balances", "Account", "AccountName", "Type", "Opening", "Debit", "Credit", "Closing")
{
    protected override async IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var (from, to) = await TimeAsync(reports, query, ct);
        foreach (var row in (await reports.BalancesAsync(from, to, ct)).Accounts)
        {
            yield return [row.Number, row.Name, Scope.T("accounting.Type." + row.Type), Money(row.Opening), Money(row.Debit), Money(row.Credit), Money(row.Closing)];
        }
    }
}

/// <summary>The sheet of an account, all of its lines.</summary>
internal sealed class SheetFile(AccountingScope scope, AccountService accounts, LedgerReportService reports) : LedgerFile(
    scope, ReportLists.Ledger, "accounting.Reports.Ledger", "Date", "Number", "Text", "Reference", "Debit", "Credit", "Balance")
{
    protected override async IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var (from, to) = await TimeAsync(reports, query, ct);
        if (await accounts.ByNumberAsync(query?.Filters.GetValueOrDefault(ReportLists.Account), ct) is not { } account || await reports.LedgerAsync(account.Id, from, to, null, ct) is not { } sheet)
        {
            yield break;
        }

        yield return [Day(sheet.From), null, Scope.T("accounting.Column.Opening"), null, null, null, Money(sheet.Opening)];
        foreach (var line in sheet.Lines)
        {
            yield return [Day(line.Date), line.EntryNumber, line.Text, line.ReferenceLabel, Money(line.Debit), Money(line.Credit), Money(line.Balance)];
        }
    }
}

/// <summary>The VAT per case and rate.</summary>
internal sealed class VatFile(AccountingScope scope, LedgerReportService reports) : LedgerFile(scope, ReportLists.Vat, "accounting.Reports.Vat", "Kind", "Tax", "Base", "TaxAmount")
{
    protected override async IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var (from, to) = await TimeAsync(reports, query, ct);
        foreach (var line in (await reports.VatAsync(from, to, ct)).Lines)
        {
            yield return [Scope.T(line.IsOss ? "accounting.Vat.Oss" : "accounting.Vat." + line.Role), line.Label, line.Base is { } on ? Money(on) : null, Money(line.Tax)];
        }
    }
}

/// <summary>Revenue and expenses.</summary>
internal sealed class ResultFile(AccountingScope scope, LedgerReportService reports) : LedgerFile(scope, ReportLists.Result, "accounting.Reports.Result", "Type", "Account", "AccountName", "Amount")
{
    protected override async IAsyncEnumerable<IReadOnlyList<string?>> ReadAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var (from, to) = await TimeAsync(reports, query, ct);
        foreach (var line in (await reports.ResultAsync(from, to, ct)).Lines)
        {
            yield return [Scope.T("accounting.Type." + line.Type), line.Number, line.Name, Money(line.Amount)];
        }
    }
}
