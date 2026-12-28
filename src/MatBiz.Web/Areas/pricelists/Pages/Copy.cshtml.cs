using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>Makes a new list of a price list, with a surcharge or a deduction on every price (<c>/pricelists/Copy?id=</c>).</summary>
[RequireRight(PricelistRights.Write)]
public sealed class CopyModel(PriceListService lists, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The id the new list gets: a form sent twice makes one list.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Percent { get; set; }

    [BindProperty]
    public DateOnly? ValidFrom { get; set; }

    [BindProperty]
    public DateOnly? ValidTo { get; set; }

    public PriceListDto List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Key = Guid.CreateVersion7();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Key != Guid.Empty && await lists.FindAsync(Key, ct) is { } made)
        {
            // the same form a second time
            return Redirect(PricelistsView.List(made.Id));
        }

        var input = new PriceListCopyInput
        {
            Id = Key == Guid.Empty ? null : Key, Code = Code, Name = Name, Percent = ReadNumber(Percent, nameof(Percent)), ValidFrom = ValidFrom, ValidTo = ValidTo,
        };
        PriceListDto? copy = null;
        if (await TryAsync(async () => copy = await lists.CopyAsync(Id, input, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Copied"));
        return Redirect(PricelistsView.List(copy!.Id));
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        List = (await lists.FindAsync(Id, ct))!;
        return List is not null;
    }
}
