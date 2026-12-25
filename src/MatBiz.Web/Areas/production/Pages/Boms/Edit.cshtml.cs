using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages.Boms;

/// <summary>The bill of materials of an article (<c>/production/Boms/Edit?id=</c>); without one it asks which. Each component has its own page (<c>Line</c>).</summary>
[RequireRight(ProductionModule.Boms)]
public sealed class EditModel(BomService boms, IItemReader items, ICompanyReader companies, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    /// <summary>The article; null while none is chosen.</summary>
    public ItemRef? Item { get; private set; }

    /// <summary>Its bill; null before the first component.</summary>
    public BomDto? Bom { get; private set; }

    /// <summary>Whether the article was deleted, or is no goods any more: only deleting its bill is left.</summary>
    public bool IsGone => Bom is { IsGone: true };

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    public bool SeesCosts => boms.SeesCosts;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is null)
        {
            return Page();
        }

        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (Revision, Notes) = (Bom?.Revision, Bom?.Notes);
        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => ChangeAsync(
        async () =>
        {
            await boms.SetNotesAsync(Id!.Value, Notes, Revision, ct);
            Flash(Text.T("production.Flash.BomSaved"));
            return Redirect(ProductionView.Bom(Id.Value, canWrite: true));
        },
        ct);

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => ChangeAsync(
        async () =>
        {
            await boms.DeleteAsync(Id!.Value, Revision, ct);
            Flash(Text.T("production.Flash.BomDeleted"));
            return Redirect(ProductionModule.BomsPage);
        },
        ct);

    private Task<IActionResult> ChangeAsync(Func<Task<IActionResult>> change, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is null)
            {
                return NotFound();
            }

            try
            {
                return await change();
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

        Revision = Bom?.Revision;
        return Page();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Item = await items.FindAsync(Id!.Value, ct);
        Bom = await boms.FindAsync(Id.Value, ct);
        if (Bom is null && Item is not { Kind: ItemKind.Goods })
        {
            return false;
        }

        Currency = (await companies.CurrentAsync(ct)).Currency;
        return true;
    }
}
