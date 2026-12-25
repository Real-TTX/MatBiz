namespace MatBiz.Domain.Tax;

/// <summary>
/// The country profiles MatBiz ships: Germany (V-03), Austria and Switzerland (X-04, <c>TaxProfiles.Countries.cs</c>). Companies lay their
/// own data over a profile with <see cref="TaxProfile.With"/> (S-01).
/// </summary>
/// <remarks>
/// Sources (docs/rebuild/research/09-erp-markt-und-recht.md, section 2): [V] means verified there, [K] unverified knowledge. Every value the
/// work package V-03 marks "prüfen" carries its field name in <c>ToCheck</c>; a tax adviser confirms or corrects them in package S-04
/// before milestone M3. Until then none of these values is legal advice.
/// </remarks>
public static partial class TaxProfiles
{
    /// <summary>The profile of Germany.</summary>
    public static TaxProfile Germany { get; } = BuildGermany();

    /// <summary>The profile of Austria (X-04).</summary>
    public static TaxProfile Austria { get; } = BuildAustria();

    /// <summary>The profile of Switzerland (X-04).</summary>
    public static TaxProfile Switzerland { get; } = BuildSwitzerland();

    /// <summary>Every profile MatBiz ships, Germany first.</summary>
    public static IReadOnlyList<TaxProfile> All { get; } = [Germany, Austria, Switzerland];

    /// <summary>The profile of <paramref name="country"/> (ISO code), or null when MatBiz has none (everything but <c>DE</c>, <c>AT</c>, <c>CH</c>).</summary>
    public static TaxProfile? Find(string? country)
        => All.FirstOrDefault(p => string.Equals(p.Country, country?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The smallest cash amount of <paramref name="currency"/> (ISO 4217) as the profiles know it: 0.05 for CHF, 0.01 for EUR and every
    /// currency no profile ships. A document keeps its currency, so this gives its amount to pay for good (X-04).
    /// </summary>
    public static decimal CashRoundingOf(string? currency)
        => All.FirstOrDefault(p => string.Equals(p.Currency, currency?.Trim(), StringComparison.OrdinalIgnoreCase))?.CashRounding ?? 0.01m;

    private static TaxProfile BuildGermany()
    {
        const string de = "DE";
        var from2021 = new DateOnly(2021, 1, 1);

        // Rates before 2021 are missing on purpose: in 2020 other rates applied for a while. A supply date before 2021 gives
        // tax_rate_missing until package X-06 takes over old documents and adds those periods.
        TaxRate[] rates =
        [
            // 19 % and 7 %: report 09 [K].
            new(de, TaxRateClasses.Standard, 19m, from2021, null),
            new(de, TaxRateClasses.Reduced, 7m, from2021, null),

            // The rate 0 for supplies taxed at zero.
            new(de, TaxRateClasses.Zero, 0m, from2021, null),

            // Restaurant food: 19 % until the end of 2025. The start of this period (2024-01-01) is an assumption of the plan: to check (S-04).
            new(de, TaxRateClasses.RestaurantFood, 19m, new DateOnly(2024, 1, 1), new DateOnly(2025, 12, 31)) { ToCheck = [nameof(TaxRate.ValidFrom)] },

            // Restaurant food: 7 % permanently from 2026-01-01, report 09 [V]. Drinks stay "standard".
            new(de, TaxRateClasses.RestaurantFood, 7m, new DateOnly(2026, 1, 1), null),
        ];

        // The fields of the VAT return (Kennzahlen) and the DATEV keys are not from report 09: they are assumptions of the plan and to be
        // checked against the form of the VAT return and the DATEV documentation (S-04). The same holds for the wording of the notes, for
        // the category and exemption code of "margin", and for the requirements of § 13b, the intra-community supply, OSS and § 25a
        // (report 09 [K]) and of export and outside-scope (plan).
        string[] fields = [nameof(TaxCase.Reporting), nameof(TaxCase.DatevKeys)];
        string[] withNote = [.. fields, nameof(TaxCase.NoteKey)];
        string[] withRules = [.. withNote, nameof(TaxCase.Requires)];

        TaxCase[] cases =
        [
            new(TaxCaseKeys.Taxable, TaxDirection.Output, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [new(19m, "81", null, null), new(7m, "86", null, null), new(0m, "87", null, null), new(null, "35", "36", null)],
                [new(19m, "3"), new(7m, "2")], 10) { ToCheck = fields },

            new(TaxCaseKeys.Exempt, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.ExemptionReason, false,
                [new(null, "48", null, null)], [], 20) { ToCheck = fields },

            // The note of § 19 is the wording MatBill prints (AppConfig.SmallBusinessNote); the limits of § 19 are report 09 [V].
            new(TaxCaseKeys.SmallBusiness, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, TaxTexts.NoteSmallBusiness,
                TaxRequirement.SmallBusiness, false, [], [], 30) { ToCheck = withNote },

            new(TaxCaseKeys.ReverseCharge, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.AE, null, TaxTexts.NoteReverseCharge,
                TaxRequirement.BuyerBusiness, false, [new(null, "60", null, null)], [], 40) { ToCheck = withRules },

            new(TaxCaseKeys.EuService, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.AE, null, TaxTexts.NoteReverseCharge,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerBusiness | TaxRequirement.BuyerVatId | TaxRequirement.SellerVatId, true,
                [new(null, "21", null, null)], [], 50) { ToCheck = withRules },

            new(TaxCaseKeys.IntraEuSupply, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.K, null, TaxTexts.NoteIntraEuSupply,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerVatId | TaxRequirement.SellerVatId, true,
                [new(null, "41", null, null)], [], 60) { ToCheck = withRules },

            new(TaxCaseKeys.Export, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.G, null, TaxTexts.NoteExport,
                TaxRequirement.BuyerOutsideEu, false, [new(null, "43", null, null)], [], 70) { ToCheck = withRules },

            new(TaxCaseKeys.OutsideScope, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.O, null, TaxTexts.NoteOutsideScope,
                TaxRequirement.BuyerAbroad, false, [new(null, "45", null, null)], [], 80) { ToCheck = withRules },

            // § 25a: the price is the final price, the document shows no tax. The tax in the margin is a rule of its own (E-01); net and tax of
            // the margin go into the fields of the taxable sales at their rate (S-01), never the price of the document. That and category E
            // with VATEX-EU-F are to check, as is the note (the wording of generation 2, Print.cshtml line 80).
            new(TaxCaseKeys.Margin, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, "VATEX-EU-F", TaxTexts.NoteMargin,
                TaxRequirement.LineOnly, false, [new(19m, "81", null, null), new(7m, "86", null, null), new(null, "35", "36", null)], [], 90)
            {
                ToCheck = [.. withRules, nameof(TaxCase.Category), nameof(TaxCase.ExemptionCode)],
            },

            // OSS: rates of the country of destination (S-01 lays them over the profile); reported in the OSS return (S-01), not here.
            new(TaxCaseKeys.Oss, TaxDirection.Output, TaxRateRule.Destination, false, TaxCategory.S, null, null,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerConsumer, false, [], [], 100) { ToCheck = [.. fields, nameof(TaxCase.Requires)] },

            new(TaxCaseKeys.Input, TaxDirection.Input, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [new(null, null, null, "66")], [new(19m, "9"), new(7m, "8")], 110) { ToCheck = fields },

            new(TaxCaseKeys.InputReverseCharge, TaxDirection.Input, TaxRateRule.ByClass, true, TaxCategory.AE, null, null, TaxRequirement.None,
                false, [new(null, "84", "85", "67")], [], 120) { ToCheck = fields },

            new(TaxCaseKeys.InputIntraEu, TaxDirection.Input, TaxRateRule.ByClass, true, TaxCategory.K, null, null, TaxRequirement.None, false,
                [new(19m, "89", null, "61"), new(7m, "93", null, "61")], [], 130) { ToCheck = fields },

            new(TaxCaseKeys.InputNone, TaxDirection.Input, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.None, false,
                [], [], 140) { ToCheck = fields },
        ];

        // § 19 UStG from 2025: EUR 25,000 net in the previous year, EUR 100,000 in the current year (report 09 [V]).
        SmallBusinessLimit[] limits = [new(new DateOnly(2025, 1, 1), 25_000m, 100_000m)];

        // § 33 UStDV: up to EUR 250 gross an invoice needs fewer details (report 09).
        return new TaxProfile(de, "EUR", 0.01m, rates, cases, limits) { PostalCodeDigits = 5, SmallInvoiceUpTo = 250m, ToCheck = [nameof(TaxProfile.SmallInvoiceUpTo)] };
    }
}
