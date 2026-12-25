using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Registers;

/// <summary>A quick key of a till (<c>/pos/Registers/Key?register=</c>), new without <c>?id=</c>.</summary>
[RequireRight(PosRights.Manage)]
public sealed class KeyModel(RegisterService registers, SaleService sales, IBizHost host) : PosPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Register { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The revision of the till: keys are saved together, so a change of somebody else is not overwritten.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Label { get; set; }

    [BindProperty]
    public string? Group { get; set; }

    [BindProperty]
    public bool EveryRegister { get; set; }

    /// <summary>The till.</summary>
    public PosRegisterDto Till { get; private set; } = null!;

    /// <summary>The key as it is stored; null for a new one.</summary>
    public PosKeyDto? Stored { get; private set; }

    /// <summary>The item of the key, named for the picker.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    private IReadOnlyList<PosKeyDto> Keys { get; set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Revision = Till.Revision;
        if (Stored is { } k)
        {
            (ItemId, Label, Group, EveryRegister) = (k.ItemId, k.OwnLabel, k.Group, k.EveryRegister);
        }

        return Page();
    }

    /// <summary>Items for the picker.</summary>
    public async Task<IActionResult> OnGetPickAsync(string? q, CancellationToken ct) => new JsonResult(new
    {
        items = (await sales.SearchItemsAsync(string.IsNullOrWhiteSpace(q) ? "-" : q, 20, ct)).Select(i => new { value = i.AppId.ToString("D"), name = i.Name, description = i.Number }),
        more = false,
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!await LoadAsync(ct))
            {
                return NotFound();
            }

            var item = ItemId ?? throw new BizException("required", "pos.Error.ItemRequired") { Field = nameof(ItemId) };
            var last = Keys.Count == 0 ? 0 : Keys.Max(k => k.SortOrder);
            var mine = new PosKeyInput(item, Label, Group, Stored?.SortOrder ?? last + 10, EveryRegister) { Id = Stored?.Id };
            await SaveAsync(Stored is null ? [.. Keys.Select(Same), mine] : [.. Keys.Select(k => k.Id == Stored.Id ? mine : Same(k))], ct);
            Flash(Text.T("pos.Flash.KeySaved"));
            return Redirect(TillPage);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    /// <summary>Takes the key off the till.</summary>
    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!await LoadAsync(ct))
            {
                return NotFound();
            }

            await SaveAsync([.. Keys.Where(k => k.Id != Id).Select(Same)], ct);
            Flash(Text.T("pos.Flash.KeyRemoved"));
            return Redirect(TillPage);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private string TillPage => PosModule.RegisterPage + "?id=" + Register.ToString("D");

    private static PosKeyInput Same(PosKeyDto key) => new(key.ItemId, key.OwnLabel, key.Group, key.SortOrder, key.EveryRegister) { Id = key.Id };

    private Task SaveAsync(IReadOnlyList<PosKeyInput> keys, CancellationToken ct) => registers.SaveKeysAsync(Register, new PosKeysInput(keys, Revision), ct);

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await registers.FindAsync(Register, ct) is not { } till)
        {
            return false;
        }

        Till = till;
        Keys = await registers.KeysAsync(Register, ct);
        Stored = Id is { } id ? Keys.FirstOrDefault(k => k.Id == id) : null;
        if (Id is not null && Stored is null)
        {
            return false;
        }

        Items = ItemId is { } chosen && chosen != Stored?.ItemId && await sales.FindItemAsync(chosen, ct) is { } item
            ? [new Choice(chosen.ToString("D"), item.Name)]
            : Stored is { } key ? [new Choice(key.ItemId.ToString("D"), key.ItemName ?? key.Label)] : [];
        return true;
    }
}
