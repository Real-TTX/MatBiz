using MatBiz.Contracts.Home;

namespace MatBiz.Contracts.Reports;

/// <summary>
/// What a view shows (W-05): a figure, its rows, the period, a comparison, filters and how it is drawn. Stored as it is; the names are checked when it is
/// saved and again when it is run, because a figure can be gone since.
/// </summary>
public sealed record ViewDefinition
{
    /// <summary>The figure (<see cref="ReportMeasures"/>).</summary>
    public string Measure { get; init; } = ReportMeasures.Revenue;

    /// <summary>The rows (<see cref="ReportGroups"/>).</summary>
    public string GroupBy { get; init; } = ReportGroups.Month;

    /// <summary>The period (<see cref="ReportPeriods"/>).</summary>
    public string Period { get; init; } = "last12Months";

    /// <summary>The first day of the period <see cref="ReportPeriods.Fixed"/>.</summary>
    public DateOnly? From { get; init; }

    /// <summary>The last day of the period <see cref="ReportPeriods.Fixed"/>.</summary>
    public DateOnly? To { get; init; }

    /// <summary>The comparison (<see cref="ReportCompares"/>).</summary>
    public string Compare { get; init; } = ReportCompares.LastYear;

    /// <summary>How it is drawn (<see cref="ReportDisplays"/>).</summary>
    public string Display { get; init; } = ReportDisplays.Bar;

    /// <summary>Only this customer; null for all.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>Only this item; null for all.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>Only this tax case; null for all.</summary>
    public string? TaxCase { get; init; }
}

/// <summary>A stored view: of one person, or shared with the company.</summary>
/// <param name="Id">The view.</param>
/// <param name="Name">Its name.</param>
/// <param name="Shared">Everyone with the right to its figure sees it.</param>
/// <param name="Mine">The one who asks made it.</param>
/// <param name="MayEdit">The one who asks may change and delete it.</param>
/// <param name="Position">Its place in the list.</param>
/// <param name="Definition">What it shows.</param>
/// <param name="Revision">Its revision, to send along when it is saved.</param>
public sealed record ViewDto(Guid Id, string Name, bool Shared, bool Mine, bool MayEdit, int Position, ViewDefinition Definition, long Revision)
{
    /// <summary>What it shows in words (<c>Umsatz nach Kunde · Letzte 12 Monate</c>).</summary>
    public string Summary { get; init; } = string.Empty;
}

/// <summary>A view to store.</summary>
public sealed record ViewInput
{
    /// <summary>The name, at most 100 characters; the views one keeps for oneself have different names, and so have the shared ones.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Share it with the company; needs <c>reports.manage</c>.</summary>
    public bool Shared { get; init; }

    /// <summary>Its place in the list; null keeps it, or puts a new one last.</summary>
    public int? Position { get; init; }

    public ViewDefinition Definition { get; init; } = new();

    /// <summary>The revision the change is based on; null for a new view.</summary>
    public long? Revision { get; init; }
}

/// <summary>What a view shows now (<c>GET /api/apps/v1/reports/views/{id}/result</c>): a table, its totals and the chart of it.</summary>
public sealed record ReportResultDto
{
    public required ReportPeriodDto Period { get; init; }

    /// <summary>The days it is compared with, up to the same day while the period runs; null without a comparison.</summary>
    public ReportPeriodDto? Compared { get; init; }

    public required string Currency { get; init; }

    /// <summary>The values are numbers of documents, no amounts.</summary>
    public bool IsCount { get; init; }

    /// <summary>The columns, in the order of the cells: name, value, and the comparison with its change, or the share.</summary>
    public required IReadOnlyList<ReportColumnDto> Columns { get; init; }

    public required IReadOnlyList<ReportRowDto> Rows { get; init; }

    /// <summary>The sums of the rows; null when there is no row.</summary>
    public ReportRowDto? Total { get; init; }

    /// <summary>The chart; null for a view that is only a table, without a row, and for a ring with a value below zero.</summary>
    public ChartTile? Chart { get; init; }

    /// <summary>The documents of the period in another currency: they are in no row.</summary>
    public int LeftOut { get; init; }

    /// <summary>Older documents are still being read (right after the module was switched on): the values are not complete yet.</summary>
    public bool Reading { get; init; }
}

/// <summary>A column of a <see cref="ReportResultDto"/>.</summary>
/// <param name="Key"><c>name</c>, <c>value</c>, <c>compared</c>, <c>change</c> or <c>share</c>.</param>
/// <param name="Title">Its heading.</param>
/// <param name="Numeric">A number.</param>
public sealed record ReportColumnDto(string Key, string Title, bool Numeric);

/// <summary>A row of a <see cref="ReportResultDto"/>.</summary>
/// <param name="Name">The month, the customer, the item, the tax case.</param>
/// <param name="Value">The value; null for a month that lies ahead.</param>
/// <param name="Compared">The value it is compared with; null without a comparison.</param>
/// <param name="Change">The change as a share, while the period runs without what is dated ahead of today; null without a basis above zero.</param>
/// <param name="Share">The share of the total; null when that is not above zero.</param>
public sealed record ReportRowDto(string Name, decimal? Value, decimal? Compared = null, decimal? Change = null, decimal? Share = null)
{
    /// <summary>The filters of the list of single values that lead to the value (<c>contact=…</c>), without the period; null when there are none to show.</summary>
    public IReadOnlyDictionary<string, string>? Facts { get; init; }

    /// <summary>The month or quarter is not over yet.</summary>
    public bool Runs { get; init; }
}
