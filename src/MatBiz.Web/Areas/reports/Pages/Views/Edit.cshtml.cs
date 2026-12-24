using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Reports.Pages.Views;

/// <summary>
/// A stored view as a form (<c>/reports/Views/Edit</c>): new, or with <c>?id=</c> to change and delete. <c>?handler=Contacts</c> and <c>?handler=Items</c> answer its pickers.
/// </summary>
[RequireRight(ReportsModule.Read)]
public sealed class EditModel(ReportViewService views, ReportService reports, IContactReader contacts, IItemReader items, IBizHost host) : UiPageModel
{
    /// <summary>How many a picker offers at once.</summary>
    private const int PickSize = 20;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Measure { get; set; }

    [BindProperty]
    public string? GroupBy { get; set; }

    [BindProperty]
    public string? Period { get; set; }

    [BindProperty]
    public DateOnly? From { get; set; }

    [BindProperty]
    public DateOnly? To { get; set; }

    [BindProperty]
    public string? Compare { get; set; }

    [BindProperty]
    public string? Display { get; set; }

    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? TaxCase { get; set; }

    [BindProperty]
    public bool Shared { get; set; }

    /// <summary>The view as it is stored; null for a new one.</summary>
    public ViewDto? Stored { get; private set; }

    /// <summary>Whether the person may share views with the company.</summary>
    public bool MayShare => host.Actor.Has(ReportsModule.Manage);

    /// <summary>Whether the person may choose a customer.</summary>
    public bool SeesContacts => reports.SeesContacts;

    /// <summary>Whether the person may choose an item.</summary>
    public bool SeesItems => reports.SeesItems;

    /// <summary>The figures to choose from; an empty first one when the stored figure is gone.</summary>
    public IReadOnlyList<Choice> Measures { get; private set; } = [];

    /// <summary>The rows to choose from.</summary>
    public IReadOnlyList<Choice> Groups { get; private set; } = [];

    /// <summary>The tax cases to choose from, the first one for all.</summary>
    public IReadOnlyList<Choice> TaxCases { get; private set; } = [];

    /// <summary>The chosen customer.</summary>
    public IReadOnlyList<Choice> ChosenContact { get; private set; } = [];

    /// <summary>The chosen item.</summary>
    public IReadOnlyList<Choice> ChosenItem { get; private set; } = [];

    /// <summary>The names <paramref name="keys"/> have under <paramref name="prefix"/>.</summary>
    public static IReadOnlyList<Choice> Named(IEnumerable<string> keys, string prefix) => [.. keys.Select(k => new Choice(k, Text.T(prefix + k)))];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var view = Stored?.Definition ?? new ViewDefinition { GroupBy = SeesContacts ? ReportGroups.Contact : ReportGroups.Month, Period = "thisYear" };
        (Revision, Name, Shared) = (Stored?.Revision, Stored?.Name, Stored?.Shared ?? false);
        (Measure, GroupBy, Period, From, To) = (view.Measure, view.GroupBy, view.Period, view.From, view.To);
        (Compare, Display, ContactId, ItemId, TaxCase) = (view.Compare, view.Display, view.ContactId, view.ItemId, view.TaxCase);
        await ChoicesAsync(ct);
        if (Stored is not null && !Measures.Any(m => m.Value == Measure && m.Value.Length > 0))
        {
            // gone for good, or only out of this person's reach
            AddError(nameof(Measure), Text.T(ReportMeasures.All.Contains(view.Measure) ? "reports.Error.MeasureForbidden" : "reports.Error.MeasureUnknown"));
        }

        // a filter the person may not read is not on the form, and nobody saves a view without knowing what it is about
        if (!SeesContacts && (view.GroupBy == ReportGroups.Contact || view.ContactId is not null))
        {
            AddError(null, Text.T("reports.Error.ContactsForbidden"));
        }

        if (!SeesItems && view.ItemId is not null)
        {
            AddError(null, Text.T("reports.Error.ItemsForbidden"));
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var saved = await TryAsync(() => views.SaveAsync(
            new ViewInput
            {
                Name = Name ?? string.Empty,
                Shared = Shared,
                Revision = Revision,
                Definition = new ViewDefinition
                {
                    Measure = Measure ?? string.Empty,
                    GroupBy = GroupBy ?? string.Empty,
                    Period = Period ?? string.Empty,
                    From = From,
                    To = To,
                    Compare = Compare ?? string.Empty,
                    Display = Display ?? string.Empty,
                    ContactId = ContactId,
                    ItemId = ItemId,
                    TaxCase = TaxCase,
                },
            },
            Id,
            ct));
        if (saved is null)
        {
            await ChoicesAsync(ct);
            return Page();
        }

        Flash(Text.T("reports.Views.Saved"));
        return Redirect(ReportAddress.Run(saved.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        // what stands in the form does not matter any more
        ModelState.Clear();
        if (await TryAsync(async () =>
            {
                await views.DeleteAsync(stored.Id, Revision, ct);
                return stored;
            }) is null)
        {
            await ChoicesAsync(ct);
            return Page();
        }

        Flash(Text.T("reports.Views.Deleted"));
        return Redirect(ReportsModule.Pages);
    }

    /// <summary>The customers the picker offers.</summary>
    public async Task<IActionResult> OnGetContactsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var number = Math.Max(1, page ?? 1);
        var found = SeesContacts && contacts.Available ? await contacts.SearchAsync(q, SeesExpense ? null : ContactRole.Customer, Math.Min((number * PickSize) + 1, 500), ct) : [];
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize)
                .Select(c => new { value = c.AppId.ToString("D"), name = c.Name, description = string.IsNullOrEmpty(c.City) ? c.Number : c.Number + " \u00b7 " + c.City }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>The items the picker offers.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var number = Math.Max(1, page ?? 1);
        var found = SeesItems && items.Available ? await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), null, ct) : [];
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = i.Number + " \u00b7 " + i.Name, description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>Runs <paramref name="action"/> unless the form has an error already; what it refuses stands at its field.</summary>
    private async Task<ViewDto?> TryAsync(Func<Task<ViewDto>> action)
    {
        if (!ModelState.IsValid)
        {
            return null;
        }

        try
        {
            return await action();
        }
        catch (BizException ex)
        {
            // a field that is not on the form has no place for its error
            AddError(ex.Field == nameof(ItemId) && !SeesItems ? null : ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return null;
        }
    }

    /// <summary>The stored view, when there is one to change.</summary>
    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return false;
        }

        Stored = Id is { } id ? await views.GetAsync(id, ct) : null;
        return Id is null || Stored is { MayEdit: true };
    }

    /// <summary>Whether a view may be about the expense: then a contact can be a supplier.</summary>
    private bool SeesExpense => views.Choices().ContainsKey(ReportMeasures.Expense);

    private async Task ChoicesAsync(CancellationToken ct)
    {
        var choices = views.Choices();
        Measures = Named(choices.Keys, "reports.Measure.");
        if (!choices.ContainsKey(Measure ?? string.Empty))
        {
            Measures = [new Choice(string.Empty, Text.T("reports.View.Choose")), .. Measures];
            Measure = string.Empty;
        }

        Groups = [.. ReportGroups.All.Where(g => g != ReportGroups.Contact || SeesContacts)
            .Select(g => new Choice(g, Text.T(g == ReportGroups.Contact && SeesExpense ? "reports.Group.either" : "reports.Group." + g)))];
        TaxCases = [new Choice(string.Empty, Text.T("reports.View.AllTaxCases")), .. (await reports.TaxCasesAsync(ct)).Select(o => new Choice(o.Value, o.Label))];
        if (!string.IsNullOrEmpty(TaxCase) && TaxCases.All(c => c.Value != TaxCase))
        {
            // the one the view has, although no document has it (any more)
            TaxCases = [.. TaxCases, new Choice(TaxCase, await reports.TaxCaseNameAsync(TaxCase, null, ct))];
        }

        ChosenContact = ContactId is { } contact ? [new Choice(contact.ToString("D"), await reports.ContactNameAsync(contact, ct) ?? Text.T("reports.Unknown.Contact"))] : [];
        ChosenItem = ItemId is { } item ? [new Choice(item.ToString("D"), await reports.ItemNameAsync(item, ct) ?? (SeesItems ? (await items.FindAsync(item, ct))?.Name : null) ?? Text.T("reports.Unknown.Item"))] : [];
    }
}
