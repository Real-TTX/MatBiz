using MatBiz.Contracts.Lists;
using Microsoft.AspNetCore.Html;

namespace MatBiz.Web.Lists;

/// <summary>A tool at the end of a row: an icon button (open, edit).</summary>
/// <param name="Icon">The icon of MatUi's sprite.</param>
/// <param name="Label">The name (screen readers, the tip).</param>
/// <param name="Href">The address.</param>
public sealed record RowAction(string Icon, string Label, string Href);

/// <summary>How a page draws one column of its list: the key of the column in the list's definition and the cell of a row.</summary>
/// <typeparam name="T">The DTO of a row.</typeparam>
/// <param name="Key">The key of the column (<see cref="ColumnDefinitionDto.Key"/>).</param>
/// <param name="Cell">The content of the cell (a Razor template: <c>@&lt;a href="…"&gt;@item.Title&lt;/a&gt;</c>).</param>
public sealed record BizColumn<T>(string Key, Func<T, IHtmlContent> Cell)
{
    /// <summary>Monospaced (numbers of documents, codes).</summary>
    public bool Mono { get; init; }

    /// <summary>Left out on a phone (the card shows the rest).</summary>
    public bool HideOnPhone { get; init; }

    /// <summary>Keeps its heading in front of the value on a phone: a number that says nothing without its column (<c>mat-table__keep-label</c>).</summary>
    public bool KeepLabel { get; init; }
}

/// <summary>A column of a drawn table.</summary>
/// <param name="Key">The key.</param>
/// <param name="Header">The heading.</param>
/// <param name="Numeric">Right-aligned (<c>mat-num</c>).</param>
/// <param name="Mono">Monospaced.</param>
/// <param name="HideOnPhone">Left out on a phone.</param>
/// <param name="Primary">The main column (the name of the row).</param>
/// <param name="KeepLabel">Keeps its heading in front of the value on a phone.</param>
public sealed record BizTableColumn(string Key, string Header, bool Numeric, bool Mono, bool HideOnPhone, bool Primary, bool KeepLabel = false);

/// <summary>A row of a drawn table: its cells in the order of the columns and its tools.</summary>
public sealed record BizTableRow(IReadOnlyList<IHtmlContent> Cells, IReadOnlyList<RowAction> Actions);

/// <summary>The model of the partial <c>_BizTable</c>: caption, the chosen columns in their order, the rows.</summary>
/// <param name="Id">The id of the table in the page.</param>
/// <param name="Caption">The caption screen readers read.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The rows.</param>
public sealed record BizTableModel(string Id, string Caption, IReadOnlyList<BizTableColumn> Columns, IReadOnlyList<BizTableRow> Rows)
{
    /// <summary>Whether any row has a tool (then the table has a column for them).</summary>
    public bool HasActions => Rows.Any(r => r.Actions.Count > 0);
}

/// <summary>
/// The table of a list (port of generation 2's <c>TableModel.Of</c>): only the columns the request chose, in its order, with the headings of
/// the list's definition; every cell carries its <c>data-label</c> (on a phone the rows become cards), numbers are <c>mat-num</c>, the tools
/// of a row are icon buttons at its end.
/// </summary>
public static class BizTable
{
    /// <summary>The table of <paramref name="list"/> with the cells of <paramref name="columns"/> and the tools of <paramref name="actions"/>.</summary>
    public static BizTableModel Of<T>(ListPage<T> list, IReadOnlyList<BizColumn<T>> columns, Func<T, IReadOnlyList<RowAction>>? actions = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        return Of(list.Definition, list.Request, list.Result.Items, columns, actions);
    }

    /// <summary>The table of <paramref name="items"/> for the list <paramref name="definition"/> as <paramref name="request"/> chose its columns.</summary>
    public static BizTableModel Of<T>(
        ListDefinitionDto definition,
        ListRequest request,
        IEnumerable<T> items,
        IReadOnlyList<BizColumn<T>> columns,
        Func<T, IReadOnlyList<RowAction>>? actions = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(columns);
        var shown = ListAddress.ColumnsOf(request, definition)
            .Select(key => (Definition: definition.Columns.First(c => c.Key == key), Draw: columns.FirstOrDefault(c => c.Key == key)))
            .Where(c => c.Draw is not null)
            .ToList();

        // the title of the card on a phone: one column, the name rather than the number when both are fixed
        var primary = (shown.FirstOrDefault(c => c.Definition.Fixed && !c.Draw!.Mono).Definition ?? shown.FirstOrDefault(c => c.Definition.Fixed).Definition)?.Key;
        return new BizTableModel(
            ListViews.HtmlId(definition) + "-table",
            definition.Title,
            [.. shown.Select(c => new BizTableColumn(c.Definition.Key, c.Definition.Title, c.Definition.Numeric, c.Draw!.Mono, c.Draw.HideOnPhone, c.Definition.Key == primary, c.Draw.KeepLabel))],
            [.. items.Select(item => new BizTableRow([.. shown.Select(c => c.Draw!.Cell(item))], actions?.Invoke(item) ?? []))]);
    }

    /// <summary>A column drawn by <paramref name="cell"/> (in a page: <c>BizTable.Column&lt;NoteDto&gt;("title", @&lt;a …&gt;@item.Title&lt;/a&gt;)</c>).</summary>
    public static BizColumn<T> Column<T>(string key, Func<T, IHtmlContent> cell, bool mono = false, bool hideOnPhone = false, bool keepLabel = false) =>
        new(key, cell) { Mono = mono, HideOnPhone = hideOnPhone, KeepLabel = keepLabel };
}
