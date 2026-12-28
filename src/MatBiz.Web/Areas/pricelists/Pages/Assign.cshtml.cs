using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>
/// Whom a price list is for: from the list (<c>?list=</c>, a customer or a price group), from a customer (<c>?for=</c>, then the list is chosen), or an assignment to change
/// (<c>?list=&amp;id=</c>). <c>?handler=Customers</c> answers the picker.
/// </summary>
[RequireRight(PricelistRights.Write)]
public sealed class AssignModel(PriceListService lists, IContactReader contacts, ILookups lookups, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true, Name = "list")]
    public Guid? ListId { get; set; }

    /// <summary>The customer the page was opened from.</summary>
    [BindProperty(SupportsGet = true, Name = "for")]
    public Guid? For { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id a new assignment gets: a form sent twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public string? PriceGroup { get; set; }

    [BindProperty]
    public string? Rank { get; set; }

    /// <summary>The list; null while one is to be chosen.</summary>
    public PriceListDto? List { get; private set; }

    /// <summary>The customer the page was opened from.</summary>
    public ContactRef? Customer { get; private set; }

    /// <summary>The assignment as it is stored; null for a new one.</summary>
    public PriceListAssignmentDto? Stored { get; private set; }

    public IReadOnlyList<Choice> CustomerChoice { get; private set; } = [];

    public IReadOnlyList<Choice> Groups { get; private set; } = [];

    public IReadOnlyList<Choice> Lists { get; private set; } = [];

    /// <summary>The page it was opened from.</summary>
    public string Origin => For is { } customer ? $"{PricelistsModule.ContactPage}?id={customer:D}" : PricelistsView.List(ListId!.Value, DetailsModel.ForTab);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } a)
        {
            (Revision, Rank) = (a.Revision, DocumentFormat.Whole(a.Rank));
        }
        else
        {
            (Key, Rank) = (Guid.CreateVersion7(), "1");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (ListId is not { } list)
        {
            AddError("list", Text.T("pricelists.Error.ListRequired"));
            return Page();
        }

        var rank = ReadNumber(Rank, nameof(Rank));
        if (rank is { } given && (given != decimal.Truncate(given) || given is < 1m or > PriceListService.MaxRank))
        {
            AddError(nameof(Rank), Text.T("pricelists.Error.Rank", PriceListService.MaxRank));
        }

        var input = new PriceListAssignmentInput
        {
            Id = Id ?? (Key == Guid.Empty ? null : Key),
            ContactId = Stored is null ? For ?? ContactId : Stored.ContactId,
            PriceGroup = Stored is null ? (For is null ? PriceGroup : null) : Stored.PriceGroup,
            Rank = ModelState.IsValid ? (int?)rank : null,
            Revision = Id is null ? null : Revision,
        };
        if (await TryAsync(() => lists.AssignAsync(list, input, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Assignments.Saved"));
        return Redirect(Origin);
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        ModelState.Clear();
        if (await TryAsync(() => lists.UnassignAsync(stored.PriceListId, stored.Id, Revision, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Assignments.Deleted"));
        return Redirect(Origin);
    }

    /// <summary>The customers the picker offers.</summary>
    public Task<IActionResult> OnGetCustomersAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct) => OfferCustomersAsync(contacts, q, page, ct);

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        List = ListId is { } id ? await lists.FindAsync(id, ct) : null;
        Customer = For is { } customer ? await contacts.FindAsync(customer, ct) : null;
        if ((ListId is not null && List is null) || (For is not null && Customer is null) || (ListId is null && For is null))
        {
            return false;
        }

        Stored = Id is { } known && List is not null ? (await lists.AssignmentsAsync(List.Id, ct)).FirstOrDefault(a => a.Id == known) : null;
        if (Id is not null && Stored is null)
        {
            return false;
        }

        if (For is not null)
        {
            Lists = [new Choice(string.Empty, Text.T("pricelists.Pick.List")), .. (await lists.ListAsync(ListRequest.Default with { PageSize = ListRequest.MaxPageSize }, ct)).Items.Select(l => new Choice(l.Id.ToString("D"), l.Name))];
        }
        else if (Stored is null)
        {
            Groups = [new Choice(string.Empty, Text.T("pricelists.Pick.Group")), .. (await lookups.ValuesAsync(PricelistsModule.GroupLookup, ct: ct)).Select(v => new Choice(v.Key, v.Label))];
            CustomerChoice = ContactId is { } chosen && await contacts.FindAsync(chosen, ct) is { } contact ? [new Choice(contact.AppId.ToString("D"), contact.Name)] : [];
        }

        return true;
    }
}
