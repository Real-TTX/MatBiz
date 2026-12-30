using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Audit;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>
/// The page of a contact (<c>/contacts/Details?id=</c>) with its tabs: "Übersicht" (master data, custom values), "Ansprechpartner" (the persons of a
/// company, the companies of a person), "Anschriften" (main and further addresses), "Verlauf" (the history entries and the changes of the audit
/// log in one timeline) and the tabs other modules add (<c>IRecordTabs</c>, K-13).
/// </summary>
[RequireRight(ContactsModule.Read)]
public sealed class DetailsModel(
    ContactService contacts,
    AddressService addresses,
    ContactLinkService links,
    ContactNoteService notes,
    AuditTrail audit,
    ILookups lookups,
    ICustomFields fields,
    IRecordContributions contributions) : PageModel
{
    /// <summary>The key of the tab "Übersicht".</summary>
    public const string OverviewTab = "contacts.overview";

    /// <summary>The key of the tab "Ansprechpartner".</summary>
    public const string PersonsTab = "contacts.persons";

    /// <summary>The key of the tab "Anschriften".</summary>
    public const string AddressesTab = "contacts.addresses";

    /// <summary>The key of the tab "Verlauf".</summary>
    public const string HistoryTab = "contacts.history";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The tab: <c>persons</c>, <c>addresses</c>, <c>history</c>, else the overview.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    public ContactDto Contact { get; private set; } = null!;

    /// <summary>The key of the active tab.</summary>
    public string Active { get; private set; } = OverviewTab;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<RecordActionDto> Actions { get; private set; } = [];

    /// <summary>The labels of salutation, industry, group and source.</summary>
    public IReadOnlyDictionary<string, string?> Labels { get; private set; } = new Dictionary<string, string?>();

    public ContactRef? Parent { get; private set; }

    public IReadOnlyList<ContactListItem> Children { get; private set; } = [];

    public IReadOnlyList<CustomFieldDisplayDto> Custom { get; private set; } = [];

    public IReadOnlyList<ContactLinkDto> Links { get; private set; } = [];

    public IReadOnlyList<AddressDto> Addresses { get; private set; } = [];

    public IReadOnlyList<TimelineEntry> Timeline { get; private set; } = [];

    /// <summary>The country of the company: an address there shows no country line (X-04: Switzerland for a company in Zurich).</summary>
    public string Home { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync([FromServices] IContactReader reader, [FromServices] ICompanyReader companies, CancellationToken ct)
    {
        if (await contacts.GetAsync(Id, ct) is not { } contact)
        {
            return NotFound();
        }

        Home = (await companies.CurrentAsync(ct)).Country;
        Contact = contact;
        var record = new RecordRef(ContactsModule.ContactType, Id);
        var href = "/contacts/Details?id=" + Id;
        Active = Tab switch
        {
            "persons" => PersonsTab,
            "addresses" => AddressesTab,
            "history" => HistoryTab,
            _ => OverviewTab,
        };
        var personsTitle = contact.Kind == ContactKind.Company ? Text.T("contacts.Tab.Persons") : Text.T("contacts.Tab.Companies");
        Tabs = await RecordView.TabsAsync(
            contributions,
            record,
            [
                new RecordTabDto(OverviewTab, Text.T("contacts.Tab.Overview"), "users", href),
                new RecordTabDto(PersonsTab, personsTitle, "user", href + "&tab=persons"),
                new RecordTabDto(AddressesTab, Text.T("contacts.Tab.Addresses"), "pin", href + "&tab=addresses"),
                new RecordTabDto(HistoryTab, Text.T("contacts.Tab.History"), "clock", href + "&tab=history"),
            ],
            Active,
            ct);
        Actions = await contributions.ActionsAsync(record, ct);

        switch (Active)
        {
            case PersonsTab:
                Links = contact.Kind == ContactKind.Company ? await links.PersonsOfAsync(Id, ct) : await links.CompaniesOfAsync(Id, ct);
                break;
            case AddressesTab:
                Addresses = await addresses.ListAsync(Id, ct);
                break;
            case HistoryTab:
                Timeline = Merge(await notes.ListAsync(Id, ct), (await audit.HistoryAsync(record, new PageQuery(1, 100), ct)).Items);
                break;
            default:
                Labels = new Dictionary<string, string?>
                {
                    ["salutation"] = await lookups.LabelAsync(ContactsModule.SalutationList, contact.Salutation, ct),
                    ["industry"] = await lookups.LabelAsync(ContactsModule.IndustryList, contact.Industry, ct),
                    ["group"] = await lookups.LabelAsync(ContactsModule.GroupList, contact.Group, ct),
                    ["source"] = await lookups.LabelAsync(ContactsModule.SourceList, contact.Source, ct),
                };
                Parent = contact.ParentId is { } parent ? await reader.FindAsync(parent, ct) : null;
                Children = contact.Kind == ContactKind.Company ? await contacts.ChildrenAsync(Id, ct) : [];
                Custom = contact.CustomFields is { } values ? await fields.DisplayAsync(ContactsModule.ContactType, values.GetRawText(), ct) : [];
                break;
        }

        return Page();
    }

    /// <summary>The entries of the history and of the audit log, newest first.</summary>
    private static List<TimelineEntry> Merge(IReadOnlyList<NoteDto> written, IReadOnlyList<AuditEntryDto> changes)
    {
        var entries = written.Select(n => new TimelineEntry(n.OccurredAt, ContactView.NoteIcon(n.Kind), ContactView.NoteKind(n.Kind), n.Text, null, null, null, n.Id))
            .ToList();

        // the audit entries of the notes themselves are the notes above
        foreach (var change in changes.Where(c => c.Record?.Type != "contacts.contactNote"))
        {
            var child = change.Record is { } r && change.Root is { } root && r != root;
            var what = child ? TextCatalog.Find("contacts.Timeline." + change.Record!.Type, BizLanguages.Current) ?? TextCatalog.Find("audit.Record." + change.Record.Type, BizLanguages.Current) : null;
            var title = AuditView.ActionText(change.Action) + (what is null ? string.Empty : " \u00b7 " + what);
            entries.Add(new TimelineEntry(
                change.OccurredUtc.UtcDateTime,
                "activity",
                title,
                change.Summary,
                AuditView.Who(change),
                new AuditChangeList(change.Action, change.Changes),
                change.Action == "deleted" ? "mat-timeline__error" : change.Action == "created" ? "mat-timeline__ok" : null,
                null));
        }

        return [.. entries.OrderByDescending(e => e.At)];
    }
}

/// <summary>One line of the tab "Verlauf": a history entry (<see cref="NoteId"/>) or a change of the audit log.</summary>
/// <param name="At">When (UTC).</param>
/// <param name="Icon">The icon.</param>
/// <param name="Title">What it is.</param>
/// <param name="Text">The text of a history entry, the summary of a change.</param>
/// <param name="Who">Who changed it; null for a history entry.</param>
/// <param name="Changes">The changed fields of a change; null for a history entry.</param>
/// <param name="Css">The mark of the line in the timeline.</param>
/// <param name="NoteId">The history entry; null for a change.</param>
public sealed record TimelineEntry(DateTime At, string Icon, string Title, string? Text, string? Who, AuditChangeList? Changes, string? Css, Guid? NoteId);
