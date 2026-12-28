using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The head of a price list: new (then its page opens, for the prices), change, delete.</summary>
[RequireRight(PricelistRights.Write)]
public sealed class EditModel(PriceListService lists, ICompanyReader companies, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id a new list gets: a form sent twice makes one list.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Currency { get; set; }

    [BindProperty]
    public PriceMode PriceMode { get; set; }

    [BindProperty]
    public DateOnly? ValidFrom { get; set; }

    [BindProperty]
    public DateOnly? ValidTo { get; set; }

    [BindProperty]
    public string? DiscountPercent { get; set; }

    [BindProperty]
    public bool IsActive { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    /// <summary>The list as it is stored; null for a new one.</summary>
    public PriceListDto? Stored { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } list)
        {
            (Revision, Code, Name, Currency, PriceMode, ValidFrom, ValidTo) = (list.Revision, list.Code, list.Name, list.Currency, list.PriceMode, list.ValidFrom, list.ValidTo);
            (DiscountPercent, IsActive, Notes) = (DocumentFormat.Percent(list.DiscountPercent, Language, blankZero: true), list.IsActive, list.Notes);
        }
        else
        {
            (Key, Currency, IsActive) = (Guid.CreateVersion7(), (await companies.CurrentAsync(ct)).Currency, true);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is null && Key != Guid.Empty && await lists.FindAsync(Key, ct) is { } made)
        {
            // the same form a second time
            return Redirect(PricelistsView.List(made.Id));
        }

        var input = new PriceListInput
        {
            Id = Id ?? (Key == Guid.Empty ? null : Key),
            Code = Code,
            Name = Name,
            Currency = Currency,
            PriceMode = PriceMode,
            ValidFrom = ValidFrom,
            ValidTo = ValidTo,
            IsActive = IsActive,
            DiscountPercent = ReadNumber(DiscountPercent, nameof(DiscountPercent)),
            Notes = Notes,
            Revision = Revision,
        };
        PriceListDto? saved = null;
        if (await TryAsync(async () => saved = await lists.SaveAsync(input, create: Id is null, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T(Id is null ? "pricelists.Created" : "pricelists.Saved"));
        return Redirect(PricelistsView.List(saved!.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        // what the form says of the list does not matter to its deletion
        ModelState.Clear();
        if (await TryAsync(() => lists.DeleteAsync(stored.Id, Revision, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Deleted"));
        return Redirect(PricelistsModule.Pages);
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await lists.FindAsync(id, ct) : null;
        return Id is null || Stored is not null;
    }
}
