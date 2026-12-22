using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Lookups;

/// <summary>
/// One value list (<c>/Settings/Lookups/List?list=…</c>): its values, reordered by their handles and saved as an order (<c>?handler=Reorder</c>),
/// each value with its own page; an own list can be renamed. Without <c>list</c> the form of a new own list. Only with
/// <see cref="KernelRights.LookupsManage"/>.
/// </summary>
public sealed class ListModel(IBizHost host, LookupService lookups) : SettingsPageModel(host)
{
    /// <summary>The list; null for a new own list.</summary>
    [BindProperty(SupportsGet = true, Name = "list")]
    public string? ListKey { get; set; }

    /// <summary>The name of a new own list, or the new name of one.</summary>
    [BindProperty]
    public string? Label { get; set; }

    /// <summary>The keys of the values in their new order.</summary>
    [BindProperty]
    public List<string> Keys { get; set; } = [];

    /// <summary>The list with its values; null for a new one.</summary>
    public LookupListDto? List { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        Label = List?.Label;
        return Page();
    }

    /// <summary>Makes a new own list or renames one.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (List is { IsOwn: false })
        {
            return BadRequest();
        }

        LookupListDto saved;
        try
        {
            saved = await lookups.SaveListAsync(new LookupListInput(List?.Key, Label ?? string.Empty), ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T(List is null ? "fields.Values.ListCreated" : "fields.Values.ListSaved"));
        return Redirect(Address(saved.Key));
    }

    /// <summary>Saves the order of the values as the list shows it now.</summary>
    public async Task<IActionResult> OnPostReorderAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (List is null)
        {
            return NotFound();
        }

        try
        {
            await lookups.ReorderAsync(List.Key, Keys, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("fields.Values.Ordered"));
        return Redirect(Address(List.Key));
    }

    /// <summary>The page of a list.</summary>
    public static string Address(string list) => "/Settings/Lookups/List?list=" + Uri.EscapeDataString(list);

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.LookupsManage) is { } refused)
        {
            return refused;
        }

        if (ListKey is null)
        {
            return null;
        }

        List = await lookups.GetListAsync(ListKey, ct);
        return List is null ? NotFound() : null;
    }
}
