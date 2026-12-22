using MatBiz.Contracts.Todos;

namespace MatBiz.Contracts.Home;

/// <summary>The period of "Heute" (K-18): the figures of the tiles are for the week, month, quarter or year that holds today.</summary>
public enum HomePeriod
{
    /// <summary>Monday to Sunday.</summary>
    Week = 0,

    /// <summary>The calendar month (the default).</summary>
    Month = 1,

    /// <summary>The calendar quarter.</summary>
    Quarter = 2,

    /// <summary>The calendar year.</summary>
    Year = 3,
}

/// <summary>The names of <see cref="HomePeriod"/> in an address (<c>?period=week|month|quarter|year</c>) and the one rule to read them.</summary>
public static class HomePeriods
{
    /// <summary>The period when nobody says otherwise.</summary>
    public const HomePeriod Default = HomePeriod.Month;

    /// <summary>Every period in the order of the switch.</summary>
    public static IReadOnlyList<HomePeriod> All { get; } = [HomePeriod.Week, HomePeriod.Month, HomePeriod.Quarter, HomePeriod.Year];

    /// <summary>The name of <paramref name="period"/> in an address (<c>month</c>).</summary>
    public static string NameOf(HomePeriod period) => period switch
    {
        HomePeriod.Week => "week",
        HomePeriod.Quarter => "quarter",
        HomePeriod.Year => "year",
        _ => "month",
    };

    /// <summary>The period of a name (case ignored); null for an empty or unknown one.</summary>
    public static HomePeriod? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "week" => HomePeriod.Week,
        "month" => HomePeriod.Month,
        "quarter" => HomePeriod.Quarter,
        "year" => HomePeriod.Year,
        _ => null,
    };
}

/// <summary>How many columns of the grid of four a tile takes (on a phone every tile takes the whole width).</summary>
public enum TileSize
{
    /// <summary>One column: a key figure.</summary>
    Small = 0,

    /// <summary>Two columns: a chart, a list, a card with rows.</summary>
    Wide = 1,
}

/// <summary>What a tile shows; each kind has its part of <see cref="TileDto"/>.</summary>
public enum TileKind
{
    /// <summary>A key figure (<see cref="TileDto.Kpi"/>).</summary>
    Kpi = 0,

    /// <summary>A chart (<see cref="TileDto.Chart"/>).</summary>
    Chart = 1,

    /// <summary>A short list (<see cref="TileDto.List"/>).</summary>
    List = 2,

    /// <summary>Rows with a meter (<see cref="TileDto.Meter"/>).</summary>
    Meter = 3,

    /// <summary>The card "Zu erledigen" of the kernel (<see cref="TileDto.Todos"/>; its points are <see cref="HomeDto.Todos"/>).</summary>
    Todos = 4,
}

/// <summary>The tone of a change, a pill or a meter: what the colour means; never the only carrier of the meaning.</summary>
public enum TileTone
{
    /// <summary>No tone.</summary>
    None = 0,

    /// <summary>Good (paid, rising revenue).</summary>
    Ok = 1,

    /// <summary>Needs a look (below the reorder level).</summary>
    Warn = 2,

    /// <summary>Bad (overdue, falling revenue).</summary>
    Error = 3,

    /// <summary>A neutral state (sent).</summary>
    Info = 4,

    /// <summary>The colour of the app (confirmed).</summary>
    Accent = 5,
}

/// <summary>The kind of a chart (MatUi <c>mat-chart</c>: <c>data-chart="bar|line|ring"</c>).</summary>
public enum ChartType
{
    /// <summary>Bars, grouped per category.</summary>
    Bar = 0,

    /// <summary>Lines.</summary>
    Line = 1,

    /// <summary>A ring of one series.</summary>
    Ring = 2,
}

/// <summary>
/// One tile of "Heute" as a module made it (<c>ITile.LoadAsync</c>): a title and, by its <see cref="Kind"/>, one of the parts. Texts are
/// translated already (the language of the person), values come formatted (language and currency of the company) and raw, so a client can
/// draw them itself.
/// </summary>
/// <param name="Id">The id of the tile (<c>&lt;module&gt;.&lt;name&gt;</c>); the kernel sets it from the tile.</param>
/// <param name="Kind">What it shows.</param>
/// <param name="Title">Its title, in sentence case (<c>Offene Forderungen</c>).</param>
public sealed record TileDto(string Id, TileKind Kind, string Title)
{
    /// <summary>An icon of the MatUi sprite; null for none.</summary>
    public string? Icon { get; init; }

    /// <summary>Where the title and the link "more" lead (a local path); null for nowhere.</summary>
    public string? Href { get; init; }

    /// <summary>The text of the link to <see cref="Href"/> (<c>Alle Belege</c>); null: the title is the link.</summary>
    public string? MoreText { get; init; }

    /// <summary>One or two columns; the kernel sets it from the tile.</summary>
    public TileSize Size { get; init; }

    /// <summary>The key figure of <see cref="TileKind.Kpi"/>.</summary>
    public KpiTile? Kpi { get; init; }

    /// <summary>The chart of <see cref="TileKind.Chart"/>.</summary>
    public ChartTile? Chart { get; init; }

    /// <summary>The list of <see cref="TileKind.List"/>.</summary>
    public ListTile? List { get; init; }

    /// <summary>The rows of <see cref="TileKind.Meter"/>.</summary>
    public MeterTile? Meter { get; init; }

    /// <summary>The count of the card "Zu erledigen" (<see cref="TileKind.Todos"/>).</summary>
    public TodoTile? Todos { get; init; }

    /// <summary>The tile could not be loaded (an error, or longer than two seconds): its title is the module's name, its figure a dash.</summary>
    public bool Failed { get; init; }
}

/// <summary>A key figure: the value, a change, a line below it and an optional pill.</summary>
/// <param name="Value">The value, formatted (<c>48.920,00 €</c>).</param>
/// <param name="Delta">The change, formatted (<c>+12,4 %</c>); null for none.</param>
/// <param name="DeltaTone">The tone of the change (<see cref="TileTone.Ok"/> up, <see cref="TileTone.Error"/> down).</param>
/// <param name="Note">The line below (<c>zum Vormonat</c>); null for none.</param>
/// <param name="Pill">A pill in the line below (<c>3 überfällig</c>); null for none.</param>
/// <param name="PillTone">The tone of the pill.</param>
public sealed record KpiTile(string Value, string? Delta = null, TileTone DeltaTone = TileTone.None, string? Note = null, string? Pill = null, TileTone PillTone = TileTone.None)
{
    /// <summary>The value as a number; null when it is no number.</summary>
    public decimal? RawValue { get; init; }

    /// <summary>The change as a number (a share: 0.124 for 12.4 %); null for none.</summary>
    public decimal? RawDelta { get; init; }
}

/// <summary>A chart: the categories and up to four series (MatUi <c>mat-chart</c>, without it a table).</summary>
/// <param name="Type">Bars, lines or a ring.</param>
/// <param name="Labels">The categories (<c>Jan</c> … <c>Dez</c>).</param>
/// <param name="Series">The series, the main one first; a comparison (the year before) has <see cref="ChartSeries.IsComparison"/>.</param>
public sealed record ChartTile(ChartType Type, IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series)
{
    /// <summary>The category of the running period (drawn lighter: the month is not over); null for none.</summary>
    public int? Partial { get; init; }
}

/// <summary>A series of a chart: one value per category, raw and formatted.</summary>
/// <param name="Name">Its name (<c>2026</c>).</param>
/// <param name="Values">The values as numbers, one per label.</param>
/// <param name="Texts">The values formatted, one per label.</param>
/// <param name="IsComparison">A series to compare with (the year before): drawn in grey.</param>
public sealed record ChartSeries(string Name, IReadOnlyList<decimal> Values, IReadOnlyList<string> Texts, bool IsComparison = false);

/// <summary>A short list: at most five rows are shown, the link "more" leads to all.</summary>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The rows.</param>
public sealed record ListTile(IReadOnlyList<ListColumn> Columns, IReadOnlyList<ListRow> Rows);

/// <summary>A column of a <see cref="ListTile"/>.</summary>
/// <param name="Title">Its heading (also the label of a cell on a phone).</param>
/// <param name="IsNumber">A column of amounts: aligned right.</param>
public sealed record ListColumn(string Title, bool IsNumber = false);

/// <summary>A row of a <see cref="ListTile"/>: one text per column, an optional link and pill (shown as a last column).</summary>
/// <param name="Cells">The texts, one per column.</param>
/// <param name="Href">Where the first cell leads (a local path); null for nowhere.</param>
/// <param name="Pill">A state as a pill (<c>Bezahlt</c>); null for none.</param>
/// <param name="PillTone">The tone of the pill.</param>
public sealed record ListRow(IReadOnlyList<string> Cells, string? Href = null, string? Pill = null, TileTone PillTone = TileTone.None)
{
    /// <summary>The cells as numbers where they are numbers (else null), one per column; null for none.</summary>
    public IReadOnlyList<decimal?>? Raw { get; init; }
}

/// <summary>Rows with a meter each (<c>Unter Meldebestand</c>).</summary>
/// <param name="Rows">The rows.</param>
public sealed record MeterTile(IReadOnlyList<MeterRow> Rows);

/// <summary>A row of a <see cref="MeterTile"/>: a title, a second line, how full and a text (<c>2 / 10</c>).</summary>
/// <param name="Title">The title.</param>
/// <param name="Sub">The second line; null for none.</param>
/// <param name="Value">How full.</param>
/// <param name="Max">Full (greater than zero).</param>
/// <param name="Tone">The tone of the meter.</param>
/// <param name="Text">The value as text (<c>2 / 10</c>).</param>
public sealed record MeterRow(string Title, string? Sub, decimal Value, decimal Max, TileTone Tone, string Text);

/// <summary>The card "Zu erledigen": how many visible points are open.</summary>
/// <param name="Open">The open points.</param>
public sealed record TodoTile(int Open);

/// <summary>
/// "Heute" for the one who acts (K-18): the greeting and the date, how many points are due, the period with its days, the tiles in their
/// order and the first five open points of "Zu erledigen". Without a tile of a module and without a point <see cref="Tiles"/> is empty.
/// </summary>
/// <param name="Greeting">The greeting after the time of day (<c>Guten Morgen, Anna</c>).</param>
/// <param name="Date">Today, written out (<c>Dienstag, 22. Dezember 2026</c>).</param>
/// <param name="DueCount">The open points that are due today or earlier.</param>
/// <param name="Period">The period of the figures.</param>
/// <param name="From">The first day of the period (in the time zone of the company).</param>
/// <param name="To">The last day of the period.</param>
/// <param name="Tiles">The tiles in their order (the card "Zu erledigen" is one of them).</param>
/// <param name="Todos">The first five open points.</param>
public sealed record HomeDto(
    string Greeting,
    string Date,
    int DueCount,
    HomePeriod Period,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<TileDto> Tiles,
    IReadOnlyList<TodoDto> Todos)
{
    /// <summary>Today in the time zone of the company.</summary>
    public DateOnly Today { get; init; }
}

/// <summary>A line of the layout of "Heute" of a company (K-18): where a tile stands and whether it is hidden.</summary>
/// <param name="TileId">The id of the tile (<c>invoicing.receivables</c>, at most 100 characters).</param>
/// <param name="SortOrder">Its place: smaller first.</param>
/// <param name="Hidden">Not shown in this company.</param>
public sealed record HomeTileSetting(string TileId, int SortOrder, bool Hidden = false);
