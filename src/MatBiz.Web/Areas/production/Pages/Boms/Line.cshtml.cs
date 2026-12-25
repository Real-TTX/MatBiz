using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages.Boms;

/// <summary>A component of a bill of materials (<c>/production/Boms/Line?id=&amp;component=</c>), or a new one. The first one makes the bill.</summary>
[RequireRight(ProductionModule.Boms)]
public sealed class LineModel(BomService boms, IItemReader items, IBizHost host) : ProductionPage(host)
{
    /// <summary>The article that is made.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The component that is changed; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Component { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? ComponentId { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    public ItemRef Item { get; private set; } = null!;

    /// <summary>The component the picker shows as chosen.</summary>
    public IReadOnlyList<Choice> Chosen { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await items.FindAsync(Id, ct) is not { Kind: ItemKind.Goods })
        {
            return NotFound();
        }

        if (Component is { } known)
        {
            if ((await boms.FindAsync(Id, ct))?.Lines.FirstOrDefault(l => l.ComponentId == known) is not { } line)
            {
                return NotFound();
            }

            (ComponentId, Quantity) = (known, ProductionView.Field(line.Quantity));
        }

        await LoadAsync(ct);
        return Page();
    }

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => ChangeAsync(
        async () =>
        {
            var quantity = Number(Quantity, nameof(Quantity));
            if (ComponentId is null)
            {
                AddError(nameof(ComponentId), Text.T("production.Error.ComponentRequired"));
            }

            if (string.IsNullOrWhiteSpace(Quantity))
            {
                AddError(nameof(Quantity), Text.T("production.Error.QuantityRequired"));
            }

            if (!ModelState.IsValid)
            {
                return false;
            }

            await boms.SetLineAsync(Id, Component, new BomLineInput(ComponentId!.Value, quantity!.Value), Revision, ct);
            Flash(Text.T("production.Flash.BomSaved"));
            return true;
        },
        next ? ProductionView.BomLine(Id) : ProductionView.Bom(Id, canWrite: true),
        ct);

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => ChangeAsync(
        async () =>
        {
            await boms.RemoveLineAsync(Id, Component ?? Guid.Empty, Revision, ct);
            Flash(Text.T("production.Flash.BomSaved"));
            return true;
        },
        ProductionView.Bom(Id, canWrite: true),
        ct);

    private Task<IActionResult> ChangeAsync(Func<Task<bool>> change, string then, CancellationToken ct) => TryAsync(
        async () =>
        {
            try
            {
                if (await change())
                {
                    return Redirect(then);
                }
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("production.Error.Conflict"));
            }

            await LoadAsync(ct);
            return Page();
        },
        async ex =>
        {
            AddError(ex.Field == nameof(BomInput.Lines) ? null : ex.Field, Said(ex));
            await LoadAsync(ct);
            return Page();
        });

    private async Task LoadAsync(CancellationToken ct)
    {
        Item = await items.FindAsync(Id, ct) ?? throw new BizException("not_found", "production.Error.ItemUnknown");
        Revision = (await boms.FindAsync(Id, ct))?.Revision;
        Chosen = ComponentId is { } id && await items.FindAsync(id, ct) is { } chosen ? [new Choice(id.ToString("D"), chosen.Number + " \u00b7 " + chosen.Name)] : [];
    }
}
