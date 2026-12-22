namespace MatBiz.Domain.Tax;

/// <summary>
/// The tax rules of one country as data: currency, cash rounding, dated rates per class and the tax cases. Immutable; the constructor
/// refuses data that cannot be right (overlapping rates of one class, duplicate case keys), because such a profile is a programming error,
/// not a business error.
/// </summary>
public sealed class TaxProfile
{
    /// <param name="country">ISO code of the country, e.g. <c>DE</c>.</param>
    /// <param name="currency">ISO code of the currency, e.g. <c>EUR</c>.</param>
    /// <param name="cashRounding">The smallest cash amount (0.01; 0.05 in Switzerland).</param>
    /// <param name="rates">The rates; may hold rates of other countries for <see cref="TaxRateRule.Destination"/>.</param>
    /// <param name="cases">The tax cases.</param>
    /// <param name="smallBusinessLimits">The limits of the small business scheme.</param>
    /// <exception cref="ArgumentException">Two rates of the same country and class overlap, a rate ends before it starts, or two cases share a key.</exception>
    public TaxProfile(string country, string currency, decimal cashRounding, IEnumerable<TaxRate> rates, IEnumerable<TaxCase> cases,
        IEnumerable<SmallBusinessLimit> smallBusinessLimits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(country);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        Country = country.Trim().ToUpperInvariant();
        Currency = currency.Trim().ToUpperInvariant();
        CashRounding = cashRounding;
        Rates = [.. rates.Select(r => r with { Country = r.Country.Trim().ToUpperInvariant() }).OrderBy(r => r.Country, StringComparer.Ordinal).ThenBy(r => r.RateClass, StringComparer.Ordinal).ThenBy(r => r.ValidFrom)];
        Cases = [.. cases.OrderBy(c => c.Sort).ThenBy(c => c.Key, StringComparer.Ordinal)];
        SmallBusinessLimits = [.. smallBusinessLimits.OrderBy(l => l.ValidFrom)];

        foreach (var rate in Rates)
        {
            if (rate.ValidTo is { } end && end < rate.ValidFrom)
            {
                throw new ArgumentException($"The rate {rate.Country}/{rate.RateClass} from {rate.ValidFrom:yyyy-MM-dd} ends before it starts.", nameof(rates));
            }
        }

        foreach (var group in Rates.GroupBy(r => (r.Country, r.RateClass)))
        {
            var list = group.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++)
                {
                    if (list[i].Overlaps(list[j]))
                    {
                        throw new ArgumentException(
                            $"The rates {group.Key.Country}/{group.Key.RateClass} from {list[i].ValidFrom:yyyy-MM-dd} and from {list[j].ValidFrom:yyyy-MM-dd} overlap.",
                            nameof(rates));
                    }
                }
            }
        }

        var duplicate = Cases.GroupBy(c => c.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"The tax case '{duplicate.Key}' is there more than once.", nameof(cases));
        }
    }

    /// <summary>ISO code of the country, e.g. <c>DE</c>.</summary>
    public string Country { get; }

    /// <summary>ISO code of the currency, e.g. <c>EUR</c>.</summary>
    public string Currency { get; }

    /// <summary>The smallest cash amount.</summary>
    public decimal CashRounding { get; }

    /// <summary>All rates, ordered by country, class and start.</summary>
    public IReadOnlyList<TaxRate> Rates { get; }

    /// <summary>All tax cases, ordered by <see cref="TaxCase.Sort"/>.</summary>
    public IReadOnlyList<TaxCase> Cases { get; }

    /// <summary>The limits of the small business scheme, oldest first.</summary>
    public IReadOnlyList<SmallBusinessLimit> SmallBusinessLimits { get; }

    /// <summary>The tax case with <paramref name="key"/>, or null.</summary>
    public TaxCase? Case(string? key) => key is null ? null : Cases.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.Ordinal));

    /// <summary>Whether any rate of the profile (in any country) has the class <paramref name="rateClass"/>.</summary>
    public bool KnowsClass(string? rateClass)
        => rateClass is not null && Rates.Any(r => string.Equals(r.RateClass, rateClass, StringComparison.Ordinal));

    /// <summary>
    /// The rate of <paramref name="rateClass"/> whose period contains <paramref name="date"/> (the date of supply), in
    /// <paramref name="country"/> or, without one, in the country of the profile; null when none applies.
    /// </summary>
    public TaxRate? Rate(string rateClass, DateOnly date, string? country = null)
    {
        var land = string.IsNullOrWhiteSpace(country) ? Country : country.Trim().ToUpperInvariant();
        return Rates.FirstOrDefault(r => string.Equals(r.Country, land, StringComparison.Ordinal)
            && string.Equals(r.RateClass, rateClass, StringComparison.Ordinal) && r.Applies(date));
    }

    /// <summary>
    /// A copy of this profile with <paramref name="rates"/> and <paramref name="cases"/> laid over it: a rate with the same country, class and
    /// start replaces the old one, a case with the same key replaces the old one, everything else is added. This is how the data of a company
    /// (S-01, e.g. rates of other EU countries for <c>oss</c>) and further country profiles (X-04) come in.
    /// </summary>
    /// <exception cref="ArgumentException">The result has overlapping rates of one class.</exception>
    public TaxProfile With(IEnumerable<TaxRate>? rates = null, IEnumerable<TaxCase>? cases = null)
    {
        var newRates = (rates ?? []).ToList();
        var newCases = (cases ?? []).ToList();
        var keptRates = Rates.Where(r => !newRates.Any(n => string.Equals(n.Country.Trim(), r.Country, StringComparison.OrdinalIgnoreCase)
            && string.Equals(n.RateClass, r.RateClass, StringComparison.Ordinal) && n.ValidFrom == r.ValidFrom));
        var keptCases = Cases.Where(c => !newCases.Any(n => string.Equals(n.Key, c.Key, StringComparison.Ordinal)));
        return new TaxProfile(Country, Currency, CashRounding, [.. keptRates, .. newRates], [.. keptCases, .. newCases],
            SmallBusinessLimits);
    }
}
