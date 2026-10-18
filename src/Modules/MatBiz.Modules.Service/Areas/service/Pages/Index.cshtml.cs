using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Pages;

/// <summary>The service tickets: priority, customer, technician, date, status; open ones first by default.</summary>
[RequirePermission(ServiceModule.Permissions.Read)]
public sealed class IndexModel(ServiceService service, IPlatformContext platform, IUserDirectory users, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ServiceModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        Head("Serviceaufträge", platform.TenantName, ("Service", null), ("Serviceaufträge", null));
        var result = await ListBuilder.RunAsync(service.Tickets().Include(t => t.Equipment), Request,
            await Spec.WithCustomFieldsAsync(ServiceModule.Records.Ticket, t => t.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        var names = await users.NamesAsync(result.Items.Where(t => t.TechnicianUserId is not null).Select(t => t.TechnicianUserId!.Value), HttpContext.RequestAborted);
        var today = service.Today;
        Table = TableModel.Of("ticket-table", "Serviceaufträge", result.Items,
        [
            (new TableColumn("Auftrag"), t => Ui.NameWithSub(t.Title, $"/service/Details?id={t.Id}",
                $"{t.Number} · {Labels.Of(t.Kind)}{(t.CustomerName is null ? "" : " · " + t.CustomerName)}{(t.Equipment is null ? "" : " · " + t.Equipment.Name)}")),
            (new TableColumn("Priorität", HideOnPhone: true), t => Ui.Pill(Labels.Of(t.Priority), Labels.Tone(t.Priority))),
            (new TableColumn("Techniker", HideOnPhone: true), t => Ui.Person(t.TechnicianUserId is { } u ? names.GetValueOrDefault(u) : null)),
            (new TableColumn("Termin"), t => t.ScheduledDate is { } d
                ? ServiceService.IsOpen(t) && d < today ? Ui.Pill(Fmt.Date(d), "error") : Ui.Text(Fmt.Date(d))
                : Ui.TextOrNone(null)),
            (new TableColumn("Status"), t => Ui.Pill(Labels.Of(t.Status), Labels.Tone(t.Status))),
        ],
        t => CanWrite && ServiceService.IsOpen(t)
            ? [new RowAction("eye", "Öffnen", $"/service/Details?id={t.Id}"), new RowAction("edit", "Bearbeiten", $"/service/Edit?id={t.Id}")]
            : [new RowAction("eye", "Öffnen", $"/service/Details?id={t.Id}")]);
        Table = Table with { EmptyIcon = "wrench" };
    }

    private static readonly ListSpec<Ticket> Spec = new()
    {
        Id = "service",
        Action = "/service",
        Label = "Serviceaufträge",
        Noun = "Aufträge",
        SearchPlaceholder = "Betreff, Nummer oder Kunde …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(t => EF.Functions.ILike(t.Title, like) || EF.Functions.ILike(t.Number, like) || (t.CustomerName != null && EF.Functions.ILike(t.CustomerName, like)));
        },
        Filters =
        [
            new FilterSpec<Ticket>("stand", "Stand", [new("offen", "Offen"), new("erledigt", "Erledigt oder abgerechnet")],
                (q, v) => v == "erledigt"
                    ? q.Where(t => t.Status == TicketStatus.Done || t.Status == TicketStatus.Billed)
                    : q.Where(t => t.Status == TicketStatus.New || t.Status == TicketStatus.Scheduled || t.Status == TicketStatus.InProgress)),
            new FilterSpec<Ticket>("status", "Status", ListBuilder.EnumOptions<TicketStatus>(Labels.Of), (q, v) => q.Where(t => t.Status == Enum.Parse<TicketStatus>(v))),
            new FilterSpec<Ticket>("art", "Art", ListBuilder.EnumOptions<TicketKind>(Labels.Of), (q, v) => q.Where(t => t.Kind == Enum.Parse<TicketKind>(v))),
            new FilterSpec<Ticket>("prio", "Priorität", ListBuilder.EnumOptions<TicketPriority>(Labels.Of), (q, v) => q.Where(t => t.Priority == Enum.Parse<TicketPriority>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Ticket>, bool, IOrderedQueryable<Ticket>>)>
        {
            ["number"] = ("Nummer", (q, d) => d ? q.OrderBy(t => t.Number) : q.OrderByDescending(t => t.Number)),
            ["priority"] = ("Priorität", (q, d) => d ? q.OrderBy(t => t.Priority).ThenBy(t => t.Number) : q.OrderByDescending(t => t.Priority).ThenBy(t => t.Number)),
            ["date"] = ("Termin", (q, d) => d ? q.OrderByDescending(t => t.ScheduledDate) : q.OrderBy(t => t.ScheduledDate == null).ThenBy(t => t.ScheduledDate)),
        },
        DefaultSort = "number",
    };
}
