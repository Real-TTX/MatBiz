using System.Text.Json.Serialization;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>Which sum of the return the tax of a field belongs to. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VatFieldSide>))]
public enum VatFieldSide
{
    /// <summary>The tax the company owes.</summary>
    Output,

    /// <summary>The tax it takes off.</summary>
    Input,
}

/// <summary>What a field of the return shows. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VatFieldContent>))]
public enum VatFieldContent
{
    /// <summary>Only the base.</summary>
    Base,

    /// <summary>The base and the tax on it.</summary>
    BaseAndTax,

    /// <summary>Only tax.</summary>
    Tax,
}

/// <summary>A field of the return.</summary>
/// <param name="Key">What tells it from every other one: its number (<c>81</c>), or case and rate in a list without a form.</param>
/// <param name="Number">The number on the form (Kennzahl); null in a list without a form.</param>
/// <param name="LabelKey">Its name in <see cref="TaxTexts"/>.</param>
/// <param name="Content">What it shows.</param>
public sealed record VatFormField(string Key, string? Number, string LabelKey, VatFieldContent Content)
{
    /// <summary>The rate, where the name says none (a list without a form); null else.</summary>
    public decimal? Percent { get; init; }
}

/// <summary>A group of fields with its heading.</summary>
/// <param name="Key">Its key (<c>taxable</c>).</param>
/// <param name="LabelKey">Its heading in <see cref="TaxTexts"/>.</param>
/// <param name="Side">The sum its tax belongs to.</param>
/// <param name="Fields">Its fields in the order of the form.</param>
public sealed record VatFormGroup(string Key, string LabelKey, VatFieldSide Side, IReadOnlyList<VatFormField> Fields);

/// <summary>
/// The form of the VAT return of a country as data: year, groups, fields, names and order. The version for Germany names exactly the fields the tax cases of V-03 report
/// and the one of the amount to pay; numbers, names, groups and the rule that amounts keep their cents are assumptions of the plan to be checked against the official form by a tax
/// adviser (<see cref="ToCheck"/>, S-04).
/// </summary>
public sealed record VatReturnForm
{
    /// <summary>The country; null for a list by tax case without a form.</summary>
    public string? Country { get; init; }

    /// <summary>The year the form is made for; null without a form. A later year takes the newest form there is.</summary>
    public int? Year { get; init; }

    /// <summary>The groups in the order of the form.</summary>
    public IReadOnlyList<VatFormGroup> Groups { get; init; } = [];

    /// <summary>The number of the amount to pay (<c>83</c>); null without a form.</summary>
    public string? PayableNumber { get; init; }

    /// <summary>The day from which every invoice to a business has to be an e-invoice; null where the country has none.</summary>
    public DateOnly? EInvoiceDuty { get; init; }

    /// <summary>What a tax adviser still has to confirm (S-04).</summary>
    public IReadOnlyList<string> ToCheck { get; init; } = [];

    /// <summary>Whether it is a form of a tax office: only then is there a return to finalize.</summary>
    public bool IsOfficial => Country is not null;

    /// <summary>Every field in the order of the form.</summary>
    public IEnumerable<VatFormField> Fields => Groups.SelectMany(g => g.Fields);

    /// <summary>The field <paramref name="key"/>; null when the form has none.</summary>
    public VatFormField? Field(string? key) => Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));

    /// <summary>The form of Germany.</summary>
    public static VatReturnForm Germany2026 { get; } = new()
    {
        Country = "DE",
        Year = 2026,
        PayableNumber = "83",
        EInvoiceDuty = new DateOnly(2028, 1, 1),
        ToCheck = [nameof(Groups), nameof(PayableNumber), nameof(EInvoiceDuty), nameof(VatFormField.Number), nameof(VatFormField.LabelKey), nameof(VatFormField.Content)],
        Groups =
        [
            new("taxable", "tax.form.Group.Taxable", VatFieldSide.Output,
            [
                Of("81", VatFieldContent.BaseAndTax), Of("86", VatFieldContent.BaseAndTax), Of("87", VatFieldContent.Base), Of("35", VatFieldContent.Base), Of("36", VatFieldContent.Tax),
            ]),
            new("exempt", "tax.form.Group.Exempt", VatFieldSide.Output,
            [
                Of("41", VatFieldContent.Base), Of("43", VatFieldContent.Base), Of("48", VatFieldContent.Base), Of("60", VatFieldContent.Base), Of("21", VatFieldContent.Base), Of("45", VatFieldContent.Base),
            ]),
            new("acquisition", "tax.form.Group.Acquisition", VatFieldSide.Output, [Of("89", VatFieldContent.BaseAndTax), Of("93", VatFieldContent.BaseAndTax)]),
            new("recipient", "tax.form.Group.Recipient", VatFieldSide.Output, [Of("84", VatFieldContent.Base), Of("85", VatFieldContent.Tax)]),
            new("input", "tax.form.Group.Input", VatFieldSide.Input, [Of("66", VatFieldContent.Tax), Of("61", VatFieldContent.Tax), Of("67", VatFieldContent.Tax)]),
        ],
    };

    /// <summary>The form of <paramref name="country"/> for <paramref name="year"/>: the newest one that is not later, else the oldest; null for a country MatBiz has no form of.</summary>
    public static VatReturnForm? Find(string? country, int year)
    {
        var forms = new[] { Germany2026 }.Where(f => string.Equals(f.Country, country?.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Year).ToList();
        return forms.LastOrDefault(f => f.Year <= year) ?? forms.FirstOrDefault();
    }

    private static VatFormField Of(string number, VatFieldContent content) => new(number, number, "tax.form.Field." + number, content);
}
