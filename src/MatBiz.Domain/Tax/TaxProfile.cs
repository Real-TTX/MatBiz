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

    /// <summary>Whether the country of the profile is a member state of the EU (the EU cases and their suggestions apply only then).</summary>
    public bool InEu => EuCountries.Contains(Country);

    /// <summary>
    /// The key in <see cref="TaxTexts"/> of the word for the tax on documents ("MWST" in Switzerland); null takes the word of the paper
    /// ("Umsatzsteuer", "VAT").
    /// </summary>
    public string? TaxNameKey { get; init; }

    /// <summary>The payment part printed with an invoice that falls due (<see cref="Tax.PaymentSlip.SwissQrBill"/> in Switzerland).</summary>
    public PaymentSlip PaymentSlip { get; init; }

    /// <summary>
    /// The case <see cref="TaxEngine.Suggest"/> proposes for a service to a consumer abroad outside the EU (DE and AT: <c>taxable</c>; CH:
    /// <c>outside-scope</c>, as the place of a service is where its recipient lives, Art. 8 Abs. 1 MWSTG).
    /// </summary>
    public string ServiceToConsumerAbroad { get; init; } = TaxCaseKeys.Taxable;

    /// <summary>The official sources of the profile and when they were read; empty for the German profile, whose sources are report 09 (V-03).</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>
    /// The countries that count as inland besides <see cref="Country"/> (Switzerland: Liechtenstein, ESTV and BAZG name it inland); a partner
    /// there is treated as a domestic one by <see cref="TaxEngine.Suggest"/> and <see cref="TaxEngine.Check"/>. Buesingen (DE) is chosen by hand.
    /// </summary>
    public IReadOnlyList<string> AlsoInland { get; init; } = [];

    /// <summary>Whether <paramref name="country"/> (ISO code) is inland for this profile: its own country or one of <see cref="AlsoInland"/>.</summary>
    public bool IsInland(string? country)
    {
        var code = EuCountries.Normalize(country);
        return code == Country || AlsoInland.Contains(code, StringComparer.Ordinal);
    }

    /// <summary>
    /// The gross total above which an invoice to a business names the VAT ID of the buyer (Austria: EUR 10,000, Par. 11 Abs. 1 Z 3 lit. b UStG
    /// 1994); null for no such rule. A missing number is a notice, not a block (<see cref="ToCheck"/>).
    /// </summary>
    public decimal? BuyerVatIdAbove { get; init; }

    /// <summary>
    /// The gross total in <see cref="Currency"/> up to which an invoice needs neither number nor buyer, tax number and day of supply (Germany: EUR 250,
    /// Par. 33 UStDV; docs/rebuild/research, report 09); null where nobody checked a limit: there every detail is asked for. Only for notices at an
    /// invoice that came in (<see cref="ToCheck"/>).
    /// </summary>
    public decimal? SmallInvoiceUpTo { get; init; }

    /// <summary>Whether an invoice over <paramref name="gross"/> in <paramref name="currency"/> is a small one (<see cref="SmallInvoiceUpTo"/>).</summary>
    public bool IsSmallInvoice(decimal gross, string? currency)
        => SmallInvoiceUpTo is { } limit && string.Equals(currency, Currency, StringComparison.OrdinalIgnoreCase) && Math.Abs(gross) <= limit;

    /// <summary>
    /// Whether the tax number may stand on an invoice instead of the VAT ID of the company (Germany, Par. 14 Abs. 4 Nr. 2 UStG); false where the
    /// VAT number is required (Austria, Switzerland): then the paper names the VAT number and a document without one gets a notice.
    /// </summary>
    public bool TaxNumberReplacesVatId { get; init; } = true;

    /// <summary>The key in <see cref="TaxTexts"/> of the word for the VAT number on the paper ("UID-Nr.", "MWST-Nr."); null takes the word of the paper.</summary>
    public string? VatIdLabelKey { get; init; }

    /// <summary>
    /// How many digits a postal code of the country has (DE 5, AT and CH 4); null for no check. Only a plausibility check for a notice at the
    /// document (X-04: a contact whose country does not fit its postal code), no tax value.
    /// </summary>
    public int? PostalCodeDigits { get; init; }

    /// <summary>Whether <paramref name="postalCode"/> has the form of the country; true when there is nothing to check.</summary>
    public bool PostalCodeFits(string? postalCode)
    {
        var code = postalCode?.Trim() ?? string.Empty;
        return PostalCodeDigits is not { } digits || code.Length == 0 || (code.Length == digits && code.All(c => c is >= '0' and <= '9'));
    }

    /// <summary>Names of the values of the profile itself that a tax adviser still has to confirm (S-04).</summary>
    public IReadOnlyList<string> ToCheck { get; init; } = [];

    /// <summary>
    /// The variant of the texts of the country (<c>at</c>, <c>ch</c>; null for Germany): a name of a case or class with the key
    /// <c>tax.case.&lt;variant&gt;.&lt;key&gt;</c> (<c>tax.class.&lt;variant&gt;.&lt;class&gt;</c>) replaces the German one (<see cref="CaseNameKey"/>).
    /// </summary>
    public string? TextVariant { get; init; }

    /// <summary>The key in <see cref="TaxTexts"/> of the name of the case <paramref name="caseKey"/> in this country.</summary>
    public string CaseNameKey(string caseKey) => Variant(TaxTexts.CaseName(caseKey), "tax.case.");

    /// <summary>The key in <see cref="TaxTexts"/> of the name of the rate class <paramref name="rateClass"/> in this country.</summary>
    public string ClassNameKey(string rateClass) => Variant(TaxTexts.ClassName(rateClass), "tax.class.");

    /// <summary>
    /// The key in <see cref="TaxTexts"/> of the mark a line of the case <paramref name="caseKey"/> has on paper in place of a rate ("§ 25a"), in this country; null
    /// for a case whose lines name their rate. A case with a mark states no tax: neither the lines nor the totals may show one.
    /// </summary>
    public string? CaseMarkKey(string caseKey) => Variant(TaxTexts.CaseMark(caseKey), "tax.mark.") is var key && TaxTexts.Has(key) ? key : null;

    private string Variant(string key, string prefix)
        => TextVariant is { Length: > 0 } variant && TaxTexts.Has(prefix + variant + "." + key[prefix.Length..])
            ? prefix + variant + "." + key[prefix.Length..]
            : key;

    /// <summary>
    /// The notes a company wrote itself (S-01), by key. A key is <see cref="OwnNoteKey"/> of the note it replaces and never changes its text: a document keeps the wording it was issued
    /// with, as it keeps the key.
    /// </summary>
    public IReadOnlyDictionary<string, TaxNote> OwnNotes { get; init; } = new Dictionary<string, TaxNote>(StringComparer.Ordinal);

    private const string OwnNoteMark = ".own.";

    /// <summary>The key of the <paramref name="version"/>th wording a company gave the note <paramref name="noteKey"/> (<c>tax.note.export.own.2</c>).</summary>
    public static string OwnNoteKey(string noteKey, int version) => StandardNoteKey(noteKey) + OwnNoteMark + version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The key of the note in <see cref="TaxTexts"/> behind <paramref name="noteKey"/>: itself when it is none of a company.</summary>
    public static string StandardNoteKey(string noteKey)
    {
        ArgumentNullException.ThrowIfNull(noteKey);
        var mark = noteKey.LastIndexOf(OwnNoteMark, StringComparison.Ordinal);
        return mark < 0 ? noteKey : noteKey[..mark];
    }

    /// <summary>
    /// The text of the note <paramref name="noteKey"/> in <paramref name="language"/>: the company's own wording, else the standard one, also in a language it wrote none in and for an
    /// own key nobody knows any more.
    /// </summary>
    public string NoteText(string noteKey, string? language)
    {
        ArgumentNullException.ThrowIfNull(noteKey);
        var english = language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return OwnNotes.TryGetValue(noteKey, out var own) && (english ? own.En : own.De) is { Length: > 0 } text ? text : TaxTexts.Get(StandardNoteKey(noteKey), language);
    }

    /// <summary>
    /// The cases of <paramref name="direction"/> to choose from, in their order: the active ones, and those named in <paramref name="keep"/> (the one a document has, the one the engine
    /// suggests), so nothing that is there disappears from a choice.
    /// </summary>
    public IReadOnlyList<TaxCase> Offered(TaxDirection direction, params string?[] keep)
        => [.. Cases.Where(c => c.Direction == direction && (c.Active || keep.Contains(c.Key, StringComparer.Ordinal)))];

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
    /// (S-01, e.g. rates of other EU countries for <c>oss</c>) and further country profiles (X-04) come in. <paramref name="notes"/> are added to
    /// <see cref="OwnNotes"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The result has overlapping rates of one class.</exception>
    public TaxProfile With(IEnumerable<TaxRate>? rates = null, IEnumerable<TaxCase>? cases = null, IEnumerable<KeyValuePair<string, TaxNote>>? notes = null)
    {
        var newRates = (rates ?? []).ToList();
        var newCases = (cases ?? []).ToList();
        var keptRates = Rates.Where(r => !newRates.Any(n => string.Equals(n.Country.Trim(), r.Country, StringComparison.OrdinalIgnoreCase)
            && string.Equals(n.RateClass, r.RateClass, StringComparison.Ordinal) && n.ValidFrom == r.ValidFrom));
        var keptCases = Cases.Where(c => !newCases.Any(n => string.Equals(n.Key, c.Key, StringComparison.Ordinal)));
        return Copy([.. keptRates, .. newRates], [.. keptCases, .. newCases], notes);
    }

    private TaxProfile Copy(IEnumerable<TaxRate> rates, IEnumerable<TaxCase> cases, IEnumerable<KeyValuePair<string, TaxNote>>? notes) =>
        new(Country, Currency, CashRounding, rates, cases, SmallBusinessLimits)
        {
            TaxNameKey = TaxNameKey,
            PaymentSlip = PaymentSlip,
            ServiceToConsumerAbroad = ServiceToConsumerAbroad,
            Sources = Sources,
            TextVariant = TextVariant,
            AlsoInland = AlsoInland,
            BuyerVatIdAbove = BuyerVatIdAbove,
            SmallInvoiceUpTo = SmallInvoiceUpTo,
            TaxNumberReplacesVatId = TaxNumberReplacesVatId,
            VatIdLabelKey = VatIdLabelKey,
            ToCheck = ToCheck,
            PostalCodeDigits = PostalCodeDigits,
            OwnNotes = notes is null ? OwnNotes : OwnNotes.Concat(notes).GroupBy(n => n.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal),
        };

    /// <summary>
    /// A copy of this profile with the data of a company over it (S-01): its rates win, and what a rate of the profile shares with them is cut away, so a new standard rate from the first of
    /// January ends the old one on the day before. The company's own rates must not overlap each other.
    /// </summary>
    /// <exception cref="ArgumentException">Two of the company's rates of one class overlap.</exception>
    public TaxProfile WithOwn(IEnumerable<TaxRate>? rates = null, IEnumerable<TaxCase>? cases = null, IEnumerable<KeyValuePair<string, TaxNote>>? notes = null)
    {
        var own = (rates ?? []).Select(r => r with { Country = r.Country.Trim().ToUpperInvariant() }).ToList();
        var kept = Rates.SelectMany(r => Cut(r, own.Where(o => o.Country == r.Country && string.Equals(o.RateClass, r.RateClass, StringComparison.Ordinal))));
        return Copy([.. kept, .. own], Cases, null).With(null, cases, notes);
    }

    /// <summary>What is left of <paramref name="rate"/> beside the rates that replace it.</summary>
    private static IEnumerable<TaxRate> Cut(TaxRate rate, IEnumerable<TaxRate> own)
    {
        var from = rate.ValidFrom;
        foreach (var other in own.Where(o => o.Overlaps(rate)).OrderBy(o => o.ValidFrom))
        {
            if (other.ValidFrom > from)
            {
                yield return rate with { ValidFrom = from, ValidTo = other.ValidFrom.AddDays(-1) };
            }

            if (other.ValidTo is not { } end || end == DateOnly.MaxValue)
            {
                yield break;
            }

            from = end.AddDays(1);
        }

        if (rate.ValidTo is null || from <= rate.ValidTo)
        {
            yield return rate with { ValidFrom = from };
        }
    }

    /// <summary><paramref name="amount"/> rounded to the <see cref="CashRounding"/> of the profile (<see cref="TaxMath.CashRound"/>).</summary>
    public decimal Payable(decimal amount) => TaxMath.CashRound(amount, CashRounding);
}

/// <summary>A note on documents in the words of a company (S-01).</summary>
/// <param name="De">The German text; empty takes the standard one.</param>
/// <param name="En">The English text; empty takes the standard one.</param>
public sealed record TaxNote(string? De, string? En);
