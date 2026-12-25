using MatBiz.Domain.Datev;
using MatBiz.Kernel.Data;

namespace MatBiz.Tax.Models;

/// <summary>What the export for DATEV needs to know of the tax adviser (table <c>tax.DatevSetting</c>): one row per company; without one the defaults hold.</summary>
internal sealed class DatevSetting : CompanyEntity
{
    /// <summary>The number of the tax adviser; null while nobody entered it.</summary>
    public int? Consultant { get; set; }

    /// <summary>The number of the client; null while nobody entered it.</summary>
    public int? Client { get; set; }

    public int FiscalYearStartMonth { get; set; } = 1;

    public int AccountLength { get; set; } = 4;

    /// <summary>The chart whose template the accounts were taken from; only taking one over changes it, so the file never names another chart than its accounts.</summary>
    public DatevChart Chart { get; set; }

    public DatevPartyMode PartyMode { get; set; } = DatevPartyMode.Collective;

    public int DebtorFrom { get; set; } = DatevCharts.FirstDebtor;

    public int CreditorFrom { get; set; } = DatevCharts.FirstCreditor;

    /// <summary>Whether a booking names the day its tax counts when that is another one than the date of the document.</summary>
    public bool TaxDayColumns { get; set; }
}

/// <summary>
/// An account of the assignment (table <c>tax.DatevAccount</c>), once per place. The row of a place stays when its account is taken away: its revision only ever rises, so an old form never fits by
/// chance.
/// </summary>
internal sealed class DatevAccount : CompanyEntity
{
    public const int SlotLength = 160;

    public const int AccountLength = 9;

    /// <summary>The place: purpose, tax case, rate, cost category and method of payment (<see cref="DatevSlot.Key"/>).</summary>
    public string Slot { get; set; } = string.Empty;

    /// <summary>Digits only, as long as the accounts of the company; empty when it was taken away.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>DATEV works the tax out from the account itself.</summary>
    public bool Automatic { get; set; }

    /// <summary>The tax key instead of the one of the tax case; null for that one.</summary>
    public string? TaxKey { get; set; }

    /// <summary>Whether a person saved it; false for one of a template.</summary>
    public bool Confirmed { get; set; }

    public void Clear() => (Account, Automatic, TaxKey, Confirmed) = (string.Empty, false, null, false);
}

/// <summary>The account of a customer or supplier (table <c>tax.DatevParty</c>): given with its first export, never changed or taken away, for the tax adviser has it.</summary>
internal sealed class DatevParty : CompanyEntity, INotInChangeLog
{
    public Guid ContactAppId { get; set; }

    public DatevRole Role { get; set; }

    public int Account { get; set; }
}

/// <summary>An export that was made (table <c>tax.DatevExport</c>). Never changed, never deleted.</summary>
internal sealed class DatevExport : CompanyEntity, INotInChangeLog
{
    public const int SourcesLength = 200;

    public const int FileNameLength = 100;

    public const int NameLength = 200;

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    /// <summary>The sources (<see cref="DatevSource"/>), parted by commas.</summary>
    public string Sources { get; set; } = string.Empty;

    public int Bookings { get; set; }

    /// <summary>How many records gave them.</summary>
    public int Records { get; set; }

    /// <summary>The file (K-15).</summary>
    public Guid FileId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    /// <summary>When it was made (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The name of the one who made it, as it was then; null for the system.</summary>
    public string? CreatedByName { get; set; }

    public List<DatevExportItem> Items { get; set; } = [];
}

/// <summary>A record an export took (table <c>tax.DatevExportItem</c>). The index lets it be taken once; what somebody asked for again is marked as a repeat.</summary>
internal sealed class DatevExportItem : CompanyEntity, INotAudited, INotInChangeLog
{
    public long ExportId { get; set; }

    public DatevExport? Export { get; set; }

    public DatevRecordKind Kind { get; set; }

    public Guid RecordAppId { get; set; }

    /// <summary>The personal account it was booked on; null for a payment that stands on those of its documents. What belongs to the record later goes to the same one.</summary>
    public string? Account { get; set; }

    /// <summary>Of a document: the day of the paper whose address of the contact it has (<see cref="DatevDocument.PartyDay"/>).</summary>
    public DateOnly? PartyDay { get; set; }

    /// <summary>Whether an earlier export has it already and somebody asked for it once more.</summary>
    public bool Repeat { get; set; }
}
