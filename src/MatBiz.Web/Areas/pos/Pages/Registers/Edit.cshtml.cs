using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Registers;

/// <summary>A till (<c>/pos/Registers/Edit</c>): new without <c>?id=</c>, else with its quick keys.</summary>
[RequireRight(PosRights.Manage)]
public sealed class EditModel(RegisterService registers, ICompanyReader companies, IBizHost host) : PosPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id of a new till: the form sent twice creates one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public Guid? LocationId { get; set; }

    [BindProperty]
    public bool IsActive { get; set; } = true;

    /// <summary>The till as it is stored; null for a new one.</summary>
    public PosRegisterDto? Stored { get; private set; }

    /// <summary>The currency of the prices.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Its quick keys.</summary>
    public IReadOnlyList<PosKeyDto> Keys { get; private set; } = [];

    /// <summary>Where the goods can leave from; empty while the stock is off.</summary>
    public IReadOnlyList<Choice> Locations { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } r)
        {
            (Revision, Name, Code, LocationId, IsActive) = (r.Revision, r.Name, r.Code, r.LocationId, r.IsActive);
        }
        else
        {
            Key = Guid.CreateVersion7();
        }

        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var input = new PosRegisterInput { Id = Id ?? (Key == Guid.Empty ? null : Key), Name = Name, Code = Code, LocationId = LocationId, IsActive = IsActive };
            var saved = await registers.SaveAsync(input, Revision, create: Id is null, ct);
            Flash(Text.T(Id is null ? "pos.Flash.RegisterCreated" : "pos.Flash.RegisterSaved"));

            // a new till has no keys yet: that comes next
            return Redirect(Id is null ? PosModule.RegisterPage + "?id=" + saved.Id.ToString("D") : PosModule.RegistersPage);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Locations = [.. (await registers.LocationsAsync(ct)).Select(l => new Choice(l.Key.ToString("D"), l.Value))];
        if (Id is not { } id)
        {
            return true;
        }

        if (await registers.FindAsync(id, ct) is not { } register)
        {
            return false;
        }

        Stored = register;
        Currency = (await companies.CurrentAsync(ct)).Currency;
        Keys = await registers.KeysAsync(id, ct);
        return true;
    }
}
