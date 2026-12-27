using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Texts;

namespace MatBiz.Purchasing.Business;

/// <summary>What the tax of a paper is for the company that got it.</summary>
/// <param name="Case">Our tax case.</param>
/// <param name="RateClass">The class of its rate.</param>
/// <param name="Percent">The rate of our decision (what the company owes itself at a reverse charge, whatever the paper says).</param>
/// <param name="IsCost">The tax on the paper is no input tax (that of another country, or of any country for a small business): it is part of what the thing costs.</param>
internal sealed record PaperTax(string Case, string RateClass, decimal Percent, bool IsCost);

/// <summary>An item of ours a line of a paper is about.</summary>
/// <param name="Id">The item.</param>
/// <param name="Number">Its number.</param>
internal sealed record PaperItem(Guid Id, string Number);

/// <summary>
/// Turns what was read of a file into the draft of a document (W-04). The amounts of the supplier are kept as they are (<c>StatedAmount</c>, <c>Stated</c>);
/// what does not add up is left to the core to name. Pure: the service brings supplier, items and tax profile.
/// </summary>
internal static class InvoiceMapping
{
    /// <summary>The most lines a document of the core has.</summary>
    private const int MostLines = 1000;

    private const int QuantityPlaces = 3;

    /// <summary>The document type of what was read.</summary>
    public static string TypeOf(ReadInvoiceDto? read) => read?.Kind == ReadInvoiceKind.CreditNote ? PurchasingDocuments.CreditNote : PurchasingDocuments.Invoice;

    /// <summary>
    /// <paramref name="input"/> (a new document, with its supplier when one was found) with what <paramref name="read"/> says.
    /// </summary>
    /// <param name="input">The document so far.</param>
    /// <param name="read">What was read.</param>
    /// <param name="profile">The tax profile of the company.</param>
    /// <param name="smallBusiness">The company takes no input tax (section 19 UStG).</param>
    /// <param name="items">Our items of the lines, by their place.</param>
    /// <param name="language">The language of the texts MatBiz writes into the draft.</param>
    public static DocumentInput Onto(
        DocumentInput input, ReadInvoiceDto read, TaxProfile profile, bool smallBusiness, IReadOnlyDictionary<int, PaperItem> items, string language)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(profile);
        var date = read.InvoiceDate ?? input.DocumentDate;
        DateOnly? supplyTo = read.SupplyDateTo is { } to && read.SupplyDate is { } from && to > from ? to : null;
        var supply = SupplyDay.Of(date ?? DateOnly.MinValue, read.SupplyDate, supplyTo);
        var noInputTax = smallBusiness || IsForeign(read.Seller, profile);
        PaperTax TaxOf(string? category, decimal percent) => (read.IsTaxOpen && IsUnknownTax(category, percent)) || (!read.Exact && IsUntaxed(category, percent) && !IsInland(read.Seller, profile))
            ? SuggestedOf(input.TaxCase, profile, supply)
            : InvoiceMapping.TaxOf(category, percent, profile, supply, noInputTax);

        var lines = LinesOf(read, items, TaxOf, language, out var discount);
        var result = input with
        {
            DocumentDate = date,
            SupplyDate = read.SupplyDate,
            SupplyDateTo = supplyTo,
            DueDate = read.DueDate,
            PaymentTermDays = read.DueDate is { } due && date is { } start ? Math.Clamp(due.DayNumber - start.DayNumber, 0, 3650) : input.PaymentTermDays,
            CashDiscountPercent = read.CashDiscountPercent,
            CashDiscountDays = read.CashDiscountPercent > 0m ? read.CashDiscountDays : 0,
            Currency = read.Currency is { Length: 3 } currency && currency.All(char.IsAsciiLetter) ? currency : input.Currency,
            PriceMode = PriceMode.Net,
            TaxCase = lines.Where(l => l.TaxCase is not null).GroupBy(l => l.TaxCase).OrderByDescending(g => g.Sum(l => Math.Abs(l.StatedAmount ?? 0m))).FirstOrDefault()?.Key ?? input.TaxCase,
            ExemptionReason = read.Taxes.Select(t => t.ExemptionReason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)),
            DiscountAmount = discount?.Amount,
            DiscountLabel = discount?.Label,
            Stated = StatedOf(read, TaxOf),
            Lines = lines,
        };
        return result.ContactId is null && read.Seller is { } seller ? result with { Contact = PartyOf(seller), BillingAddress = AddressOf(seller) } : result;
    }

    /// <summary>
    /// What a category of the paper (UNTDID 5305) with its rate is here. A rate of the own country is input tax; one of another country, and every one for a small
    /// business, is money that nobody gives back. A reverse charge or an intra-EU purchase is taxed at the standard rate until a person says another one:
    /// the paper names none.
    /// </summary>
    internal static PaperTax TaxOf(string? category, decimal percent, TaxProfile profile, DateOnly supply, bool noInputTax)
    {
        var self = category switch
        {
            "AE" => TaxCaseKeys.InputReverseCharge,
            "K" => TaxCaseKeys.InputIntraEu,
            _ => null,
        };
        if (self is not null && profile.Case(self) is not null && TaxEngine.Decide(profile, self, TaxRateClasses.Standard, supply).Value is { } owed)
        {
            return new PaperTax(self, TaxRateClasses.Standard, owed.Percent, false);
        }

        if (self is null && category is not ("E" or "O" or "G") && !(noInputTax && percent != 0m) && ClassOf(percent, profile, supply) is { } rateClass)
        {
            return new PaperTax(TaxCaseKeys.Input, rateClass, percent, false);
        }

        return new PaperTax(TaxCaseKeys.InputNone, TaxRateClasses.Standard, 0m, percent != 0m);
    }

    /// <summary>
    /// Whether what was guessed says nothing of the tax (C-06): no tax and no reason why. In the data of an e-invoice the category is one, a guess only has the zero it
    /// begins with.
    /// </summary>
    internal static bool IsUnknownTax(string? category, decimal percent) => percent == 0m && category is null or "" or "S";

    /// <summary>Whether a part of a guess is without tax and without a reason.</summary>
    internal static bool HasUnknownTax(ReadInvoiceDto read) => read.Lines.Count > 0
        ? read.Lines.Any(l => l.Net != 0m && IsUnknownTax(l.TaxCategory, l.TaxPercent))
        : read.Taxes.Any(t => t.Net != 0m && IsUnknownTax(t.Category, t.Percent));

    /// <summary>
    /// Whether a paper calls it exempt or an export: that is the law of the supplier's country. Of one from abroad it says nothing about the tax the buyer may owe here.
    /// </summary>
    internal static bool IsUntaxed(string? category, decimal percent) => percent == 0m && category is "E" or "G";

    /// <summary>Whether a part of a guess is called exempt or an export.</summary>
    internal static bool HasUntaxed(ReadInvoiceDto read) =>
        read.Lines.Any(l => l.Net != 0m && IsUntaxed(l.TaxCategory, l.TaxPercent)) || read.Taxes.Any(t => t.Net != 0m && IsUntaxed(t.Category, t.Percent));

    /// <summary>
    /// The tax of an amount nobody knows the tax of: what the supplier usually asks for when the buyer owes the tax (a supplier in the EU), else none. It is never input
    /// tax at 0 %, which would be a statement; a check says that it is open.
    /// </summary>
    private static PaperTax SuggestedOf(string? suggested, TaxProfile profile, DateOnly supply) =>
        suggested is TaxCaseKeys.InputReverseCharge or TaxCaseKeys.InputIntraEu && TaxEngine.Decide(profile, suggested, TaxRateClasses.Standard, supply).Value is { } owed
            ? new PaperTax(suggested, TaxRateClasses.Standard, owed.Percent, false)
            : new PaperTax(TaxCaseKeys.InputNone, TaxRateClasses.Standard, 0m, false);

    /// <summary>
    /// Whether the tax on the paper of <paramref name="seller"/> is that of another country: its VAT id says so, or its address when it names none. The rate alone
    /// does not (Cyprus has 19 % too).
    /// </summary>
    internal static bool IsForeign(ReadPartyDto? seller, TaxProfile profile) =>
        seller is not null
        && (VatId.IsPlausible(seller.VatId) ? !profile.IsInland(VatId.Country(seller.VatId)) : !string.IsNullOrWhiteSpace(seller.Country) && !profile.IsInland(seller.Country));

    /// <summary>Whether the paper says that <paramref name="seller"/> is of the own country; one that says nothing does not.</summary>
    private static bool IsInland(ReadPartyDto? seller, TaxProfile profile) =>
        seller is not null && (VatId.IsPlausible(seller.VatId) || !string.IsNullOrWhiteSpace(seller.Country)) && !IsForeign(seller, profile);

    private static string? ClassOf(decimal percent, TaxProfile profile, DateOnly supply) =>
        profile.Rates.Where(r => profile.IsInland(r.Country)).Select(r => r.RateClass).Distinct(StringComparer.Ordinal)
            .OrderBy(c => c == TaxRateClasses.Standard ? 0 : c == TaxRateClasses.Reduced ? 1 : 2)
            .FirstOrDefault(c => profile.Rate(c, supply)?.Percent == percent);

    /// <summary>The amounts of the supplier per tax case and rate of ours; of a guess only the total, to check the lines a person writes against.</summary>
    private static DocumentStatedDto? StatedOf(ReadInvoiceDto read, Func<string?, decimal, PaperTax> taxOf)
    {
        var (rounding, prepaid) = (read.Totals?.Rounding ?? 0m, read.Totals?.Prepaid ?? 0m);
        if (!read.Exact || read.Taxes.Count == 0)
        {
            // the amounts per tax of the first pages are no total of the paper: a person writes the one of the last page
            var gross = read.Totals?.Gross ?? (read is { IsPartial: false, Taxes.Count: > 0 } ? read.Taxes.Sum(t => t.Net + t.Tax) : null);
            return gross is null && rounding == 0m && prepaid == 0m ? null : new DocumentStatedDto { Gross = gross, Rounding = rounding, Prepaid = prepaid };
        }

        return new DocumentStatedDto
        {
            Taxes =
            [
                .. read.Taxes.Select(t => (Tax: taxOf(t.Category, t.Percent), Read: t))
                    .GroupBy(t => (t.Tax.Case, t.Tax.Percent))
                    .Select(g => new DocumentStatedTaxDto(
                        g.Key.Case, g.Key.Percent, g.Sum(t => t.Read.Net + (t.Tax.IsCost ? t.Read.Tax : 0m)), g.Sum(t => t.Tax.IsCost ? 0m : t.Read.Tax))),
            ],
            Rounding = rounding,
            Prepaid = prepaid,
        };
    }

    private static List<DocumentLineInput> LinesOf(
        ReadInvoiceDto read, IReadOnlyDictionary<int, PaperItem> items, Func<string?, decimal, PaperTax> taxOf, string language, out (decimal Amount, string? Label)? discount)
    {
        discount = null;

        // the tax nobody gives back has a line of its own, so the paper adds up and everybody sees it
        var lost = read.Taxes.Where(t => t.Tax != 0m && taxOf(t.Category, t.Percent).IsCost)
            .Select(t => Amount(Text.In(language, "purchasing.Import.ForeignTax", Percent(t.Percent, language)), t.Tax, taxOf(t.Category, t.Percent)))
            .ToList();
        if (read.Lines.Count == 0 || read.Lines.Count + read.Allowances.Count + lost.Count > MostLines)
        {
            // more lines than a document has, or none at all: one line per rate has the money right
            return
            [
                .. read.Taxes.Where(t => t.Net != 0m).Take(MostLines / 2)
                    .Select(t => Amount(Text.In(language, "purchasing.Import.Total", Percent(t.Percent, language)), t.Net, taxOf(t.Category, t.Percent))),
                .. lost.Take(MostLines / 2),
            ];
        }

        var lines = read.Lines.Select((l, i) => LineOf(l, i, items.GetValueOrDefault(i), taxOf(l.TaxCategory, l.TaxPercent), language)).ToList();
        var allowances = read.Allowances.Select(a => (Read: a, Tax: taxOf(a.TaxCategory, a.TaxPercent))).ToList();
        var groups = lines.Select(l => (l.TaxCase, l.RateClass)).Concat(allowances.Select(a => ((string?)a.Tax.Case, (string?)a.Tax.RateClass))).Distinct().Count();
        var discounts = allowances.Where(a => !a.Read.IsCharge).ToList();
        if (discounts.Count > 0 && groups == 1)
        {
            // one rate: the discount is the document's, so every line knows its share of it and compares with its order
            discount = (discounts.Sum(a => a.Read.Amount), string.Join(", ", discounts.Select(a => a.Read.Reason).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal)) is { Length: > 0 } label ? label : null);
            allowances.RemoveAll(a => !a.Read.IsCharge);
        }

        lines.AddRange(allowances.Select(a => Amount(
            string.IsNullOrWhiteSpace(a.Read.Reason) ? Text.In(language, a.Read.IsCharge ? "purchasing.Import.Charge" : "purchasing.Import.Discount") : a.Read.Reason!,
            a.Read.IsCharge ? a.Read.Amount : -a.Read.Amount,
            a.Tax)));
        lines.AddRange(lost);
        return lines;
    }

    private static DocumentLineInput LineOf(ReadLineDto line, int index, PaperItem? item, PaperTax tax, string language)
    {
        var (quantity, price, discount) = PriceOf(line);
        var name = FirstOf(line.Name, line.Description?.Split('\n')[0], line.SellerSku) ?? Text.In(language, "purchasing.Import.Line", index + 1);
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(line.SellerSku))
        {
            fields[PurchasingDocuments.SupplierSku] = JsonSerializer.SerializeToElement(line.SellerSku.Trim());
        }

        if (item is not null)
        {
            fields[PurchasingDocuments.CostCategory] = JsonSerializer.SerializeToElement(SupplierInvoiceTypes.GoodsCategory);
        }

        return new DocumentLineInput
        {
            Id = Guid.CreateVersion7(),
            ItemId = item?.Id,
            ItemNumber = item?.Number,
            Name = name,
            Description = line.Description is { Length: > 0 } text && text.Trim() != name ? text : null,
            Quantity = quantity,
            Unit = line.Unit,
            UnitPrice = price,
            DiscountPercent = discount,
            StatedAmount = line.Net,
            TaxCase = tax.Case,
            RateClass = tax.RateClass,
            Fields = fields.Count == 0 ? null : fields,
        };
    }

    /// <summary>
    /// Quantity, price of one unit and discount of a line as a document has them: the quantity has the sign, the discounts and extra costs the file names are in
    /// the price. Only what the file explains is put into the price: a line whose amount is something else keeps its price and is named by the core.
    /// </summary>
    internal static (decimal Quantity, decimal Price, decimal Discount) PriceOf(ReadLineDto line)
    {
        var price = line.UnitPrice / (line.PriceQuantity > 0m ? line.PriceQuantity : 1m);
        var quantity = Rounding.Commercial(line.Quantity, QuantityPlaces);
        if (price < 0m && quantity != 0m)
        {
            (price, quantity) = (-price, -quantity);
        }

        if (quantity == 0m)
        {
            // an amount without a quantity (a flat charge): one piece of it
            return line.Net == 0m ? (0m, Rounding.Commercial(price, 4), 0m) : (Math.Sign(line.Net), Math.Abs(line.Net), 0m);
        }

        var exact = price * Math.Abs(line.Quantity) * Math.Sign(quantity);
        var explained = Math.Abs(exact + line.Adjustment - line.Net) <= StatedTotals.Tolerance;
        if (!explained || StatedTotals.LineFits(line.Net, quantity, Rounding.Commercial(price, 4), 0m))
        {
            return (quantity, Rounding.Commercial(price, 4), 0m);
        }

        if (exact != 0m)
        {
            var percent = Rounding.Commercial((1m - (line.Net / exact)) * 100m, 2);
            if (percent is > 0m and <= 100m && StatedTotals.LineFits(line.Net, quantity, Rounding.Commercial(price, 4), percent))
            {
                return (quantity, Rounding.Commercial(price, 4), percent);
            }
        }

        return (quantity, Rounding.Commercial(line.Net / quantity, 4), 0m);
    }

    /// <summary>A line of one amount: one piece, taken back when the amount is below zero.</summary>
    private static DocumentLineInput Amount(string name, decimal amount, PaperTax tax) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = name,
        Quantity = amount < 0m ? -1m : 1m,
        UnitPrice = Math.Abs(amount),
        StatedAmount = amount,
        TaxCase = tax.Case,
        RateClass = tax.RateClass,
    };

    /// <summary>The supplier as the paper names it, for a draft whose supplier is none of the contacts (yet).</summary>
    internal static DocumentPartyDto PartyOf(ReadPartyDto seller) => new()
    {
        Name = seller.Name,
        Email = seller.Email,
        Country = seller.Country,
        IsBusiness = true,
        VatId = seller.VatId,
        TaxNumber = seller.TaxNumber,
    };

    internal static DocumentAddressDto AddressOf(ReadPartyDto seller) => new()
    {
        Name = seller.Name,
        Street = seller.Street,
        Street2 = seller.Street2,
        PostalCode = seller.PostalCode,
        City = seller.City,
        Country = seller.Country,
    };

    private static string Percent(decimal percent, string language) =>
        percent.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo(language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-GB" : "de-DE"));

    private static string? FirstOf(params ReadOnlySpan<string?> texts)
    {
        foreach (var text in texts)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }

        return null;
    }
}
