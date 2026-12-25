namespace MatBiz.Domain.Tax;

/// <summary>
/// A tax rate of one class in one country for a period. <paramref name="ValidTo"/> is the last day it applies (inclusive); null means "until
/// further notice". <see cref="ToCheck"/> names the fields whose value is not yet confirmed by a tax adviser (package S-04).
/// </summary>
/// <param name="Country">ISO code of the country, e.g. <c>DE</c>.</param>
/// <param name="RateClass">The class as a text key (<see cref="TaxRateClasses"/>); profiles of other countries may bring more.</param>
/// <param name="Percent">The rate in percent, e.g. 19.</param>
/// <param name="ValidFrom">The first day of supply the rate applies to.</param>
/// <param name="ValidTo">The last day of supply the rate applies to, or null.</param>
public sealed record TaxRate(string Country, string RateClass, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo)
{
    /// <summary>Names of the fields of this rate that still have to be confirmed (S-04); empty when confirmed.</summary>
    public IReadOnlyList<string> ToCheck { get; init; } = [];

    /// <summary>Where the value comes from and when it was read there (X-04: every rate of Austria and Switzerland names its official source); null when not recorded.</summary>
    public string? Source { get; init; }

    /// <summary>Whether the rate applies to a supply on <paramref name="date"/>.</summary>
    public bool Applies(DateOnly date) => date >= ValidFrom && (ValidTo is null || date <= ValidTo.Value);

    /// <summary>Whether this rate and <paramref name="other"/> share at least one day.</summary>
    public bool Overlaps(TaxRate other)
        => (ValidTo is null || other.ValidFrom <= ValidTo.Value) && (other.ValidTo is null || ValidFrom <= other.ValidTo.Value);
}

/// <summary>
/// The keys of the rate classes of the profiles MatBiz ships. They are contract: never renamed. A class says what kind of supply it is, the
/// profile of the country gives its rate; a class a profile does not know gives <c>tax_class_unknown</c> there.
/// </summary>
public static class TaxRateClasses
{
    /// <summary>The standard rate (DE 19 %, AT 20 %, CH 8.1 %).</summary>
    public const string Standard = "standard";

    /// <summary>The (first) reduced rate (DE 7 %, AT 10 %, CH 2.6 %).</summary>
    public const string Reduced = "reduced";

    /// <summary>Supplies taxed at zero.</summary>
    public const string Zero = "zero";

    /// <summary>Food served in restaurants (DE 7 % from 2026, AT 10 %).</summary>
    public const string RestaurantFood = "restaurant-food";

    /// <summary>The second reduced rate of Austria (13 %, § 10 Abs. 3 UStG 1994).</summary>
    public const string ReducedSecond = "reduced-second";

    /// <summary>Selected basic foods in Austria (4.9 % from 2026-07-01, § 10 Abs. 1a UStG 1994).</summary>
    public const string BasicFood = "basic-food";

    /// <summary>Accommodation (CH: special rate 3.8 %, Art. 25 Abs. 4 MWSTG; AT: 10 %).</summary>
    public const string Accommodation = "accommodation";
}

/// <summary>
/// Where the amounts of a tax case go in the VAT return (Umsatzsteuer-Voranmeldung): the field of the base, of the tax and of the input
/// tax. A rule with <paramref name="Percent"/> applies to that rate only, a rule without to every other rate.
/// </summary>
public sealed record TaxReportRule(decimal? Percent, string? BaseField, string? TaxField, string? InputTaxField);

/// <summary>The DATEV tax key (BU-Schlüssel) of a tax case; a rule with <paramref name="Percent"/> applies to that rate only, one without to every other rate.</summary>
public sealed record TaxDatevRule(decimal? Percent, string Key);

/// <summary>
/// A tax case as data: why and how a position is taxed. Together with the rate class of the position it gives the rate, the note on the
/// document, the category of the e-invoice, the fields of the VAT return and the DATEV key. The <see cref="Key"/> is contract: it stands in
/// documents, events, XML and exports and is never renamed.
/// </summary>
/// <param name="Key">The key, e.g. <c>taxable</c> (<see cref="TaxCaseKeys"/>).</param>
/// <param name="Direction">Sales or purchases.</param>
/// <param name="RateRule">How the rate is found.</param>
/// <param name="SelfAssessed">The recipient works out and owes the tax itself; the document shows none, the tax is carried as <see cref="TaxLine.SelfAssessedTax"/>.</param>
/// <param name="Category">The category of the e-invoice; a case with <see cref="TaxCategory.S"/> becomes <see cref="TaxCategory.Z"/> at 0 %.</param>
/// <param name="ExemptionCode">The VATEX code of the e-invoice, if the case has one.</param>
/// <param name="NoteKey">The key of the mandatory note on the document in <see cref="TaxTexts"/>, if any.</param>
/// <param name="Requires">What the situation of the document must meet (<see cref="TaxEngine.Check"/>).</param>
/// <param name="RecapitulativeStatement">The amounts go into the recapitulative statement (Zusammenfassende Meldung, ZM).</param>
/// <param name="Reporting">The fields of the VAT return (<see cref="ReportFields"/>).</param>
/// <param name="DatevKeys">The DATEV tax keys (<see cref="DatevKey"/>).</param>
/// <param name="Sort">Order of the case among cases with the same rate (tax lines, lists).</param>
public sealed record TaxCase(
    string Key,
    TaxDirection Direction,
    TaxRateRule RateRule,
    bool SelfAssessed,
    TaxCategory Category,
    string? ExemptionCode,
    string? NoteKey,
    TaxRequirement Requires,
    bool RecapitulativeStatement,
    IReadOnlyList<TaxReportRule> Reporting,
    IReadOnlyList<TaxDatevRule> DatevKeys,
    int Sort)
{
    /// <summary>
    /// Names of the fields of this case whose values are assumptions of the plan or unverified knowledge and still have to be confirmed by
    /// a tax adviser (package S-04), e.g. <c>Reporting</c>, <c>DatevKeys</c>, <c>NoteKey</c> (the wording of the note); empty when confirmed.
    /// </summary>
    public IReadOnlyList<string> ToCheck { get; init; } = [];

    /// <summary>
    /// Whether the case is offered for new documents (S-01): a company switches off what it never needs. It says nothing about the rules: a document that has the case keeps it, and
    /// <see cref="TaxEngine.Suggest"/> still names it where the situation asks for it.
    /// </summary>
    public bool Active { get; init; } = true;

    /// <summary>The official sources of the case's values and when they were read (X-04); null when not recorded.</summary>
    public string? Source { get; init; }

    /// <summary>The fields of the VAT return at <paramref name="percent"/>: the rule with that rate, else the rule without a rate, else null.</summary>
    public TaxReportRule? ReportFields(decimal percent)
        => Reporting.FirstOrDefault(r => r.Percent == percent) ?? Reporting.FirstOrDefault(r => r.Percent is null);

    /// <summary>The DATEV tax key at <paramref name="percent"/>: the rule with that rate, else the rule without a rate, else null.</summary>
    public string? DatevKey(decimal percent)
        => (DatevKeys.FirstOrDefault(r => r.Percent == percent) ?? DatevKeys.FirstOrDefault(r => r.Percent is null))?.Key;
}

/// <summary>The keys of the tax cases of the German profile. They are contract: never renamed.</summary>
public static class TaxCaseKeys
{
    public const string Taxable = "taxable";
    public const string Exempt = "exempt";
    public const string SmallBusiness = "small-business";
    public const string ReverseCharge = "reverse-charge";
    public const string EuService = "eu-service";
    public const string IntraEuSupply = "intra-eu-supply";
    public const string Export = "export";
    public const string OutsideScope = "outside-scope";
    public const string Margin = "margin";
    public const string Oss = "oss";
    public const string Input = "input";
    public const string InputReverseCharge = "input-reverse-charge";
    public const string InputIntraEu = "input-intra-eu";
    public const string InputNone = "input-none";
}

/// <summary>
/// The decision for one position, which the document core stores as a snapshot: case, class, rate, category, exemption code, note and
/// whether the recipient assesses the tax itself. <see cref="Percent"/> is 0 for cases without a rate.
/// </summary>
public sealed record TaxDecision(
    string CaseKey,
    string? RateClass,
    decimal Percent,
    TaxCategory Category,
    string? ExemptionCode,
    string? NoteKey,
    bool SelfAssessed);

/// <summary>
/// One tax line of a document: all positions with the same case and rate. <see cref="Tax"/> is the tax shown on the document;
/// <see cref="SelfAssessedTax"/> the tax the recipient owes itself (reverse charge, intra-community acquisition), else 0.
/// </summary>
public sealed record TaxLine(string CaseKey, decimal Percent, TaxCategory Category, decimal Net, decimal Tax, decimal Gross, decimal SelfAssessedTax);

/// <summary>
/// What the engine needs to know about a document to suggest and check a tax case. "Partner" is the customer on the output side and the
/// supplier on the input side. An empty <paramref name="PartnerCountry"/> counts as the country of the profile.
/// </summary>
public sealed record TaxSituation(
    TaxDirection Direction,
    bool CompanySmallBusiness,
    string? CompanyVatId,
    bool CompanyUsesOss,
    string PartnerCountry,
    bool PartnerIsBusiness,
    string? PartnerVatId,
    SupplyKind Supply);

/// <summary>A problem found by the engine: a code (<see cref="TaxProblems"/>) and the field it is about, if any.</summary>
public sealed record TaxProblem(string Code, string? Field = null);

/// <summary>The codes of <see cref="TaxProblem"/>. They are contract (texts, API); never renamed.</summary>
public static class TaxProblems
{
    public const string CaseUnknown = "tax_case_unknown";
    public const string ClassUnknown = "tax_class_unknown";
    public const string RateMissing = "tax_rate_missing";
    public const string DirectionMismatch = "tax_direction_mismatch";
    public const string SellerVatIdMissing = "tax_seller_vat_id_missing";
    public const string SellerVatIdInvalid = "tax_seller_vat_id_invalid";
    public const string BuyerVatIdMissing = "tax_buyer_vat_id_missing";
    public const string BuyerVatIdInvalid = "tax_buyer_vat_id_invalid";
    public const string BuyerNotBusiness = "tax_buyer_not_business";
    public const string BuyerIsBusiness = "tax_buyer_is_business";
    public const string BuyerCountryNotAllowed = "tax_buyer_country_not_allowed";
    public const string BuyerVatIdDomestic = "tax_buyer_vat_id_domestic";
    public const string ExemptionReasonMissing = "tax_exemption_reason_missing";
    public const string NotSmallBusiness = "tax_not_small_business";
    public const string SmallBusinessOnly = "tax_small_business_only";
}

/// <summary>The result of a step of the engine: a value or a problem, never an exception for a business error.</summary>
public sealed record TaxResult<T>(T? Value, TaxProblem? Problem)
    where T : class
{
    public bool IsOk => Problem is null;

    public static TaxResult<T> Ok(T value) => new(value, null);

    public static TaxResult<T> Fail(string code, string? field = null) => new(null, new TaxProblem(code, field));
}

/// <summary>
/// The limits of the small business scheme (§ 19 UStG; AT § 6 Abs. 1 Z 27 UStG 1994; CH Art. 10 Abs. 2 MWSTG) from <paramref name="ValidFrom"/>:
/// turnover of the previous year and turnover of the current year (with a tolerance, if the country has one). Only S-01 uses them.
/// </summary>
public sealed record SmallBusinessLimit(DateOnly ValidFrom, decimal PreviousYear, decimal CurrentYear)
{
    /// <summary>Whether the limits are gross amounts (Austria from 2025); false: net.</summary>
    public bool Gross { get; init; }

    /// <summary>Names of the fields still to be confirmed (S-04); empty when confirmed.</summary>
    public IReadOnlyList<string> ToCheck { get; init; } = [];

    /// <summary>The official source and when it was read (X-04); null when not recorded.</summary>
    public string? Source { get; init; }
}

/// <summary>The payment part a country prints with an invoice. Stored and sent as text.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<PaymentSlip>))]
public enum PaymentSlip
{
    /// <summary>None: the bank details stand in the footer.</summary>
    None,

    /// <summary>The Swiss QR-bill (payment part with receipt, Swiss Implementation Guidelines QR-bill).</summary>
    SwissQrBill,
}
