namespace MatBiz.Domain.Tax;

/// <summary>
/// The profiles of Austria and Switzerland (X-04). Every rate and limit names its official source and the day it was read there
/// (<see cref="TaxRate.Source"/>, <see cref="SmallBusinessLimit.Source"/>); everything a tax adviser still has to confirm carries its field in
/// <c>ToCheck</c>, as in the German profile (S-04). The table with all sources is in docs/rebuild/packages/X-04-oesterreich-und-schweiz.md.
/// None of these values is legal advice.
/// </summary>
public static partial class TaxProfiles
{
    // Austria: sources read on 2026-12-22.
    private const string AtRis10 = "RIS, UStG 1994 Par. 10 (Fassung ab 2026-07-01, BGBl. I Nr. 37/2026; Fassung 2021-01-01 bis 2026-06-30, BGBl. I Nr. 3/2021), ris.bka.gv.at, gelesen 2026-12-22";
    private const string AtUspRates = "USP/BMF, Steuersaetze und Steuerbefreiungen der Umsatzsteuer (aktualisiert 2026-07-01), usp.gv.at, gelesen 2026-12-22";
    private const string AtRis6 = "RIS, UStG 1994 Par. 6 Abs. 1 Z 1 und Z 27 (Fassung ab 2026-01-01, BGBl. I Nr. 98/2025), ris.bka.gv.at, gelesen 2026-12-22";
    private const string AtUspSmall = "USP, Kleinunternehmerregelung ab 2025 (aktualisiert 2025-02-26), usp.gv.at, gelesen 2026-12-22";
    private const string AtRis11 = "RIS, UStG 1994 Par. 11 Abs. 1 Z 3 lit. e und Abs. 1a, ris.bka.gv.at, gelesen 2026-12-22";
    private const string AtRis11Uid = "RIS, UStG 1994 Par. 11 Abs. 1 Z 3 lit. b und lit. i (Fassung ab 2025-12-24), ris.bka.gv.at, gelesen 2026-12-22";
    private const string AtBmfU1a = "BMF, Ausfuellhilfe U 1a-2025 (Version 2025-10-03), formulare.bmf.gv.at, gelesen 2026-12-22";
    private const string AtBmfUva = "BMF, UVA-Struktur ab 7/2026 (Stand 2026-04-24) und Dokumentenversion UVA ab 07/2026 (Stand 2026-07-08), bmf.gv.at, gelesen 2026-12-22";

    // Switzerland: sources read on 2026-12-22.
    private const string ChEstvRates = "ESTV, MWST-Steuersaetze Schweiz (aktualisiert 2026-11-27), estv.admin.ch, gelesen 2026-12-22";
    private const string ChMwstg = "MWSTG SR 641.20 (Stand 2025-01-01), fedlex.admin.ch, gelesen 2026-12-22";
    private const string ChInland = "ESTV, Versandhandel und Plattformbesteuerung, Fussnote 1 (aktualisiert 2026-11-27), estv.admin.ch, gelesen 2026-12-22";

    private static TaxProfile BuildAustria()
    {
        const string at = "AT";
        var from2022 = new DateOnly(2022, 1, 1);

        // Par. 10 UStG 1994 reads 20/10/13 % in the version 2021-01-01 to 2026-06-30 and in the version from 2026-07-01 (RIS). The profile starts on
        // 2022-01-01: the temporary 5 % of 2020 and 2021 lies outside Par. 10 and no official source of it is in the notes of X-04 (review
        // tax-7); an older supply date gives tax_rate_missing, as in the German profile before 2021. The 19 % of Jungholz and Mittelberg
        // (Par. 10 Abs. 4) is not modelled.
        TaxRate[] rates =
        [
            new(at, TaxRateClasses.Standard, 20m, from2022, null) { Source = AtRis10 + "; " + AtUspRates },
            new(at, TaxRateClasses.Reduced, 10m, from2022, null) { Source = AtRis10 + "; " + AtUspRates },
            new(at, TaxRateClasses.ReducedSecond, 13m, from2022, null) { Source = AtRis10 + "; " + AtUspRates },

            // Par. 10 Abs. 1a: selected basic foods (Anlage 3) from 2026-07-01. Before that day the class has no rate (those foods were in the
            // 10 % of Anlage 1, which was not checked item by item): an older supply date takes "reduced".
            new(at, TaxRateClasses.BasicFood, 4.9m, new DateOnly(2026, 7, 1), null) { Source = AtRis10 + "; " + AtUspRates },

            // Restaurant food and accommodation: 10 % under Par. 10 Abs. 2 (RIS; USP lists accommodation under 10 %).
            new(at, TaxRateClasses.RestaurantFood, 10m, from2022, null) { Source = AtRis10 },
            new(at, TaxRateClasses.Accommodation, 10m, from2022, null) { Source = AtRis10 + "; " + AtUspRates },
        ];

        // Kennzahlen of the U 30: the ones named here are in the explanations of the BMF (U 1a-2025, U 30a-2026, UVA-Struktur 7/2026). The rate
        // fields 022/029/006 for 20/10/13 % follow from the check formula of the BMF (KZ006+007+022+029+037+052+124), whose fields 037 (19 %),
        // 052/007 (flat-rate farmers) and 124 (4.9 %) are explained there; which of 022/029/006 belongs to which rate is not written in the
        // opened sources, and the form U 30 itself could not be opened. KZ 000 (every taxable supply) is not modelled in the rules. So every
        // Reporting stays to check (S-04), as in the German profile. Austria has no DATEV keys.
        string[] reporting = [nameof(TaxCase.Reporting)];
        string[] withNote = [.. reporting, nameof(TaxCase.NoteKey)];
        string[] withRules = [.. withNote, nameof(TaxCase.Requires)];
        const string cases = AtBmfU1a + "; " + AtBmfUva;

        TaxCase[] list =
        [
            new(TaxCaseKeys.Taxable, TaxDirection.Output, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [new(20m, "022", null, null), new(10m, "029", null, null), new(13m, "006", null, null), new(4.9m, "124", null, null)],
                [], 10) { ToCheck = reporting, Source = cases },

            // U 1a point 11: other exempt supplies without input tax, KZ 020. Par. 11 Abs. 1 Z 3 lit. e: the invoice notes that an exemption applies.
            new(TaxCaseKeys.Exempt, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.ExemptionReason, false,
                [new(null, "020", null, null)], [], 20) { ToCheck = reporting, Source = cases + "; " + AtRis11 },

            // Par. 6 Abs. 1 Z 27; the Kennzahl of point 10 of the U 1a is not printed in the opened text, so none here. The note is our wording of
            // the "Hinweis, dass eine Steuerbefreiung gilt" (Par. 11 Abs. 1 Z 3 lit. e).
            new(TaxCaseKeys.SmallBusiness, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, TaxTexts.NoteAtSmallBusiness,
                TaxRequirement.SmallBusiness, false, [], [], 30) { ToCheck = withNote, Source = AtRis6 + "; " + AtRis11 },

            // Par. 11 Abs. 1a: note on the "Steuerschuldnerschaft des Leistungsempfaengers" and the UID of the recipient; U 1a point 3: KZ 021.
            new(TaxCaseKeys.ReverseCharge, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.AE, null, TaxTexts.NoteReverseCharge,
                TaxRequirement.BuyerBusiness | TaxRequirement.BuyerVatId, false, [new(null, "021", null, null)], [], 40)
            {
                ToCheck = withRules,
                Source = cases + "; " + AtRis11,
            },

            // U 1a point 3: a supply whose place is abroad goes neither into KZ 000 nor into KZ 021.
            new(TaxCaseKeys.EuService, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.AE, null, TaxTexts.NoteReverseCharge,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerBusiness | TaxRequirement.BuyerVatId | TaxRequirement.SellerVatId, true,
                [], [], 50) { ToCheck = withRules, Source = cases + "; " + AtRis11 },

            // U 1a point 4: intra-Community supplies (Art. 6 Abs. 1 iVm Art. 7) in KZ 017.
            new(TaxCaseKeys.IntraEuSupply, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.K, null, TaxTexts.NoteAtIntraEuSupply,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerVatId | TaxRequirement.SellerVatId, true,
                [new(null, "017", null, null)], [], 60) { ToCheck = withRules, Source = cases },

            // U 1a point 4: export supplies (Par. 7) in KZ 011; Par. 6 Abs. 1 Z 1.
            new(TaxCaseKeys.Export, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.G, null, TaxTexts.NoteAtExport,
                TaxRequirement.BuyerOutsideEu, false, [new(null, "011", null, null)], [], 70) { ToCheck = withRules, Source = cases + "; " + AtRis6 },

            new(TaxCaseKeys.OutsideScope, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.O, null, TaxTexts.NoteAtOutsideScope,
                TaxRequirement.BuyerAbroad, false, [], [], 80) { ToCheck = withRules, Source = cases },

            // Par. 24 (Gebrauchtwaren, U 1a point 1): the margin without its tax in the Kennzahl of the taxable sales at its rate. Category and
            // exemption code as in the German profile, to check.
            new(TaxCaseKeys.Margin, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, "VATEX-EU-F", TaxTexts.NoteAtMargin,
                TaxRequirement.LineOnly, false, [new(20m, "022", null, null), new(10m, "029", null, null), new(13m, "006", null, null), new(4.9m, "124", null, null)], [], 90)
            {
                ToCheck = [.. withRules, nameof(TaxCase.Category), nameof(TaxCase.ExemptionCode)],
                Source = AtBmfU1a,
            },

            new(TaxCaseKeys.Oss, TaxDirection.Output, TaxRateRule.Destination, false, TaxCategory.S, null, null,
                TaxRequirement.BuyerInEu | TaxRequirement.BuyerConsumer, false, [], [], 100) { ToCheck = [.. reporting, nameof(TaxCase.Requires)] },

            // U 1a point 25: input tax in KZ 060.
            new(TaxCaseKeys.Input, TaxDirection.Input, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [new(null, null, null, "060")], [], 110) { ToCheck = reporting, Source = cases },

            // U 1a points 19 and 30: services of foreign businesses (Par. 19 Abs. 1 second sentence), tax in KZ 057, input tax in KZ 066.
            // Construction (KZ 048/082) and scrap (KZ 032/089) have fields of their own and are not modelled.
            new(TaxCaseKeys.InputReverseCharge, TaxDirection.Input, TaxRateRule.ByClass, true, TaxCategory.AE, null, null, TaxRequirement.None,
                false, [new(null, null, "057", "066")], [], 120) { ToCheck = reporting, Source = cases },

            // U 1a points 1, 22 and 29: intra-Community acquisitions in KZ 070, input tax in KZ 065; UVA 7/2026: KZ 125 for 4.9 %. The fields of
            // the other rates (072, 073, 088) are named there without their rates, so they are left out.
            new(TaxCaseKeys.InputIntraEu, TaxDirection.Input, TaxRateRule.ByClass, true, TaxCategory.K, null, null, TaxRequirement.None, false,
                [new(4.9m, "125", null, "065"), new(null, "070", null, "065")], [], 130) { ToCheck = reporting, Source = cases },

            new(TaxCaseKeys.InputNone, TaxDirection.Input, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.None, false,
                [], [], 140) { ToCheck = reporting },
        ];

        // Par. 6 Abs. 1 Z 27: EUR 55,000 in the previous and in the current year; exceeded by no more than 10 % the exemption holds until the end
        // of the year, so 60,500 in the current year. A gross limit since 2025-01-01 (USP).
        SmallBusinessLimit[] limits =
        [
            new(new DateOnly(2025, 1, 1), 55_000m, 60_500m) { Gross = true, Source = AtRis6 + "; " + AtUspSmall },
        ];

        // Par. 11 Abs. 1 Z 3 lit. b (RIS): above EUR 10,000 in total the invoice to a business names the UID of the buyer; Par. 11 Abs. 1 names the
        // UID of the supplier, the tax number does not replace it. Both are notices, not blocks, until a tax adviser confirms them.
        return new TaxProfile(at, "EUR", 0.01m, rates, list, limits)
        {
            TextVariant = "at",
            PostalCodeDigits = 4,
            BuyerVatIdAbove = 10_000m,
            TaxNumberReplacesVatId = false,
            VatIdLabelKey = TaxTexts.VatIdAt,
            ToCheck = [nameof(TaxProfile.BuyerVatIdAbove), nameof(TaxProfile.TaxNumberReplacesVatId)],
            Sources = [AtRis10, AtUspRates, AtRis6, AtUspSmall, AtRis11, AtRis11Uid, AtBmfU1a, AtBmfUva],
        };
    }

    private static TaxProfile BuildSwitzerland()
    {
        const string ch = "CH";
        var from2024 = new DateOnly(2024, 1, 1);

        // Art. 25 MWSTG and ESTV: 8.1 / 2.6 / 3.8 % since 2024-01-01. Earlier rates are missing on purpose (the ESTV page read names none).
        TaxRate[] rates =
        [
            new(ch, TaxRateClasses.Standard, 8.1m, from2024, null) { Source = ChEstvRates + "; " + ChMwstg },
            new(ch, TaxRateClasses.Reduced, 2.6m, from2024, null) { Source = ChEstvRates + "; " + ChMwstg },
            new(ch, TaxRateClasses.Accommodation, 3.8m, from2024, null) { Source = ChEstvRates + "; " + ChMwstg },
        ];

        // The Ziffern of the Swiss VAT return could not be read at an official source (the ESTV forms answered 404 on 2026-12-22): every
        // Reporting is empty and to check. No DATEV keys. No EU cases: Switzerland is not in the EU and has no OSS.
        string[] reporting = [nameof(TaxCase.Reporting)];
        string[] withNote = [.. reporting, nameof(TaxCase.NoteKey)];
        string[] withRules = [.. withNote, nameof(TaxCase.Requires)];

        TaxCase[] list =
        [
            // Art. 26 Abs. 2 lit. f: the invoice shows rate and tax.
            new(TaxCaseKeys.Taxable, TaxDirection.Output, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [], [], 10) { ToCheck = reporting, Source = ChMwstg },

            // Art. 21: excluded supplies; no note required by Art. 26 (none here), the reason is asked as in the other profiles.
            new(TaxCaseKeys.Exempt, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.ExemptionReason, false,
                [], [], 20) { ToCheck = withNote, Source = ChMwstg },

            // Art. 10 Abs. 2 lit. a: who is exempt from the tax liability charges no tax; no note required.
            new(TaxCaseKeys.SmallBusiness, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.SmallBusiness,
                false, [], [], 30) { ToCheck = withNote, Source = ChMwstg },

            // Art. 23 Abs. 2 Ziff. 1: goods transported or sent abroad directly; any country outside Switzerland.
            new(TaxCaseKeys.Export, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.G, null, TaxTexts.NoteChExport,
                TaxRequirement.BuyerAbroad, false, [], [], 70) { ToCheck = withRules, Source = ChMwstg },

            // Art. 8 Abs. 1: the place of a service is where its recipient has its seat or domicile.
            new(TaxCaseKeys.OutsideScope, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.O, null, TaxTexts.NoteChOutsideScope,
                TaxRequirement.BuyerAbroad, false, [], [], 80) { ToCheck = withRules, Source = ChMwstg },

            // Art. 24a: margin taxation; the e-invoice codes of the EU do not apply in Switzerland. Whether the form wants the margin, or the
            // whole price and the purchase price as a deduction, is to check (S-04, X-04).
            new(TaxCaseKeys.Margin, TaxDirection.Output, TaxRateRule.None, false, TaxCategory.E, null, TaxTexts.NoteChMargin,
                TaxRequirement.LineOnly, false, [], [], 90) { ToCheck = [.. withRules, nameof(TaxCase.Category)], Source = ChMwstg },

            new(TaxCaseKeys.Input, TaxDirection.Input, TaxRateRule.ByClass, false, TaxCategory.S, null, null, TaxRequirement.None, false,
                [], [], 110) { ToCheck = reporting },

            // Art. 45: acquisition tax (Bezugsteuer) on services of businesses abroad; owed by the recipient, deductible as input tax.
            new(TaxCaseKeys.InputReverseCharge, TaxDirection.Input, TaxRateRule.ByClass, true, TaxCategory.AE, null, null, TaxRequirement.None,
                false, [], [], 120) { ToCheck = reporting, Source = ChMwstg },

            new(TaxCaseKeys.InputNone, TaxDirection.Input, TaxRateRule.None, false, TaxCategory.E, null, null, TaxRequirement.None, false,
                [], [], 140) { ToCheck = reporting },
        ];

        // Art. 10 Abs. 2 lit. a: exempt from the tax liability below CHF 100,000 turnover a year at home and abroad (lit. c: 250,000 for non-profit
        // clubs, not modelled). How the year is judged (Art. 11, Art. 14) was not read: both limits to check.
        SmallBusinessLimit[] limits =
        [
            new(from2024, 100_000m, 100_000m) { ToCheck = [nameof(SmallBusinessLimit.PreviousYear), nameof(SmallBusinessLimit.CurrentYear)], Source = ChMwstg },
        ];

        // CHF with the rounding to five centimes (V-03 model; the amount to pay is rounded, the tax is not).
        // Liechtenstein is inland for the Swiss VAT (ESTV, BAZG 52.01); Buesingen (DE, 78266) too, but it cannot be told by the country: chosen by
        // hand. Art. 26 Abs. 2 lit. a: the invoice names the registration number; the tax number replaces nothing.
        return new TaxProfile(ch, "CHF", 0.05m, rates, list, limits)
        {
            TextVariant = "ch",
            PostalCodeDigits = 4,
            AlsoInland = ["LI"],
            TaxNumberReplacesVatId = false,
            VatIdLabelKey = TaxTexts.VatIdCh,
            ToCheck = [nameof(TaxProfile.AlsoInland), nameof(TaxProfile.TaxNumberReplacesVatId)],
            TaxNameKey = TaxTexts.NameCh,
            PaymentSlip = PaymentSlip.SwissQrBill,
            ServiceToConsumerAbroad = TaxCaseKeys.OutsideScope,
            Sources = [ChEstvRates, ChMwstg, ChInland],
        };
    }
}
