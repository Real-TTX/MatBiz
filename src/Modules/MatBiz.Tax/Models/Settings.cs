using MatBiz.Kernel.Data;

namespace MatBiz.Tax.Models;

/// <summary>A tax rate of the company (table <c>tax.Rate</c>): it wins over the rate of the country's profile in its period. Two of the same country and class never overlap.</summary>
internal sealed class Rate : CompanyEntity
{
    public const int CountryLength = 2;

    public const int ClassLength = 40;

    /// <summary>The country as ISO code: its own, or one the goods of a distance sale go to.</summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>The key of the class (<c>standard</c>).</summary>
    public string RateClass { get; set; } = string.Empty;

    public decimal Percent { get; set; }

    public DateOnly ValidFrom { get; set; }

    /// <summary>The last day of supply; null until further notice.</summary>
    public DateOnly? ValidTo { get; set; }
}

/// <summary>What the company changed at a tax case (table <c>tax.CaseSetting</c>): a row per case; without one the profile of the country holds.</summary>
internal sealed class CaseSetting : CompanyEntity
{
    public const int KeyLength = 40;

    /// <summary>The key of the case (<c>taxable</c>).</summary>
    public string CaseKey { get; set; } = string.Empty;

    /// <summary>Whether it is offered for new documents.</summary>
    public bool Active { get; set; } = true;

    /// <summary>The note on German documents now; null for the standard one.</summary>
    public string? NoteDe { get; set; }

    /// <summary>The note on English documents now; null for the standard one.</summary>
    public string? NoteEn { get; set; }

    /// <summary>The key of the wording (<see cref="CaseNote.NoteKey"/>) new documents get; null for the standard one.</summary>
    public string? NoteKey { get; set; }

    /// <summary>The company's own fields of the VAT return as JSON (a list of <c>TaxReportRule</c>), <c>jsonb</c>; null for those of the profile.</summary>
    public string? Reporting { get; set; }
}

/// <summary>
/// A wording a company gave a note (table <c>tax.CaseNote</c>). It is never changed or deleted: an issued document names it by its key and so keeps its text, whatever the company
/// writes later.
/// </summary>
internal sealed class CaseNote : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int KeyLength = 100;

    public const int TextLength = 500;

    /// <summary>The key (<c>tax.note.export.own.2</c>, <c>TaxProfile.OwnNoteKey</c>).</summary>
    public string NoteKey { get; set; } = string.Empty;

    public string? De { get; set; }

    public string? En { get; set; }
}
