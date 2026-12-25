using System.Text.Json.Serialization;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>What a line of the recapitulative statement is about. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RecapitulativeKind>))]
public enum RecapitulativeKind
{
    /// <summary>Goods to a business in another member state.</summary>
    Goods,

    /// <summary>A service to a business in another member state.</summary>
    Service,
}

/// <summary>A line of the recapitulative statement.</summary>
/// <param name="VatId">The VAT ID of the customer without blanks and dots, a Greek one with <c>EL</c>; empty when the document names none.</param>
/// <param name="Kind">Goods or service.</param>
/// <param name="Partner">The name of the customer on the last document.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Net">The sum of the bases.</param>
/// <param name="Plausible">Whether the VAT ID is written like one.</param>
public sealed record RecapitulativeLine(string VatId, RecapitulativeKind Kind, string? Partner, int Documents, decimal Net, bool Plausible);

/// <summary>A line of the overview of the one-stop shop.</summary>
/// <param name="Country">The country the goods went to; empty when the document names none.</param>
/// <param name="Percent">The rate there.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Net">The base.</param>
/// <param name="Tax">The tax.</param>
public sealed record OssLine(string Country, decimal Percent, int Documents, decimal Net, decimal Tax);

/// <summary>Where a turnover stands against its limit. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxLimitLevel>))]
public enum TaxLimitLevel
{
    /// <summary>Less than 80 percent.</summary>
    Below,

    /// <summary>80 percent or more.</summary>
    Near,

    /// <summary>More than the limit.</summary>
    Exceeded,
}

/// <summary>The statements beside the VAT return as pure rules over its entries: recapitulative statement, one-stop shop, the limits of the small business.</summary>
public static class TaxStatements
{
    /// <summary>From this share on a turnover is near its limit.</summary>
    public const decimal NearShare = 0.8m;

    /// <summary>
    /// The recapitulative statement: the bases of the cases with <see cref="TaxCase.RecapitulativeStatement"/> per VAT ID, goods and services apart. Goods are the cases of category K
    /// (intra-community supply), everything else is a service. An amount without a VAT ID has a line of its own, so nothing disappears.
    /// </summary>
    public static IReadOnlyList<RecapitulativeLine> Recapitulative(IEnumerable<VatEntry> entries, TaxProfile profile)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(profile);
        return
        [
            .. entries.Select(e => (Entry: e, Case: profile.Case(e.TaxCase)))
                .Where(e => e.Case is { RecapitulativeStatement: true })
                .GroupBy(e => (VatId: VatId.Reported(e.Entry.PartnerVatId), Kind: e.Case!.Category == TaxCategory.K ? RecapitulativeKind.Goods : RecapitulativeKind.Service))
                .Select(g => new RecapitulativeLine(
                    g.Key.VatId,
                    g.Key.Kind,
                    g.OrderByDescending(e => e.Entry.Date).First().Entry.Partner,
                    g.Select(e => e.Entry.DocumentId).Distinct().Count(),
                    g.Sum(e => e.Entry.Net),
                    VatId.IsPlausible(g.Key.VatId)))
                .OrderBy(l => l.VatId, StringComparer.Ordinal).ThenBy(l => l.Kind),
        ];
    }

    /// <summary>The overview of the one-stop shop: base and tax of the cases taxed where the goods go (<see cref="TaxRateRule.Destination"/>) per country and rate.</summary>
    public static IReadOnlyList<OssLine> Oss(IEnumerable<VatEntry> entries, TaxProfile profile)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(profile);
        return
        [
            .. entries.Where(e => profile.Case(e.TaxCase) is { RateRule: TaxRateRule.Destination })
                .GroupBy(e => (Country: EuCountries.Normalize(e.PartnerCountry), e.Percent))
                .Select(g => new OssLine(g.Key.Country, g.Key.Percent, g.Select(e => e.DocumentId).Distinct().Count(), g.Sum(e => e.Net), g.Sum(e => e.Tax)))
                .OrderBy(l => l.Country, StringComparer.Ordinal).ThenByDescending(l => l.Percent),
        ];
    }

    /// <summary>
    /// The net amount of the distance sales the threshold looks at: everything taxed where the goods go, and what was taxed at home, or not at all by a small business, although a consumer in another member state
    /// bought it (the threshold holds for a small business too; used goods under the margin scheme do not count). A service to such a consumer counts too, as a document does not say which of its lines are goods: the sum may be too high, never too low (S-04).
    /// </summary>
    public static decimal DistanceSales(IEnumerable<VatEntry> entries, TaxProfile profile)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(profile);
        return entries.Where(e => IsDistanceSale(e, profile)).Sum(e => e.Net);
    }

    /// <summary>Whether <paramref name="entry"/> counts for <see cref="DistanceSales"/>.</summary>
    public static bool IsDistanceSale(VatEntry entry, TaxProfile profile)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(profile);
        return entry.Direction == TaxDirection.Output && profile.Case(entry.TaxCase) is { } taxCase
            && (taxCase.RateRule == TaxRateRule.Destination
                || ((taxCase.RateRule == TaxRateRule.ByClass || taxCase.Key == TaxCaseKeys.SmallBusiness)
                    && entry.PartnerIsBusiness == false && !profile.IsInland(entry.PartnerCountry ?? profile.Country) && EuCountries.Contains(entry.PartnerCountry)));
    }

    /// <summary>
    /// The turnover the limits of the small business look at: every sale but those taxed abroad (categories O and AE to another country: not taxable here), net, or with
    /// tax where the limit is a gross one. Without the exempt sales (<see cref="ExemptTurnover"/>): most of them do not count, some do, and only a person can tell. It goes by the day of
    /// supply; the law counts money received (S-04).
    /// </summary>
    public static decimal SmallBusinessTurnover(IEnumerable<VatEntry> entries, bool gross)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Where(CountsForSmallBusiness).Sum(e => gross ? e.Net + e.Tax : e.Net);
    }

    /// <summary>
    /// The exempt sales beside <see cref="SmallBusinessTurnover"/>. Section 19 (2) UStG (in Austria section 6 (1) no. 27, in Switzerland article 10 (2) with 21) leaves out most exempt sales, but
    /// not every one, and the document has its reason only as free text (S-04).
    /// </summary>
    public static decimal ExemptTurnover(IEnumerable<VatEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Where(e => e is { Direction: TaxDirection.Output, TaxCase: TaxCaseKeys.Exempt }).Sum(e => e.Net);
    }

    /// <summary>Whether <paramref name="entry"/> counts for <see cref="SmallBusinessTurnover"/>.</summary>
    public static bool CountsForSmallBusiness(VatEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Direction == TaxDirection.Output && entry.TaxCase is not (TaxCaseKeys.OutsideScope or TaxCaseKeys.EuService or TaxCaseKeys.Oss or TaxCaseKeys.Exempt);
    }

    /// <summary>The limits that hold on <paramref name="day"/>; null when the profile knows none for it.</summary>
    public static SmallBusinessLimit? LimitOn(TaxProfile profile, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.SmallBusinessLimits.LastOrDefault(l => l.ValidFrom <= day);
    }

    /// <summary>Where <paramref name="turnover"/> stands against <paramref name="limit"/>: exactly the limit is not more than it.</summary>
    public static TaxLimitLevel LevelOf(decimal turnover, decimal limit) =>
        turnover > limit ? TaxLimitLevel.Exceeded : limit > 0m && turnover >= limit * NearShare ? TaxLimitLevel.Near : TaxLimitLevel.Below;
}
