using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Lookups;

/// <summary>
/// One value of a list (<c>/Settings/Lookups/Edit?list=…</c>, with <c>&amp;key=</c> to change one): label, colour, order, offered or not. The key
/// comes from the label and never changes; a value is never deleted, only switched off. Only with <see cref="KernelRights.LookupsManage"/>.
/// </summary>
public sealed class EditModel(IBizHost host, LookupService lookups) : SettingsPageModel(host)
{
    /// <summary>The list.</summary>
    [BindProperty(SupportsGet = true, Name = "list")]
    public string? ListKey { get; set; }

    /// <summary>The value; null for a new one.</summary>
    [BindProperty(SupportsGet = true, Name = "key")]
    public string? ValueKey { get; set; }

    [BindProperty]
    public string? Label { get; set; }

    [BindProperty]
    public string? Color { get; set; }

    [BindProperty]
    public int? SortOrder { get; set; }

    [BindProperty]
    public bool Active { get; set; } = true;

    /// <summary>The list with its values.</summary>
    public LookupListDto List { get; private set; } = null!;

    /// <summary>The value as it is stored; null for a new one.</summary>
    public LookupValueDto? Value { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (Value is { } v)
        {
            (Label, Color, SortOrder, Active) = (v.Label, v.Color, v.SortOrder, v.Active);
        }
        else
        {
            SortOrder = List.Values.Count == 0 ? 10 : List.Values.Max(x => x.SortOrder) + 10;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await lookups.SaveValueAsync(List.Key, new LookupValueInput(Value?.Key, Label ?? string.Empty, Active, Color, SortOrder), ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T(Value is null ? "fields.Value.Created" : "fields.Value.Saved"));
        return Redirect(ListModel.Address(List.Key));
    }

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.LookupsManage) is { } refused)
        {
            return refused;
        }

        if (ListKey is null || await lookups.GetListAsync(ListKey, ct) is not { } list)
        {
            return NotFound();
        }

        List = list;
        if (ValueKey is not null)
        {
            Value = list.Values.FirstOrDefault(v => v.Key == ValueKey);
            if (Value is null)
            {
                return NotFound();
            }
        }

        return null;
    }
}
