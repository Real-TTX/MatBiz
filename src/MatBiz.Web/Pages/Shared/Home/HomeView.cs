using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Todos;

namespace MatBiz.Web.Pages.Shared.Home;

/// <summary>
/// How "Heute" draws its charts (K-18). <see cref="MatChart"/>: with MatUi's <c>mat-chart</c> (U-01); without it the series are a table with a
/// <c>mat-meter</c> per value. MatUi 0.18.1 has no <c>mat-chart</c> yet: the package that raises <c>MatUiVersion</c> to the version with it sets
/// the default to true (configuration <c>Home:MatChart</c> switches it before that, the tests switch both ways).
/// </summary>
public sealed class HomeViewOptions
{
    /// <summary>Draw charts with <c>mat-chart</c>.</summary>
    public bool MatChart { get; set; }
}

/// <summary>The card "Zu erledigen" of "Heute": its tile (title, count, link) and the first open points.</summary>
/// <param name="Tile">The tile <c>kernel.todos</c>.</param>
/// <param name="Todos">The first open points.</param>
public sealed record HomeTodoCard(TileDto Tile, IReadOnlyList<TodoDto> Todos);

/// <summary>What the partials of "Heute" (<c>Pages/Shared/Home</c>) share: classes from tones and sizes, numbers for attributes.</summary>
public static class HomeView
{
    /// <summary>The partial that draws <paramref name="tile"/>.</summary>
    public static string PartialOf(TileDto tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return tile.Kind switch
        {
            TileKind.Chart when tile.Chart is not null => "~/Pages/Shared/Home/_TileChart.cshtml",
            TileKind.List when tile.List is not null => "~/Pages/Shared/Home/_TileList.cshtml",
            TileKind.Meter when tile.Meter is not null => "~/Pages/Shared/Home/_TileMeter.cshtml",
            TileKind.Todos => "~/Pages/Shared/Home/_TileTodos.cshtml",
            _ => "~/Pages/Shared/Home/_TileKpi.cshtml",
        };
    }

    /// <summary>The classes of the card of <paramref name="tile"/>: a wide one takes two columns from 600 px on (below, every tile takes the whole width).</summary>
    public static string CardClass(TileDto tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return tile.Size == TileSize.Wide ? "mat-card mat-col-sm-2" : "mat-card";
    }

    /// <summary>The MatUi tone of <paramref name="tone"/> (<c>mat-pill--warn</c>, <c>data-tone="warn"</c>); null for none.</summary>
    public static string? Tone(TileTone tone) => tone switch
    {
        TileTone.Ok => "ok",
        TileTone.Warn => "warn",
        TileTone.Error => "error",
        TileTone.Info => "info",
        TileTone.Accent => "accent",
        _ => null,
    };

    /// <summary>The class of a pill in <paramref name="tone"/>.</summary>
    public static string PillClass(TileTone tone) => Tone(tone) is { } t ? "mat-pill mat-pill--" + t : "mat-pill mat-pill--plain";

    /// <summary>The class of the change of a key figure: up in green, down in red, else plain.</summary>
    public static string DeltaClass(TileTone tone) => tone switch
    {
        TileTone.Ok => "mat-stat__delta mat-stat__delta--up",
        TileTone.Error => "mat-stat__delta mat-stat__delta--down",
        _ => "mat-stat__delta",
    };

    /// <summary>How full <paramref name="value"/> of <paramref name="max"/> is, in per cent from 0 to 100 (<c>data-value</c> of <c>mat-meter__fill</c>).</summary>
    public static string Percent(decimal value, decimal max)
    {
        var share = max <= 0 ? 0 : Math.Clamp(value / max * 100, 0, 100);
        return Math.Round(share, 1).ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>A number for an attribute (<c>data-value</c>): invariant, a point as the decimal sign.</summary>
    public static string Invariant(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    /// <summary>The largest value of every series of <paramref name="chart"/> that is not below zero (the full meter of the table).</summary>
    public static decimal MaxOf(ChartTile chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.Series.SelectMany(s => s.Values).Select(Math.Abs).DefaultIfEmpty(0).Max();
    }

    /// <summary>The value of <paramref name="chart"/> as <c>data-chart</c>.</summary>
    public static string ChartType(ChartTile chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.Type switch
        {
            Contracts.Home.ChartType.Line => "line",
            Contracts.Home.ChartType.Ring => "ring",
            _ => "bar",
        };
    }

    /// <summary>The text of a cell of a series; empty when the series is shorter than the labels.</summary>
    public static string TextAt(ChartSeries series, int index)
    {
        ArgumentNullException.ThrowIfNull(series);
        return index < series.Texts.Count ? series.Texts[index] : index < series.Values.Count ? Invariant(series.Values[index]) : string.Empty;
    }

    /// <summary>The value of a cell of a series; zero when the series is shorter than the labels.</summary>
    public static decimal ValueAt(ChartSeries series, int index)
    {
        ArgumentNullException.ThrowIfNull(series);
        return index < series.Values.Count ? series.Values[index] : 0;
    }
}
