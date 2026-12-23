using System.Globalization;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// A finding of <see cref="EInvoiceRules.Check"/>: something an e-invoice lacks or that does not add up.
/// </summary>
/// <param name="Code">The code, fixed and English (<see cref="EInvoiceFindings"/>).</param>
/// <param name="Field">The value it is about (<c>Seller.VatId</c>, <c>Totals.GrandTotal</c>); null for the whole invoice.</param>
/// <param name="TextKey">The key of its text in <see cref="EInvoiceTexts"/>.</param>
/// <param name="Args">The values of the placeholders of the text.</param>
public sealed record EInvoiceFinding(string Code, string? Field, string TextKey, IReadOnlyList<string> Args)
{
    /// <summary>The text of the finding in <paramref name="language"/> (<c>de</c>, <c>en</c>).</summary>
    public string Text(string? language) => EInvoiceTexts.For(language).Get(TextKey, [.. Args]);
}

/// <summary>The codes of <see cref="EInvoiceFinding"/>. They are contract (API, texts): never renamed.</summary>
public static class EInvoiceFindings
{
    public const string NumberMissing = "einvoice_number_missing";
    public const string DateMissing = "einvoice_date_missing";
    public const string SellerNameMissing = "einvoice_seller_name_missing";
    public const string SellerAddressMissing = "einvoice_seller_address_missing";
    public const string SellerTaxIdMissing = "einvoice_seller_tax_id_missing";
    public const string BuyerNameMissing = "einvoice_buyer_name_missing";
    public const string BuyerAddressMissing = "einvoice_buyer_address_missing";
    public const string LinesMissing = "einvoice_lines_missing";
    public const string LineTotalMismatch = "einvoice_line_total_mismatch";
    public const string AllowanceTotalMismatch = "einvoice_allowance_total_mismatch";
    public const string TaxMissing = "einvoice_tax_missing";
    public const string TaxBasisMismatch = "einvoice_tax_basis_mismatch";
    public const string TaxAmountMismatch = "einvoice_tax_amount_mismatch";
    public const string TotalsMismatch = "einvoice_totals_mismatch";
    public const string ExemptionReasonMissing = "einvoice_exemption_reason_missing";
    public const string IntraCommunityVatIdsMissing = "einvoice_intra_community_vat_ids_missing";
    public const string ReverseChargeBuyerVatIdMissing = "einvoice_reverse_charge_buyer_vat_id_missing";
    public const string OutsideScopeMixed = "einvoice_outside_scope_mixed";
    public const string BuyerReferenceMissing = "einvoice_buyer_reference_missing";
    public const string SellerContactMissing = "einvoice_seller_contact_missing";
    public const string SellerPhoneMissing = "einvoice_seller_phone_missing";
    public const string SellerEmailMissing = "einvoice_seller_email_missing";
    public const string SellerElectronicAddressMissing = "einvoice_seller_electronic_address_missing";
    public const string BuyerElectronicAddressMissing = "einvoice_buyer_electronic_address_missing";
    public const string BankAccountMissing = "einvoice_bank_account_missing";
    public const string CountryUnknown = "einvoice_country_unknown";
    public const string CurrencyUnknown = "einvoice_currency_unknown";
    public const string DeliverToAddressMissing = "einvoice_deliver_to_address_missing";
    public const string LineDiscountMismatch = "einvoice_line_discount_mismatch";
    public const string AllowanceMismatch = "einvoice_allowance_mismatch";
    public const string ExportSellerVatIdMissing = "einvoice_export_seller_vat_id_missing";
    public const string SellerTaxNumberMissing = "einvoice_seller_tax_number_missing";
    public const string LineNameMissing = "einvoice_line_name_missing";
    public const string PaymentTermsMissing = "einvoice_payment_terms_missing";

    /// <summary>Every code, for the test that each has its text.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        NumberMissing, DateMissing, SellerNameMissing, SellerAddressMissing, SellerTaxIdMissing, BuyerNameMissing, BuyerAddressMissing, LinesMissing,
        LineTotalMismatch, AllowanceTotalMismatch, TaxMissing, TaxBasisMismatch, TaxAmountMismatch, TotalsMismatch, ExemptionReasonMissing,
        IntraCommunityVatIdsMissing, ReverseChargeBuyerVatIdMissing, OutsideScopeMixed, BuyerReferenceMissing, SellerContactMissing,
        SellerPhoneMissing, SellerEmailMissing, SellerElectronicAddressMissing, BuyerElectronicAddressMissing, BankAccountMissing, CountryUnknown,
        CurrencyUnknown, DeliverToAddressMissing, LineDiscountMismatch, AllowanceMismatch, ExportSellerVatIdMissing, SellerTaxNumberMissing,
        LineNameMissing, PaymentTermsMissing,
    ];
}

/// <summary>
/// Checks an e-invoice before it is written (V-08), on its cleaned texts (<see cref="EInvoiceText"/>): the mandatory values of EN 16931 and
/// § 14 UStG (number, date, the seller's name and full address, its tax number or VAT id; the buyer's name, city and country, its postal code
/// where the country has them), countries and currency the e-invoice can name, by when or how an amount is to be paid, the sums
/// (lines, discounts with their basis and percent, tax per
/// category and rate, totals), what a category needs (an exemption reason; VAT ids for an intra-community supply, a reverse charge and an export;
/// the tax number for "not subject to VAT"), and for <see cref="EInvoiceProfile.XRechnung"/> the rules BR-DE of XRechnung 3.0 (Leitweg-ID, the
/// seller's contact with phone and e-mail, the electronic address of both sides, an account to pay to, the buyer's and the delivery's postal
/// code). The validator of the KoSIT in the CI decides; these rules find the usual gaps before a number is taken.
/// </summary>
public static class EInvoiceRules
{
    /// <summary>How far the tax of a line of the breakdown may lie from basis × rate (a document entered gross rounds the other way).</summary>
    public const decimal TaxTolerance = 0.01m;

    /// <summary>How far basis × percent of a discount may lie from its amount (PEPPOL-EN16931-R040, which XRechnung keeps fatal).</summary>
    public const decimal DiscountTolerance = 0.02m;

    /// <summary>The findings for <paramref name="data"/> in <paramref name="profile"/>; empty when it can be written.</summary>
    public static IReadOnlyList<EInvoiceFinding> Check(EInvoiceData data, EInvoiceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(data);
        data = EInvoiceText.Cleaned(data);
        var findings = new List<EInvoiceFinding>();
        void Find(string code, string? field, params string[] args) => findings.Add(new EInvoiceFinding(code, field, "Finding." + code, args));

        // mandatory values
        if (Missing(data.Number))
        {
            Find(EInvoiceFindings.NumberMissing, "Number");
        }

        if (data.IssueDate == default)
        {
            Find(EInvoiceFindings.DateMissing, "IssueDate");
        }

        if (Missing(data.Seller.Name))
        {
            Find(EInvoiceFindings.SellerNameMissing, "Seller.Name");
        }

        if (!Complete(data.Seller.Address))
        {
            Find(EInvoiceFindings.SellerAddressMissing, "Seller.Address");
        }

        // a country the e-invoice cannot name is never written as another one: the text says where it is
        foreach (var (code, field, where) in new[]
        {
            (data.Seller.Address.Country, "Seller.Address.Country", "Seller"),
            (data.Buyer.Address.Country, "Buyer.Address.Country", "Buyer"),
            (data.DeliverTo?.Country, "DeliverTo.Country", "DeliverTo"),
        })
        {
            if (!Missing(code) && !EInvoiceCountries.IsKnown(code))
            {
                findings.Add(new EInvoiceFinding(EInvoiceFindings.CountryUnknown, field, "Finding." + EInvoiceFindings.CountryUnknown + "." + where, [code!]));
            }
        }

        // a place of delivery names its country (BR-57); in both profiles
        if (data.DeliverTo is { } delivery && Missing(delivery.Country))
        {
            findings.Add(new EInvoiceFinding(EInvoiceFindings.DeliverToAddressMissing, "DeliverTo.Country", "Finding." + EInvoiceFindings.DeliverToAddressMissing + ".Country", []));
        }

        if (!EInvoiceCurrencies.IsKnown(data.Currency))
        {
            Find(EInvoiceFindings.CurrencyUnknown, "Currency", data.Currency);
        }

        if (Missing(data.Seller.VatId) && Missing(data.Seller.TaxNumber))
        {
            Find(EInvoiceFindings.SellerTaxIdMissing, "Seller.VatId");
        }

        if (Missing(data.Buyer.Name))
        {
            Find(EInvoiceFindings.BuyerNameMissing, "Buyer.Name");
        }

        // the buyer: city and country always, the postal code where the country has them (an XRechnung always, BR-DE-9), the street never
        // (a large-customer address has none, nor has an address in Hong Kong a postal code)
        var buyer = data.Buyer.Address;
        var needsPostalCode = profile == EInvoiceProfile.XRechnung || EInvoiceCountries.HasPostalCodes(buyer.Country);
        if (Missing(buyer.City) || Missing(buyer.Country) || (needsPostalCode && Missing(buyer.PostalCode)))
        {
            Find(EInvoiceFindings.BuyerAddressMissing, "Buyer.Address");
        }

        if (data.Lines.Count == 0)
        {
            Find(EInvoiceFindings.LinesMissing, "Lines");
        }

        // a line whose name was nothing but characters XML forbids has none (BR-25)
        foreach (var line in data.Lines.Where(l => Missing(l.Name)))
        {
            Find(EInvoiceFindings.LineNameMissing, "Lines.Name", line.Id);
        }

        // an amount to pay needs a day to pay by or terms (BR-CO-25)
        if (data.Totals.DuePayable > 0m && data.DueDate is null && Missing(data.PaymentTerms?.Text))
        {
            Find(EInvoiceFindings.PaymentTermsMissing, "PaymentTerms");
        }

        Sums(data, Find);
        Categories(data, Find);

        if (profile == EInvoiceProfile.XRechnung)
        {
            XRechnung(data, Find);
        }

        return findings;
    }

    /// <summary>The sums: lines, discounts, the breakdown per category and rate, the totals.</summary>
    private static void Sums(EInvoiceData data, Finder find)
    {
        var t = data.Totals;
        var lines = data.Lines.Sum(l => l.Net);
        if (lines != t.LineTotal)
        {
            find(EInvoiceFindings.LineTotalMismatch, "Totals.LineTotal", [Money(lines), Money(t.LineTotal)]);
        }

        foreach (var line in data.Lines.Where(l => l.DiscountAmount != 0m && l.DiscountPercent != 0m))
        {
            // compared unrounded, as R040 does; rounded only for the text
            var expected = (line.Net + line.DiscountAmount) * line.DiscountPercent / 100m;
            if (Math.Abs(expected - line.DiscountAmount) > DiscountTolerance)
            {
                find(EInvoiceFindings.LineDiscountMismatch, "Lines.DiscountAmount", [line.Id, Money(Round3(expected)), Money(line.DiscountAmount)]);
            }
        }

        foreach (var allowance in data.Allowances.Where(a => a.DiscountPercent is not null && a.BaseAmount is not null))
        {
            var expected = allowance.BaseAmount!.Value * allowance.DiscountPercent!.Value / 100m;
            if (Math.Abs(expected - allowance.Amount) > DiscountTolerance)
            {
                find(EInvoiceFindings.AllowanceMismatch, "Allowances.Amount", [Money(Round3(expected)), Money(allowance.Amount)]);
            }
        }

        var allowances = data.Allowances.Sum(a => a.Amount);
        if (allowances != t.AllowanceTotal)
        {
            find(EInvoiceFindings.AllowanceTotalMismatch, "Totals.AllowanceTotal", [Money(allowances), Money(t.AllowanceTotal)]);
        }

        var groups = data.Lines.Select(l => (l.Category, Percent: Rate(l.Category, l.Percent)))
            .Concat(data.Allowances.Select(a => (a.Category, Percent: Rate(a.Category, a.Percent))))
            .Distinct()
            .ToList();
        foreach (var (category, percent) in groups)
        {
            if (!data.Taxes.Any(x => x.Category == category && Rate(x.Category, x.Percent) == percent))
            {
                find(EInvoiceFindings.TaxMissing, "Taxes", [category.ToString(), Percent(percent)]);
            }
        }

        foreach (var tax in data.Taxes)
        {
            var percent = Rate(tax.Category, tax.Percent);
            var basis = data.Lines.Where(l => l.Category == tax.Category && Rate(l.Category, l.Percent) == percent).Sum(l => l.Net)
                - data.Allowances.Where(a => a.Category == tax.Category && Rate(a.Category, a.Percent) == percent).Sum(a => a.Amount);
            if (basis != tax.Basis)
            {
                find(EInvoiceFindings.TaxBasisMismatch, "Taxes.Basis", [tax.Category.ToString(), Percent(percent), Money(basis), Money(tax.Basis)]);
            }

            var expected = Math.Round(tax.Basis * percent / 100m, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(expected - tax.Tax) > TaxTolerance)
            {
                find(EInvoiceFindings.TaxAmountMismatch, "Taxes.Tax", [tax.Category.ToString(), Percent(percent), Money(expected), Money(tax.Tax)]);
            }
        }

        var taxes = data.Taxes.Sum(x => x.Tax);
        if (t.TaxBasis != t.LineTotal - t.AllowanceTotal)
        {
            find(EInvoiceFindings.TotalsMismatch, "Totals.TaxBasis", [Money(t.LineTotal - t.AllowanceTotal), Money(t.TaxBasis)]);
        }

        if (t.TaxTotal != taxes)
        {
            find(EInvoiceFindings.TotalsMismatch, "Totals.TaxTotal", [Money(taxes), Money(t.TaxTotal)]);
        }

        if (t.GrandTotal != t.TaxBasis + t.TaxTotal)
        {
            find(EInvoiceFindings.TotalsMismatch, "Totals.GrandTotal", [Money(t.TaxBasis + t.TaxTotal), Money(t.GrandTotal)]);
        }

        // BR-CO-16: the amount to pay is the total less what was paid (nothing here) plus the rounding (BT-114, X-04)
        if (t.DuePayable != t.GrandTotal + t.Rounding)
        {
            find(EInvoiceFindings.TotalsMismatch, "Totals.DuePayable", [Money(t.GrandTotal + t.Rounding), Money(t.DuePayable)]);
        }
    }

    /// <summary>What the categories need: an exemption reason, VAT ids, no mixing with "not subject to VAT".</summary>
    private static void Categories(EInvoiceData data, Finder find)
    {
        foreach (var tax in data.Taxes.Where(x => x.Category is not (EInvoiceCategory.S or EInvoiceCategory.Z)))
        {
            if (Missing(tax.ExemptionReason) && Missing(tax.ExemptionCode))
            {
                find(EInvoiceFindings.ExemptionReasonMissing, "Taxes.ExemptionReason", [tax.Category.ToString()]);
            }
        }

        var categories = data.Taxes.Select(x => x.Category).Concat(data.Lines.Select(l => l.Category)).ToHashSet();
        if (categories.Contains(EInvoiceCategory.K) && (Missing(data.Seller.VatId) || Missing(data.Buyer.VatId)))
        {
            find(EInvoiceFindings.IntraCommunityVatIdsMissing, Missing(data.Seller.VatId) ? "Seller.VatId" : "Buyer.VatId");
        }

        if (categories.Contains(EInvoiceCategory.AE) && Missing(data.Buyer.VatId))
        {
            find(EInvoiceFindings.ReverseChargeBuyerVatIdMissing, "Buyer.VatId");
        }

        // an export names the seller's VAT id (BR-G-02); a tax number is not enough
        if (categories.Contains(EInvoiceCategory.G) && Missing(data.Seller.VatId))
        {
            find(EInvoiceFindings.ExportSellerVatIdMissing, "Seller.VatId");
        }

        if (categories.Contains(EInvoiceCategory.O) && categories.Count > 1)
        {
            find(EInvoiceFindings.OutsideScopeMixed, "Taxes");
        }

        // "not subject to VAT" names no VAT id (BR-O-02), so the tax number names the seller (BR-CO-26)
        if (categories.Contains(EInvoiceCategory.O) && Missing(data.Seller.TaxNumber) && !Missing(data.Seller.VatId))
        {
            find(EInvoiceFindings.SellerTaxNumberMissing, "Seller.TaxNumber");
        }
    }

    /// <summary>The rules BR-DE of XRechnung 3.0 beyond EN 16931.</summary>
    private static void XRechnung(EInvoiceData data, Finder find)
    {
        if (Missing(data.BuyerReference))
        {
            find(EInvoiceFindings.BuyerReferenceMissing, "BuyerReference");
        }

        if (Missing(data.Seller.ContactName))
        {
            find(EInvoiceFindings.SellerContactMissing, "Seller.ContactName");
        }

        if (Missing(data.Seller.Phone))
        {
            find(EInvoiceFindings.SellerPhoneMissing, "Seller.Phone");
        }

        if (Missing(data.Seller.Email))
        {
            find(EInvoiceFindings.SellerEmailMissing, "Seller.Email");
        }

        if (Missing(data.Seller.ElectronicAddress))
        {
            find(EInvoiceFindings.SellerElectronicAddressMissing, "Seller.ElectronicAddress");
        }

        if (Missing(data.Buyer.ElectronicAddress))
        {
            find(EInvoiceFindings.BuyerElectronicAddressMissing, "Buyer.ElectronicAddress");
        }

        if (!data.BankAccounts.Any(b => !Missing(b.Iban)))
        {
            find(EInvoiceFindings.BankAccountMissing, "BankAccounts");
        }

        // a place of delivery has city and postal code (BR-DE-10, BR-DE-11)
        if (data.DeliverTo is { } place && (Missing(place.City) || Missing(place.PostalCode)))
        {
            find(EInvoiceFindings.DeliverToAddressMissing, "DeliverTo");
        }
    }

    private delegate void Finder(string code, string? field, params string[] args);

    private static bool Complete(EInvoiceAddress address) =>
        !Missing(address.Street) && !Missing(address.PostalCode) && !Missing(address.City) && address.Country?.Trim().Length == 2;

    private static decimal Rate(EInvoiceCategory category, decimal percent) => category == EInvoiceCategory.S ? percent : 0m;

    private static bool Missing(string? text) => string.IsNullOrWhiteSpace(text);

    private static string Money(decimal value) => value.ToString("0.00#", CultureInfo.InvariantCulture);

    private static decimal Round3(decimal value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
