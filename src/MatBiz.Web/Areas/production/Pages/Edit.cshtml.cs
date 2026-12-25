using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>A new production order (<c>/production/Edit?item=</c>) or a planned one (<c>?id=</c>). <c>?handler=Items&amp;q=</c> offers the articles that have a bill of materials.</summary>
[RequireRight(ProductionModule.Write)]
public sealed class EditModel(ProductionOrderService orders, BomService boms, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The id of the new order: pressing the button twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    [BindProperty]
    public DateOnly? PlannedStart { get; set; }

    [BindProperty]
    public DateOnly? DueDate { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public ProductionOrderDto? Stored { get; private set; }

    /// <summary>The article the picker shows as chosen.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid? item, CancellationToken ct)
    {
        (Key, ItemId) = (Guid.CreateVersion7(), item);
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } order)
        {
            if (order.Status != ProductionStatus.Planned)
            {
                return Redirect(ProductionView.Order(order.Id));
            }

            (Revision, Quantity, PlannedStart, DueDate, Notes) = (order.Revision, ProductionView.Field(order.Quantity), order.PlannedStart, order.DueDate, order.Notes);
        }

        return Page();
    }

    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var found = await boms.OrderableAsync(new ListRequest { Search = q, Page = page ?? 1, PageSize = 20 }, ct);
        return new JsonResult(new
        {
            items = (page ?? 1) > found.Page ? [] : found.Items.Select(b => new { value = b.ItemId.ToString("D"), name = b.ItemNumber + " \u00b7 " + b.ItemName, description = Text.T("production.Boms.Parts", b.Components) }),
            more = found.Matching > found.Page * found.PageSize,
        });
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var input = new ProductionOrderInput
            {
                Id = Id is null ? Key : null, ItemId = Id is null ? ItemId : null, Quantity = Number(Quantity, nameof(Quantity)), PlannedStart = PlannedStart, DueDate = DueDate, Notes = Notes,
            };
            if (!ModelState.IsValid)
            {
                return await AgainAsync(ct);
            }

            try
            {
                var saved = Id is { } id ? await orders.UpdateAsync(id, input, Revision, ct) : await orders.CreateAsync(input, ct);
                Flash(Text.T(Id is null ? "production.Flash.Created" : "production.Flash.Saved", saved.Number));
                return Redirect(ProductionView.Order(saved.Id));
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("production.Error.Conflict"));
                return await AgainAsync(ct);
            }
        },
        async ex =>
        {
            AddError(ex.Field, Said(ex));
            return await AgainAsync(ct);
        });

    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Revision = Stored?.Revision;
        return Page();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            return (Stored = await orders.FindAsync(id, ct)) is not null;
        }

        Items = ItemId is { } item && await boms.FindAsync(item, ct) is { } bom ? [new Choice(item.ToString("D"), bom.ItemNumber + " \u00b7 " + bom.ItemName)] : [];
        return true;
    }
}
