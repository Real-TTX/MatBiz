using System.Globalization;
using System.Text.Json.Serialization;
using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>What an amount of the return comes from. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxEntrySource>))]
public enum TaxEntrySource
{
    /// <summary>An invoice of the company.</summary>
    Invoice,

    /// <summary>A credit note of the company.</summary>
    CreditNote,

    /// <summary>Cash discount a customer took.</summary>
    CashDiscount,

    /// <summary>An invoice of a supplier.</summary>
    SupplierInvoice,

    /// <summary>A credit note of a supplier.</summary>
    SupplierCreditNote,

    /// <summary>Cash discount the company took.</summary>
    SupplierCashDiscount,
}

/// <summary>
/// A tax line of a document (or the part of a cash discount) as the return sees it: at one tax case and rate, with its sign. What takes back is negative; every amount has two
/// places already, the return only adds up. Under the margin scheme it is the margin without its tax, the tax in it and the rate of that tax, not the line of the document, which states no tax.
/// </summary>
public sealed record VatEntry
{
    /// <summary>The document it belongs to: for a cash discount the invoice it was taken of.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>The type of the document.</summary>
    public string? DocumentType { get; init; }

    /// <summary>Its number.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>What the amount comes from.</summary>
    public TaxEntrySource Source { get; init; }

    /// <summary>The day that puts it into the period.</summary>
    public DateOnly Date { get; init; }

    /// <summary>The customer or the supplier.</summary>
    public string? Partner { get; init; }

    /// <summary>The VAT ID of the partner.</summary>
    public string? PartnerVatId { get; init; }

    /// <summary>The country of the partner.</summary>
    public string? PartnerCountry { get; init; }

    /// <summary>Whether the partner is a business; null when nobody knows.</summary>
    public bool? PartnerIsBusiness { get; init; }

    /// <summary>Sales or purchases.</summary>
    public TaxDirection Direction { get; init; }

    /// <summary>The key of the tax case.</summary>
    public required string TaxCase { get; init; }

    /// <summary>The rate.</summary>
    public decimal Percent { get; init; }

    /// <summary>The net amount.</summary>
    public decimal Net { get; init; }

    /// <summary>The tax the document shows.</summary>
    public decimal Tax { get; init; }

    /// <summary>The tax the company owes itself (reverse charge, acquisition).</summary>
    public decimal SelfAssessedTax { get; init; }

    /// <summary>Whether it is a document of its own, not a cash discount on one.</summary>
    public bool IsDocument => Source is not (TaxEntrySource.CashDiscount or TaxEntrySource.SupplierCashDiscount);
}

/// <summary>What an entry adds to a field. The figure of a field is the sum of its postings, nothing else.</summary>
/// <param name="Entry">The entry.</param>
/// <param name="Field">The key of the field.</param>
/// <param name="Base">What it adds to the base.</param>
/// <param name="Tax">What it adds to the tax.</param>
public sealed record VatPosting(VatEntry Entry, string Field, decimal Base, decimal Tax);

/// <summary>The figure of a field.</summary>
/// <param name="Field">The key of the field.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Base">The base.</param>
/// <param name="Tax">The tax.</param>
public sealed record VatFigure(string Field, int Documents, decimal Base, decimal Tax)
{
    /// <summary>Whether it says anything.</summary>
    public bool HasValue => Documents > 0;
}

/// <summary>A return worked out.</summary>
public sealed record VatReturnResult
{
    /// <summary>The form.</summary>
    public required VatReturnForm Form { get; init; }

    /// <summary>The figures of every field of the form, in its order.</summary>
    public required IReadOnlyList<VatFigure> Figures { get; init; }

    /// <summary>What the figures are made of.</summary>
    public required IReadOnlyList<VatPosting> Postings { get; init; }

    /// <summary>
    /// Entries that belong into the return and have no field of the form: an unknown case, a rate its case has no field for, or tax the rules would lose. They are in no
    /// figure; a person has to look at them.
    /// </summary>
    public required IReadOnlyList<VatEntry> Unassigned { get; init; }

    /// <summary>The tax the company owes.</summary>
    public decimal OutputTax { get; init; }

    /// <summary>The tax it takes off.</summary>
    public decimal InputTax { get; init; }

    /// <summary>What it pays; negative when it gets money back.</summary>
    public decimal Payable => OutputTax - InputTax;
}

/// <summary>
/// The arithmetic of the VAT return, the only place of it: which field an entry goes to (<see cref="TaxCase.ReportFields"/>) and what the fields add up to. It rounds nothing: every
/// entry has the cents of its document (the tax of a document is rounded once per case and rate, <see cref="TaxMath"/>), so a figure is the sum of the documents below it to the cent. That the
/// official form asks for bases in full euros is for whoever sends it (S-04, X-03).
/// </summary>
public static class VatReturnMath
{
    /// <summary>
    /// The return over <paramref name="entries"/> on <paramref name="form"/> with the tax cases of <paramref name="profile"/>. The net amount goes to the base field of the case, the
    /// tax to its tax field (to the base field when it has none) and to its input tax field; a self-assessed case fills both sides. A case without fields appears nowhere.
    /// </summary>
    /// <param name="form">The form.</param>
    /// <param name="entries">The entries.</param>
    /// <param name="profile">The tax cases.</param>
    /// <param name="noInputTax">The company takes no input tax off (a small business): what it owes itself it still owes, nothing is taken off.</param>
    public static VatReturnResult Compute(VatReturnForm form, IEnumerable<VatEntry> entries, TaxProfile profile, bool noInputTax = false)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(profile);
        var fields = form.Fields.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var cases = profile.Cases.ToDictionary(c => c.Key, StringComparer.Ordinal);
        var postings = new List<VatPosting>();
        var unassigned = new List<VatEntry>();
        foreach (var entry in entries)
        {
            if (Post(entry, cases.GetValueOrDefault(entry.TaxCase), fields, noInputTax) is not { } posted)
            {
                unassigned.Add(entry);
                continue;
            }

            postings.AddRange(posted);
        }

        return Result(form, postings, unassigned);
    }

    /// <summary>
    /// The same sums without a form, for a country MatBiz has none of: a line per tax case and rate, output before input. A self-assessed case stands on both sides. What is taxed
    /// where the goods go (<see cref="TaxRateRule.Destination"/>) belongs to the return of the one-stop shop and is left out here; every other entry has its place, so nothing is unassigned.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <param name="profile">The tax cases.</param>
    /// <param name="noInputTax">As at <see cref="Compute"/>.</param>
    public static VatReturnResult ComputeByCase(IEnumerable<VatEntry> entries, TaxProfile profile, bool noInputTax = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(profile);
        var output = new Dictionary<(string Case, decimal Percent), VatFormField>();
        var input = new Dictionary<(string Case, decimal Percent), VatFormField>();
        var postings = new List<VatPosting>();
        foreach (var entry in entries.Where(e => profile.Case(e.TaxCase) is not { RateRule: TaxRateRule.Destination }))
        {
            var key = (entry.TaxCase, entry.Percent);
            var self = profile.Case(entry.TaxCase)?.SelfAssessed == true && entry.Direction == TaxDirection.Input;
            if (entry.Direction == TaxDirection.Output || self)
            {
                Add(output, key, string.Empty, VatFieldContent.BaseAndTax, entry, entry.Net, self ? entry.SelfAssessedTax : entry.Tax);
            }

            if (entry.Direction == TaxDirection.Input && !noInputTax)
            {
                Add(input, key, self ? "-input" : string.Empty, self ? VatFieldContent.Tax : VatFieldContent.BaseAndTax, entry, self ? 0m : entry.Net, self ? entry.SelfAssessedTax : entry.Tax);
            }
        }

        var form = new VatReturnForm
        {
            Groups =
            [
                new VatFormGroup("output", "tax.form.Group.Output", VatFieldSide.Output, Ordered(output)),
                new VatFormGroup("input", "tax.form.Group.Input", VatFieldSide.Input, Ordered(input)),
            ],
        };
        return Result(form, postings, []);

        void Add(Dictionary<(string Case, decimal Percent), VatFormField> side, (string Case, decimal Percent) key, string suffix, VatFieldContent content, VatEntry entry, decimal net, decimal tax)
        {
            if (!side.TryGetValue(key, out var field))
            {
                var name = key.Case + "-" + key.Percent.ToString("0.##", CultureInfo.InvariantCulture) + suffix;
                side[key] = field = new VatFormField(name, null, profile.CaseNameKey(key.Case), content) { Percent = key.Percent == 0m ? null : key.Percent };
            }

            if (net != 0m || tax != 0m)
            {
                postings.Add(new VatPosting(entry, field.Key, net, tax));
            }
        }

        List<VatFormField> Ordered(Dictionary<(string Case, decimal Percent), VatFormField> side) =>
            [.. side.OrderBy(f => profile.Case(f.Key.Case)?.Sort ?? int.MaxValue).ThenBy(f => f.Key.Case, StringComparer.Ordinal).ThenByDescending(f => f.Key.Percent).Select(f => f.Value)];
    }

    /// <summary>
    /// The entry of a cash discount: it lowers net and tax of its case and rate (section 17 UStG). At a self-assessed case the part has no tax, there the tax the company owes itself
    /// falls by the rate on the net part.
    /// </summary>
    /// <param name="part">The part of the discount, positive when it was taken, negative when it is taken back.</param>
    /// <param name="taxCase">Its case; null for one the profile does not know.</param>
    public static (decimal Net, decimal Tax, decimal SelfAssessedTax) Discount(TaxPart part, TaxCase? taxCase)
    {
        ArgumentNullException.ThrowIfNull(part);
        return (-part.Net, -part.Tax, taxCase?.SelfAssessed == true ? -TaxMath.Tax(part.Net, part.Percent) : 0m);
    }

    /// <summary>What stands in <paramref name="now"/> and not in <paramref name="before"/>, per field: base and tax each as now less before. Only fields that differ.</summary>
    public static IReadOnlyList<VatFigure> Difference(IEnumerable<VatFigure> before, IEnumerable<VatFigure> now)
    {
        var old = before.ToDictionary(f => f.Field, StringComparer.Ordinal);
        var current = now.ToDictionary(f => f.Field, StringComparer.Ordinal);
        return
        [
            .. current.Keys.Union(old.Keys, StringComparer.Ordinal)
                .Select(key => (Key: key, Old: old.GetValueOrDefault(key), New: current.GetValueOrDefault(key)))
                .Select(f => new VatFigure(f.Key, (f.New?.Documents ?? 0) - (f.Old?.Documents ?? 0), (f.New?.Base ?? 0m) - (f.Old?.Base ?? 0m), (f.New?.Tax ?? 0m) - (f.Old?.Tax ?? 0m)))
                .Where(f => f.Base != 0m || f.Tax != 0m),
        ];
    }

    /// <summary>What an entry adds to which field; null when it belongs into the return and has no place.</summary>
    private static List<VatPosting>? Post(VatEntry entry, TaxCase? taxCase, HashSet<string> fields, bool noInputTax)
    {
        if (taxCase is null)
        {
            return null;
        }

        if (taxCase.Reporting.Count == 0)
        {
            // on purpose in no field: the small business, the one-stop shop (a return of its own), a purchase without input tax
            return [];
        }

        if (entry is { Net: 0m, Tax: 0m, SelfAssessedTax: 0m })
        {
            return [];
        }

        if (taxCase.ReportFields(entry.Percent) is not { } rule)
        {
            return null;
        }

        var owed = taxCase.Direction == TaxDirection.Output ? entry.Tax : entry.SelfAssessedTax;
        var taken = taxCase.Direction == TaxDirection.Output || noInputTax ? 0m : taxCase.SelfAssessed ? entry.SelfAssessedTax : entry.Tax;
        if (taxCase.SelfAssessed && rule.InputTaxField is null && (rule.BaseField ?? rule.TaxField) is not null)
        {
            // the company reports what it owes itself and takes nothing off: its own choice for the case, and no reason to lose what it owes
            taken = 0m;
        }

        if ((owed != 0m && rule.TaxField is null && rule.BaseField is null) || (taken != 0m && rule.InputTaxField is null))
        {
            return null;
        }

        List<VatPosting> posted = [];
        Add(rule.BaseField, entry.Net, rule.TaxField is null ? owed : 0m);
        Add(rule.TaxField, 0m, owed);
        Add(rule.InputTaxField, 0m, taken);
        return posted.All(p => fields.Contains(p.Field)) ? posted : null;

        void Add(string? field, decimal net, decimal tax)
        {
            if (field is not null && (net != 0m || tax != 0m))
            {
                posted.Add(new VatPosting(entry, field, net, tax));
            }
        }
    }

    private static VatReturnResult Result(VatReturnForm form, List<VatPosting> postings, List<VatEntry> unassigned)
    {
        var byField = postings.ToLookup(p => p.Field, StringComparer.Ordinal);
        var figures = form.Fields
            .Select(f => new VatFigure(f.Key, byField[f.Key].Select(p => p.Entry.DocumentId).Distinct().Count(), byField[f.Key].Sum(p => p.Base), byField[f.Key].Sum(p => p.Tax)))
            .ToList();
        var tax = figures.ToDictionary(f => f.Field, f => f.Tax, StringComparer.Ordinal);
        return new VatReturnResult
        {
            Form = form,
            Figures = figures,
            Postings = postings,
            Unassigned = unassigned,
            OutputTax = Sum(VatFieldSide.Output),
            InputTax = Sum(VatFieldSide.Input),
        };

        decimal Sum(VatFieldSide side) => form.Groups.Where(g => g.Side == side).SelectMany(g => g.Fields).Sum(f => tax[f.Key]);
    }
}
