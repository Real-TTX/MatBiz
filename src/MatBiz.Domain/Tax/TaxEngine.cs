namespace MatBiz.Domain.Tax;

/// <summary>
/// The one place that decides about VAT: which rate and category a position gets (<see cref="Decide"/>), which case fits a document
/// (<see cref="Suggest"/>) and what is missing for a chosen case (<see cref="Check"/>). Pure functions over a <see cref="TaxProfile"/>;
/// no module works out tax on its own.
/// </summary>
public static class TaxEngine
{
    /// <summary>
    /// The decision for a position with tax case <paramref name="caseKey"/> and rate class <paramref name="rateClass"/>, supplied on
    /// <paramref name="supplyDate"/> (the date of supply, not the date of the document). <see cref="TaxRateRule.ByClass"/>: the rate of
    /// the class in the country of the profile; <see cref="TaxRateRule.None"/>: 0 (the class is kept for information, e.g. for the margin
    /// scheme); <see cref="TaxRateRule.Destination"/>: the rate of the class in <paramref name="destinationCountry"/>. A case of category S
    /// at 0 % becomes Z.
    /// </summary>
    /// <returns>The decision, or a problem: <c>tax_case_unknown</c>, <c>tax_class_unknown</c>, <c>tax_rate_missing</c>.</returns>
    public static TaxResult<TaxDecision> Decide(TaxProfile profile, string? caseKey, string? rateClass, DateOnly supplyDate, string? destinationCountry = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Case(caseKey) is not { } taxCase)
        {
            return TaxResult<TaxDecision>.Fail(TaxProblems.CaseUnknown, "CaseKey");
        }

        if (string.IsNullOrWhiteSpace(rateClass))
        {
            rateClass = null;
        }

        if ((rateClass is not null && !profile.KnowsClass(rateClass)) || (rateClass is null && taxCase.RateRule != TaxRateRule.None))
        {
            return TaxResult<TaxDecision>.Fail(TaxProblems.ClassUnknown, "RateClass");
        }

        decimal percent;
        switch (taxCase.RateRule)
        {
            case TaxRateRule.None:
                percent = 0m;
                break;

            case TaxRateRule.Destination:
                if (string.IsNullOrWhiteSpace(destinationCountry))
                {
                    return TaxResult<TaxDecision>.Fail(TaxProblems.RateMissing, "DestinationCountry");
                }

                if (profile.Rate(rateClass!, supplyDate, EuCountries.Normalize(destinationCountry)) is not { } destinationRate)
                {
                    return TaxResult<TaxDecision>.Fail(TaxProblems.RateMissing, "SupplyDate");
                }

                percent = destinationRate.Percent;
                break;

            default:
                if (profile.Rate(rateClass!, supplyDate) is not { } rate)
                {
                    return TaxResult<TaxDecision>.Fail(TaxProblems.RateMissing, "SupplyDate");
                }

                percent = rate.Percent;
                break;
        }

        var category = taxCase.Category == TaxCategory.S && percent == 0m ? TaxCategory.Z : taxCase.Category;
        return TaxResult<TaxDecision>.Ok(new TaxDecision(taxCase.Key, rateClass, percent, category, taxCase.ExemptionCode, taxCase.NoteKey, taxCase.SelfAssessed));
    }

    /// <summary>
    /// Whether a supply from <paramref name="from"/> to <paramref name="to"/> meets another rate than that of its last day, the one <see cref="Decide"/> is asked for (<see cref="SupplyDay"/>).
    /// A day without a rate says nothing. Who supplied in parts bills each part with its own rate, on lines or documents of their own.
    /// </summary>
    public static bool RateChanges(TaxProfile profile, string? caseKey, string? rateClass, DateOnly from, DateOnly to, string? destinationCountry = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (from >= to || Decide(profile, caseKey, rateClass, to, destinationCountry).Value is not { } last)
        {
            return false;
        }

        return profile.Rates.Where(r => r.RateClass == rateClass && r.ValidFrom > from && r.ValidFrom <= to).Select(r => r.ValidFrom).Append(from).Distinct()
            .Any(day => Decide(profile, caseKey, rateClass, day, destinationCountry).Value is { } decision && decision.Percent != last.Percent);
    }

    /// <summary>
    /// The key of the tax case the engine suggests for <paramref name="situation"/>. Only a suggestion to a human, who may pick any other
    /// case; <c>reverse-charge</c> (§ 13b inland), <c>exempt</c> and <c>margin</c> are never suggested. The table is the one of package V-03
    /// and is to be checked by a tax adviser (S-04); it is no legal advice.
    /// </summary>
    /// <remarks>
    /// Output: small business → <c>small-business</c>; partner in the country of the profile → <c>taxable</c>; partner in another EU
    /// country: business with VAT ID and company with VAT ID → <c>intra-eu-supply</c> (goods) or <c>eu-service</c> (service), consumer
    /// buying goods from a company that uses OSS → <c>oss</c>, otherwise <c>taxable</c>; partner outside the EU: goods → <c>export</c>,
    /// service to a business → <c>outside-scope</c>, service to a consumer → <see cref="TaxProfile.ServiceToConsumerAbroad"/> (<c>taxable</c>;
    /// Switzerland: <c>outside-scope</c>). A profile outside the EU (Switzerland) treats every other country as outside the EU.
    /// Input: small business → <c>input-none</c>; supplier in the country of the profile → <c>input</c>; supplier in another EU country
    /// with VAT ID → <c>input-intra-eu</c> (goods) or <c>input-reverse-charge</c> (service); any other foreign supplier → <c>input-none</c>
    /// (the safe side: no input tax is suggested that a human has not chosen).
    /// </remarks>
    public static string Suggest(TaxProfile profile, TaxSituation situation)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(situation);
        var country = PartnerCountry(profile, situation);
        var home = profile.IsInland(country);
        var inEu = profile.InEu && !home && EuCountries.Contains(country);

        if (situation.Direction == TaxDirection.Input)
        {
            if (situation.CompanySmallBusiness)
            {
                return TaxCaseKeys.InputNone;
            }

            if (home)
            {
                return TaxCaseKeys.Input;
            }

            if (inEu && VatId.IsPlausible(situation.PartnerVatId))
            {
                return situation.Supply == SupplyKind.Goods ? TaxCaseKeys.InputIntraEu : TaxCaseKeys.InputReverseCharge;
            }

            return TaxCaseKeys.InputNone;
        }

        if (situation.CompanySmallBusiness)
        {
            return TaxCaseKeys.SmallBusiness;
        }

        if (home)
        {
            return TaxCaseKeys.Taxable;
        }

        if (inEu)
        {
            if (situation.PartnerIsBusiness && VatId.IsPlausible(situation.PartnerVatId) && VatId.IsPlausible(situation.CompanyVatId))
            {
                return situation.Supply == SupplyKind.Goods ? TaxCaseKeys.IntraEuSupply : TaxCaseKeys.EuService;
            }

            if (!situation.PartnerIsBusiness && situation.CompanyUsesOss && situation.Supply == SupplyKind.Goods)
            {
                return TaxCaseKeys.Oss;
            }

            return TaxCaseKeys.Taxable;
        }

        if (situation.Supply == SupplyKind.Goods)
        {
            return TaxCaseKeys.Export;
        }

        return situation.PartnerIsBusiness ? TaxCaseKeys.OutsideScope : profile.ServiceToConsumerAbroad;
    }

    /// <summary>
    /// What is wrong when <paramref name="caseKey"/> is used in <paramref name="situation"/>: the <see cref="TaxCase.Requires"/> of the
    /// case, plus two rules of § 19 UStG (a small business charges no tax; <c>small-business</c> needs a small business). Empty when
    /// nothing is wrong. <see cref="TaxRequirement.LineOnly"/> is a rule of the document core and not checked here.
    /// </summary>
    public static IReadOnlyList<TaxProblem> Check(TaxProfile profile, string? caseKey, TaxSituation situation, string? exemptionReason)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(situation);
        if (profile.Case(caseKey) is not { } taxCase)
        {
            return [new TaxProblem(TaxProblems.CaseUnknown, "CaseKey")];
        }

        var problems = new List<TaxProblem>();
        if (taxCase.Direction != situation.Direction)
        {
            problems.Add(new TaxProblem(TaxProblems.DirectionMismatch, "CaseKey"));
        }

        // § 19 UStG: a small business shows no tax on its sales (to check, S-04, together with the table of the cases).
        if (situation.CompanySmallBusiness && taxCase.Direction == TaxDirection.Output && taxCase.RateRule != TaxRateRule.None)
        {
            problems.Add(new TaxProblem(TaxProblems.SmallBusinessOnly, "CompanySmallBusiness"));
        }

        var requires = taxCase.Requires;
        var country = PartnerCountry(profile, situation);
        var home = profile.IsInland(country);

        if (requires.HasFlag(TaxRequirement.SmallBusiness) && !situation.CompanySmallBusiness)
        {
            problems.Add(new TaxProblem(TaxProblems.NotSmallBusiness, "CompanySmallBusiness"));
        }

        if (requires.HasFlag(TaxRequirement.ExemptionReason) && string.IsNullOrWhiteSpace(exemptionReason))
        {
            problems.Add(new TaxProblem(TaxProblems.ExemptionReasonMissing, "ExemptionReason"));
        }

        if (requires.HasFlag(TaxRequirement.SellerVatId))
        {
            AddVatIdProblem(problems, situation.CompanyVatId, TaxProblems.SellerVatIdMissing, TaxProblems.SellerVatIdInvalid, "CompanyVatId");
        }

        if (requires.HasFlag(TaxRequirement.BuyerVatId))
        {
            AddVatIdProblem(problems, situation.PartnerVatId, TaxProblems.BuyerVatIdMissing, TaxProblems.BuyerVatIdInvalid, "PartnerVatId");
        }

        if (requires.HasFlag(TaxRequirement.BuyerBusiness) && !situation.PartnerIsBusiness)
        {
            problems.Add(new TaxProblem(TaxProblems.BuyerNotBusiness, "PartnerIsBusiness"));
        }

        if (requires.HasFlag(TaxRequirement.BuyerConsumer) && situation.PartnerIsBusiness)
        {
            problems.Add(new TaxProblem(TaxProblems.BuyerIsBusiness, "PartnerIsBusiness"));
        }

        var countryAllowed = (!requires.HasFlag(TaxRequirement.BuyerInEu) || (!home && EuCountries.Contains(country)))
            && (!requires.HasFlag(TaxRequirement.BuyerOutsideEu) || !EuCountries.Contains(country))
            && (!requires.HasFlag(TaxRequirement.BuyerAbroad) || !home);
        if (!countryAllowed)
        {
            problems.Add(new TaxProblem(TaxProblems.BuyerCountryNotAllowed, "PartnerCountry"));
        }
        else if (requires.HasFlag(TaxRequirement.BuyerInEu) && requires.HasFlag(TaxRequirement.BuyerVatId)
            && VatId.IsPlausible(situation.PartnerVatId) && profile.IsInland(VatId.Country(situation.PartnerVatId)))
        {
            // the VAT ID of the buyer is one of the seller's own country: the buyer is no business of another member state (X-04)
            problems.Add(new TaxProblem(TaxProblems.BuyerVatIdDomestic, "PartnerVatId"));
        }

        return problems;
    }

    private static string PartnerCountry(TaxProfile profile, TaxSituation situation)
        => string.IsNullOrWhiteSpace(situation.PartnerCountry) ? profile.Country : EuCountries.Normalize(situation.PartnerCountry);

    private static void AddVatIdProblem(List<TaxProblem> problems, string? vatId, string missing, string invalid, string field)
    {
        if (string.IsNullOrWhiteSpace(vatId))
        {
            problems.Add(new TaxProblem(missing, field));
        }
        else if (!VatId.IsPlausible(vatId))
        {
            problems.Add(new TaxProblem(invalid, field));
        }
    }
}
