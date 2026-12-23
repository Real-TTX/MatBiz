using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock.Business;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>What the pages that book have in common: the item with its picker, the locations to choose from, reading numbers and the way on afterwards.</summary>
public abstract class StockFormPage(StockService stock, LocationService locations) : UiPageModel
{
    /// <summary>The address the item pickers ask.</summary>
    public const string ItemSource = "source-url=/stock?handler=Items";

    /// <summary>The item to book (<c>?item=</c>).</summary>
    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid? ItemId { get; set; }

    /// <summary>What is there of the chosen item; null while none is chosen.</summary>
    public StockLevelDto? Level { get; private set; }

    /// <summary>The active locations.</summary>
    public IReadOnlyList<Choice> Locations { get; private set; } = [];

    /// <summary>The default location; null before the first booking of the company.</summary>
    public Guid? DefaultLocation { get; private set; }

    /// <summary>Whether the person may make a location (the way on when there is only one).</summary>
    public bool CanManage => locations.CanManage;

    protected StockService Stock => stock;

    /// <summary>Reads the chosen item and the locations; for the drawing of the page.</summary>
    protected async Task LoadAsync(CancellationToken ct)
    {
        Level = ItemId is { } item ? await stock.LevelAsync(item, ct) : null;
        var all = await locations.ListAsync(ct: ct);
        Locations = [.. all.Select(l => new Choice(l.Id.ToString("D"), l.Name))];
        DefaultLocation = all.FirstOrDefault(l => l.IsDefault)?.Id;
    }

    /// <summary>The number typed into <paramref name="field"/>; an error at the field for text that is none.</summary>
    protected decimal? Number(string? text, string field)
    {
        var value = StockView.Read(text, out var valid);
        if (!valid)
        {
            AddError(field, Text.T("stock.Error.Number"));
        }

        return value;
    }

    /// <summary>
    /// Runs what the form asks for; a refusal stands at its field (<paramref name="fieldOf"/> names the field of the page for one of the service) and
    /// leaves the page as it was typed.
    /// </summary>
    protected async Task<bool> TryAsync(Func<Task> book, Func<string?, string?>? fieldOf = null)
    {
        ArgumentNullException.ThrowIfNull(book);
        if (!ModelState.IsValid)
        {
            return false;
        }

        try
        {
            await book();
            return true;
        }
        catch (BizException ex)
        {
            AddError(Field(fieldOf is null ? ex.Field : fieldOf(ex.Field)), Text.T(ex.TextKey, [.. ex.Args]));
        }

        return false;
    }

    /// <summary>The page after booking: the same form for the next one, or the stock of the item.</summary>
    protected IActionResult After(bool next, string form) => Redirect(next ? form : StockView.ItemHref(ItemId!.Value));

    /// <summary>The name of the form's field: the item is bound as <c>item</c>.</summary>
    private static string? Field(string? field) => field == nameof(ItemId) ? "item" : field;
}
