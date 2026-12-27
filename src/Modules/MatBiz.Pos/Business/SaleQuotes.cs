using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pos;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Texts;

namespace MatBiz.Pos.Business;

/// <summary>
/// Makes the receipt of a basket: prices, tax and sums come from the core of the documents, never from the browser. Refuses what a till cannot sell instead of dropping it: used goods
/// (their margin tax needs an invoice), items that are gone or have no price.
/// </summary>
internal sealed class SaleQuotes(PosScope scope, RegisterService registers)
{
    /// <summary>The most lines of a sale.</summary>
    public const int MostLines = 200;

    /// <summary>A basket as a receipt.</summary>
    /// <param name="Input">What the core of the documents gets; every line has an id.</param>
    /// <param name="Problems">What stops the sale, by line (null: the whole sale).</param>
    public sealed record Basket(DocumentInput Input, IReadOnlyList<(Guid? Line, string Code, string Text)> Problems);

    /// <summary>The receipt of <paramref name="sale"/>, not saved.</summary>
    /// <exception cref="BizException"><c>no_lines</c>, <c>too_many</c>, <c>invalid_quantity</c>, <c>invalid_amount</c>, <c>invalid_discount</c>, <c>not_found</c>, <c>contact_locked</c>.</exception>
    public async Task<Basket> BasketAsync(PosSaleInput sale, CancellationToken ct)
    {
        var lines = sale.Lines ?? [];
        if (lines.Count == 0)
        {
            throw PosScope.At("no_lines", "pos.Error.NoLines", nameof(sale.Lines));
        }

        if (lines.Count > MostLines)
        {
            throw PosScope.At("too_many", "pos.Error.TooManyLines", nameof(sale.Lines), MostLines);
        }

        var editor = scope.Service<IDocumentEditor>();
        var taxes = scope.Service<ITaxProfiles>();
        var profile = await taxes.ForCompanyAsync(ct);
        var input = await editor.NewAsync(PosNames.Receipt, new DocumentDefaults(PriceMode.Gross), ct);
        if (await CustomerAsync(sale.ContactId, ct) is { } customer)
        {
            input = await editor.ApplyContactAsync(PosNames.Receipt, input, customer.AppId, ct: ct);
        }

        // whoever stands at the till takes the goods here: the tax is the one of the country, whatever country the customer is from
        input = input with
        {
            TaxCase = TaxEngine.Suggest(profile, await taxes.SituationAsync(TaxDirection.Output, null, ct: ct)),
            ExemptionReason = null,
            Language = BizLanguages.Normalize((await scope.CompanyAsync(ct)).Language),
            PriceMode = PriceMode.Gross,
            PaymentTermDays = 0,
            CashDiscountPercent = 0m,
            CashDiscountDays = 0,
            DueDate = null,
            ShippingAddress = null,
        };

        var items = await scope.ItemsAsync(lines.Select(l => l.ItemId), ct);
        var used = await registers.UsedAsync([.. items.Keys], ct);
        var problems = new List<(Guid?, string, string)>();
        var made = new List<DocumentLineInput>();
        foreach (var line in lines)
        {
            Check(line);
            var id = Guid.CreateVersion7();
            void Problem(string code, string key, params object[] args) => problems.Add((id, code, Text.T(key, args)));
            if (items.GetValueOrDefault(line.ItemId) is not { } item)
            {
                Problem("unknown_item", "pos.Error.ItemUnknown");
                made.Add(new DocumentLineInput { Id = id, ItemId = null, Name = Text.T("pos.Key.Gone"), Quantity = line.Quantity });
                continue;
            }

            if (item.Status != ItemStatus.Active)
            {
                Problem("item_inactive", "pos.Error.ItemInactive");
            }

            if (used.Contains(item.AppId))
            {
                Problem("used_item", "pos.Error.UsedItem");
            }

            var row = await editor.ResolveLineAsync(PosNames.Receipt, input, line.ItemId, line.Quantity, line.UnitPrice, ct);
            if (row.PriceMissing)
            {
                Problem("price_missing", "pos.Error.PriceMissing");
            }

            made.Add(row with { Id = id, Quantity = line.Quantity, DiscountPercent = line.DiscountPercent, Description = null, Extensions = line.Extensions });
        }

        return new Basket(input with { Lines = made }, problems);
    }

    /// <summary>The customer of a sale: the one named, else the one of the settings, else none.</summary>
    public async Task<ContactRef?> CustomerAsync(Guid? named, CancellationToken ct)
    {
        var contacts = scope.Service<IContactReader>();
        if (named is { } id)
        {
            var contact = contacts.Available ? await contacts.FindAsync(id, ct) : null;
            return contact switch
            {
                null => throw PosScope.At("not_found", "pos.Error.ContactNotFound", nameof(PosSaleInput.ContactId)),
                { Status: ContactStatus.Locked } => throw PosScope.At("contact_locked", "pos.Error.ContactLocked", nameof(PosSaleInput.ContactId)),
                _ => contact,
            };
        }

        return await DefaultCustomerAsync(ct) is { Status: not ContactStatus.Locked } standard ? standard : null;
    }

    /// <summary>The customer whose number stands in the settings; null for none.</summary>
    public async Task<ContactRef?> DefaultCustomerAsync(CancellationToken ct)
    {
        var contacts = scope.Service<IContactReader>();
        return scope.Settings.Get(PosModule.DefaultContactKey)?.Trim() is { Length: > 0 } number && contacts.Available
            ? (await contacts.SearchAsync(number, max: 20, ct: ct)).FirstOrDefault(c => string.Equals(c.Number, number, StringComparison.OrdinalIgnoreCase))
            : null;
    }

    /// <summary>What <paramref name="sale"/> would be, with everything that stops it; nothing is saved. Its payments stand, <paramref name="typed"/> is still being typed.</summary>
    public async Task<PosQuoteDto> QuoteAsync(PosSaleInput sale, PosTenderInput? typed, CancellationToken ct)
    {
        var basket = await BasketAsync(sale, ct);
        var draft = await scope.Service<IDocuments>().CalculateAsync(PosNames.Receipt, basket.Input, ct);
        var fields = await scope.Service<IDocumentEditor>().LineFieldsAsync(PosNames.Receipt, null, basket.Input, ct);
        var problems = basket.Problems.Concat(draft.Problems.Where(p => p.Blocking && !basket.Problems.Any(b => b.Line == p.LineId && b.Line is not null)).Select(p => (Line: p.LineId, p.Code, p.Text))).ToList();
        for (var i = 0; i < fields.Count && i < basket.Input.Lines.Count; i++)
        {
            // a number somebody has to name (a serial number, a batch): the issue would refuse it, the till says so before
            problems.AddRange(fields[i].Where(f => f.Field.Required && string.IsNullOrWhiteSpace(f.Field.Value)).Select(f => (basket.Input.Lines[i].Id, "required", Text.T("pos.Error.FieldRequired", f.Field.Title))));
        }

        var asked = basket.Input.Lines.Select((l, i) =>
        {
            var row = draft.Lines.FirstOrDefault(d => d.Id == l.Id);
            return new PosQuoteLineDto
            {
                ItemId = sale.Lines[i].ItemId,
                ItemNumber = l.ItemNumber,
                Name = l.Name ?? string.Empty,
                Unit = l.Unit,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                IsTyped = sale.Lines[i].UnitPrice is not null,
                DiscountPercent = l.DiscountPercent,
                TaxPercent = row?.TaxPercent ?? 0m,
                Amount = row?.Amount ?? 0m,
                Fields = i < fields.Count ? fields[i] : [],
                Problems = [.. problems.Where(p => p.Line == l.Id).Select(p => p.Text).Distinct(StringComparer.Ordinal)],
            };
        }).ToList();
        var payable = draft.Totals.Payable;
        var standing = sale.Payments ?? [];
        IReadOnlyList<PosTenderInput> given = typed is null ? standing : [.. standing, typed];
        var paid = PosMath.Settle(Math.Max(payable, 0m), Parts(given), CashStep(draft.Currency));
        return new PosQuoteDto
        {
            Currency = draft.Currency,
            Lines = asked,
            Net = draft.Totals.Net,
            Tax = draft.Totals.Tax,
            Rounding = draft.Totals.Rounding,
            Total = payable,
            Taxes = TaxesOf(draft),
            Notes = NotesOf(draft),
            Missing = paid.Missing,
            Change = paid.Change,
            Suggestions = PosMath.Suggest(Math.Max(payable, 0m) - standing.Sum(p => p.Amount)),
            PaymentProblem = given.Count > 0 && paid.Problem != TenderProblem.None ? Refusal(paid, draft.Currency).Say() : null,
            Problems = [.. problems.Where(p => p.Line is null).Select(p => p.Text).Distinct(StringComparer.Ordinal)],
            CanPay = problems.Count == 0,
        };
    }

    /// <summary>What the sale names as money, as the arithmetic takes it.</summary>
    public static List<TenderPart> Parts(IReadOnlyList<PosTenderInput>? payments) => [.. (payments ?? []).Select(p => new TenderPart(p.Kind, p.Amount))];

    /// <summary>The smallest coin: the one of the currency of the receipt, which is rounded by it too, whatever the country of the company.</summary>
    public static decimal CashStep(string currency) => TaxProfiles.CashRoundingOf(currency);

    /// <summary>The words for money that does not fit.</summary>
    public (string Code, string Key, object[] Args) Refusal(TenderResult paid, string currency) => paid.Problem switch
    {
        TenderProblem.TooLittle => ("too_little", "pos.Error.TooLittle", [PosScope.Money(paid.Missing, currency, scope.Actor.Language)]),
        TenderProblem.TooMuch => ("too_much", "pos.Error.TooMuch", []),
        TenderProblem.Coins => ("coins", "pos.Error.Coins", [PosScope.Money(CashStep(currency), currency, scope.Actor.Language)]),
        _ => ("invalid_amount", "pos.Error.Amount", []),
    };

    /// <summary>Net and tax per case and rate of a receipt.</summary>
    public static List<PosTaxDto> TaxesOf(DocumentDto receipt) =>
        [.. receipt.Totals.TaxLines.Select(t => new PosTaxDto(t.TaxCase, t.Label, t.Percent, t.Net, t.Tax, t.Gross))];

    /// <summary>What the tax cases say on a receipt.</summary>
    public static List<string> NotesOf(DocumentDto receipt) => [.. receipt.Notes.Select(n => n.Text).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal)];

    private static void Check(PosSaleLineInput line)
    {
        if (line.Quantity <= 0m || line.Quantity > 1_000_000m)
        {
            throw PosScope.At("invalid_quantity", "pos.Error.Quantity", nameof(line.Quantity));
        }

        if (line.UnitPrice is { } price)
        {
            PosScope.Cash(price, nameof(line.UnitPrice));
        }

        if (line.DiscountPercent is < 0m or > 100m)
        {
            throw PosScope.At("invalid_discount", "pos.Error.Discount", nameof(line.DiscountPercent));
        }
    }
}

/// <summary>Words of a refusal.</summary>
internal static class RefusalWords
{
    /// <summary>The sentence in the language of the one who reads it.</summary>
    public static string Say(this (string Code, string Key, object[] Args) refusal) => Text.T(refusal.Key, refusal.Args);
}
