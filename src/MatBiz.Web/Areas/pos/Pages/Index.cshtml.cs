using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages;

/// <summary>
/// The till (<c>/pos?register=</c>): opening it, then the basket. The script keeps the basket in the browser and asks this page for every figure; <c>Pay</c> sells with the key of the
/// basket, so that the same basket sent again is the same sale.
/// </summary>
[RequireRight(PosRights.Sell)]
public sealed class IndexModel(RegisterService registers, ShiftService shifts, SaleService sales, IBizHost host) : PosPage(host)
{
    /// <summary>The id a new shift gets: the form sent twice opens one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public Guid RegisterId { get; set; }

    [BindProperty]
    public string? OpeningCash { get; set; }

    /// <summary>The tills in use.</summary>
    public IReadOnlyList<PosRegisterDto> Registers { get; private set; } = [];

    /// <summary>The till of the page; null when there is none.</summary>
    public PosRegisterDto? Register { get; private set; }

    /// <summary>Its open shift; null while it is closed.</summary>
    public PosShiftDto? Shift { get; private set; }

    /// <summary>The quick keys that can be sold, by their group.</summary>
    public IReadOnlyList<IGrouping<string, PosKeyDto>> Keys { get; private set; } = [];

    /// <summary>Whether the receipts are only practice.</summary>
    public bool IsPractice { get; private set; }

    /// <summary>Whether the settings name a customer that cannot be used.</summary>
    public bool IsDefaultContactLost { get; private set; }

    /// <summary>Whether the till asks who buys.</summary>
    public bool AsksCustomer => sales.AsksCustomer;

    public Task<IActionResult> OnGetAsync(Guid? register, CancellationToken ct) => ShowAsync(register, ct);

    public Task<IActionResult> OnPostOpenAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await shifts.OpenAsync(RegisterId, new PosOpenInput(Typed(OpeningCash, nameof(OpeningCash)), Key == Guid.Empty ? null : Key), ct);
            return Redirect(PosView.Till(RegisterId));
        },
        () => ShowAsync(RegisterId, ct));

    /// <summary>Items by number, GTIN or name; <c>exact</c> says that the text is the number or the GTIN of the first one.</summary>
    public async Task<IActionResult> OnGetSearchAsync(string? q, CancellationToken ct)
    {
        var text = q?.Trim() ?? string.Empty;
        var found = await sales.SearchItemsAsync(text, ct: ct);
        return new JsonResult(new
        {
            exact = found.Count > 0 && (string.Equals(found[0].Number, text, StringComparison.OrdinalIgnoreCase) || string.Equals(found[0].Gtin, text, StringComparison.Ordinal)),
            items = found.Select(i => new { id = i.AppId, number = i.Number, name = i.Name }),
        });
    }

    /// <summary>What the basket costs, and the change.</summary>
    public Task<IActionResult> OnPostQuoteAsync(string? cart, CancellationToken ct) => AnswerAsync(async () =>
    {
        var basket = TillCart.Read(cart);
        var input = basket.ToInput(Language) with { Total = null };
        var quote = await sales.QuoteAsync(input, basket.ToTyped(Language), ct);
        string Money(decimal amount) => PosView.Money(amount, quote.Currency);
        return new
        {
            total = quote.Total,
            totalText = Money(quote.Total),
            dueText = Money(Math.Max(quote.Total - input.Payments.Sum(p => p.Amount), 0m)),
            missing = DocumentFormat.Amount(quote.Missing, Language),
            isMissing = quote.Missing > 0m,
            changeText = Money(quote.Change),
            hasChange = quote.Change > 0m,
            roundingText = quote.Rounding == 0m ? null : Money(quote.Rounding),
            paymentProblem = quote.PaymentProblem,
            canPay = quote.CanPay,
            problems = quote.Problems,
            suggestions = quote.Suggestions.Select(s => new { text = Money(s), value = DocumentFormat.Amount(s, Language) }),
            taxes = quote.Taxes.Where(t => t.Tax != 0m).Select(t => new { label = Text.T("pos.Basket.Tax", DocumentFormat.PercentSign(t.Percent, Language)), text = Money(t.Tax) }),
            lines = quote.Lines.Select(l => new
            {
                name = l.Name,
                number = l.ItemNumber,
                quantity = DocumentFormat.Quantity(l.Quantity, Language),
                price = DocumentFormat.Price(l.UnitPrice, Language),
                how = DocumentFormat.QuantityUnit(l.Quantity, l.Unit, Language) + " \u00d7 " + Money(l.UnitPrice)
                    + (l.DiscountPercent == 0m ? string.Empty : " \u2212 " + DocumentFormat.PercentSign(l.DiscountPercent, Language)),
                amountText = Money(l.Amount),
                problems = l.Problems,
                fields = l.Fields.Select(f => new { key = f.Key, title = f.Field.Title, type = f.Field.Type, value = f.Field.Value, options = f.Field.Options, required = f.Field.Required, hint = f.Field.Hint }),
            }),
        };
    });

    /// <summary>Sells the basket. The same <paramref name="key"/> with the same basket answers with the same sale.</summary>
    public Task<IActionResult> OnPostPayAsync(string? cart, string? key, CancellationToken ct) => AnswerAsync(async () =>
    {
        var sale = await sales.CompleteAsync(TillCart.Read(cart).ToInput(Language), key ?? string.Empty, ct);
        return new
        {
            id = sale.Id,
            number = sale.Number,
            totalText = PosView.Money(sale.Total, sale.Currency),
            changeText = PosView.Money(sale.Change, sale.Currency),
            hasChange = sale.Change > 0m,

            // the words may come from somebody else (a till handed over with a sale without an answer): only a receipt that opens is offered
            receipt = await sales.MayPrintAsync(sale.Id, ct) ? PosView.OwnReceipt(sale.Id) : null,
        };
    });

    /// <summary>The receipt of a sale, for whoever sold it or may read all of them.</summary>
    public Task<IActionResult> OnGetReceiptAsync(Guid id, CancellationToken ct) => ReceiptAsync(sales, id, ct);

    /// <summary>An answer for the script: what a service refuses is said with its code, so that the script knows that nothing was sold.</summary>
    private async Task<IActionResult> AnswerAsync(Func<Task<object>> action)
    {
        try
        {
            return new JsonResult(await action(), BizJson.Options);
        }
        catch (BizException ex)
        {
            return new JsonResult(new { code = ex.Code, detail = Text.T(ex.TextKey, [.. ex.Args]) }, BizJson.Options)
            {
                StatusCode = ex.Code == "forbidden" ? StatusCodes.Status403Forbidden : StatusCodes.Status422UnprocessableEntity,
            };
        }
    }

    private async Task<IActionResult> ShowAsync(Guid? register, CancellationToken ct)
    {
        Registers = [.. (await registers.ListAsync(ct)).Where(r => r.IsActive)];

        // without one in the address: the one that is open, else the first
        Register = register is { } id
            ? Registers.FirstOrDefault(r => r.Id == id)
            : Registers.FirstOrDefault(r => r.OpenShiftId is not null) ?? (Registers.Count > 0 ? Registers[0] : null);
        if (register is not null && Register is null)
        {
            return NotFound();
        }

        IsPractice = await sales.IsPracticeAsync(ct);
        IsDefaultContactLost = await sales.IsDefaultContactLostAsync(ct);
        if (Register is null)
        {
            return Page();
        }

        RegisterId = Register.Id;
        if (Register.OpenShiftId is not null)
        {
            Shift = await shifts.CurrentAsync(Register.Id, ct);
            Keys = [.. (await registers.KeysAsync(Register.Id, ct)).Where(k => k.IsSellable).GroupBy(k => k.Group ?? string.Empty, StringComparer.OrdinalIgnoreCase)];
        }
        else
        {
            Key = Key == Guid.Empty ? Guid.CreateVersion7() : Key;
            OpeningCash ??= DocumentFormat.Amount(Register.LastCounted ?? 0m, Language);
        }

        return Page();
    }
}
