using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages.Bins;

/// <summary>A storage bin: new ("Speichern und naechste" makes one after the other), change, delete. One where items lie is taken out of use instead.</summary>
[RequireRight(PricelistRights.Bins)]
public sealed class EditModel(BinService bins, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id a new bin gets: a form sent twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty(SupportsGet = true, Name = "location")]
    public Guid? LocationId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public bool IsActive { get; set; }

    /// <summary>The bin as it is stored; null for a new one.</summary>
    public BinDto? Stored { get; private set; }

    public IReadOnlyList<Choice> Locations { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } bin)
        {
            (Revision, Code, Name, IsActive) = (bin.Revision, bin.Code, bin.Name, bin.IsActive);
        }
        else
        {
            Key = Guid.CreateVersion7();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var input = new BinInput
        {
            Id = Id ?? (Key == Guid.Empty ? null : Key), LocationId = Stored?.LocationId ?? LocationId ?? Guid.Empty, Code = Code, Name = Name, IsActive = IsActive, Revision = Id is null ? null : Revision,
        };
        if (await TryAsync(() => bins.SaveAsync(input, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Bins.Saved"));
        return Redirect(next && Id is null ? $"{PricelistsModule.BinsPage}/Edit?location={input.LocationId:D}" : PricelistsModule.BinsPage);
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        ModelState.Clear();
        if (await TryAsync(() => bins.RemoveAsync(stored.Id, Revision, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Bins.Deleted"));
        return Redirect(PricelistsModule.BinsPage);
    }

    protected override string FieldOf(string field) => field == nameof(BinInput.LocationId) ? "location" : field;

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (!bins.Available)
        {
            return false;
        }

        Stored = Id is { } id ? await bins.FindAsync(id, ct) : null;
        var locations = (await bins.LocationsAsync(ct)).Where(l => l.IsActive).ToList();
        Locations = [.. locations.Select(l => new Choice(l.Id.ToString("D"), l.Name))];
        LocationId ??= (locations.FirstOrDefault(l => l.IsDefault) ?? locations.FirstOrDefault())?.Id;
        return Id is null || Stored is not null;
    }
}
