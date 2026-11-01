using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>The orders that came in through the channels; each one went to the sales module as an order (event channels.order.received).</summary>
[RequirePermission(ChannelsModule.Permissions.Read)]
public sealed class OrdersModel(ChannelOrders orders, ChannelsDbContext db, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool IsFirst { get; private set; }

    /// <summary>When the orders of the API channels were fetched last, and the last error.</summary>
    public List<ChannelSync> Syncs { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Head("Bestellungen aus Kanälen", platform.TenantName, ("Vertriebskanäle", null), ("Bestellungen", null));
        Syncs = await db.ChannelSync.AsNoTracking().OrderBy(s => s.Channel).ToListAsync(HttpContext.RequestAborted);
        var result = await ListBuilder.RunAsync(orders.Query(), Request, Spec(), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0 && !Request.Query.Any();
        Table = TableModel.Of("order-table", "Bestellungen", result.Items,
        [
            (new TableColumn("Bestellung"), o => Ui.NameWithSub(o.BuyerName, $"/channels/Order?id={o.Id}", o.ExternalId)),
            (new TableColumn("Kanal"), o => Ui.Text(ChannelLabels.Of(o.Channel))),
            (new TableColumn("Datum", HideOnPhone: true), o => Ui.Text(Fmt.Moment(o.OrderDate))),
            (new TableColumn("Ort", HideOnPhone: true), o => Ui.TextOrNone(string.Join(" ", new[] { o.PostalCode, o.City }.Where(x => !string.IsNullOrWhiteSpace(x))))),
            (new TableColumn("Summe", Numeric: true), o => Ui.Text(Fmt.Money(o.Total, o.Currency))),
            (new TableColumn("Status"), o => Ui.Pill(ChannelLabels.Of(o.Status), o.Status == ChannelOrderStatus.New ? "warn" : "ok")),
        ],
        o => [new RowAction("eye", "Öffnen", $"/channels/Order?id={o.Id}")]);
        Table = Table with { EmptyIcon = "receipt" };
    }

    private static ListSpec<ChannelOrder> Spec() => new()
    {
        Id = "channel-orders",
        Action = "/channels/Orders",
        Label = "Bestellungen",
        Noun = "Bestellungen",
        SearchPlaceholder = "Käufer, Bestellnummer oder Ort …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(o => EF.Functions.ILike(o.BuyerName, like) || EF.Functions.ILike(o.ExternalId, like) || (o.City != null && EF.Functions.ILike(o.City, like)));
        },
        Filters =
        [
            new FilterSpec<ChannelOrder>("kanal", "Kanal", ListBuilder.EnumOptions<ChannelKind>(ChannelLabels.Of), (q, v) => q.Where(o => o.Channel == Enum.Parse<ChannelKind>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<ChannelOrder>, bool, IOrderedQueryable<ChannelOrder>>)>
        {
            ["date"] = ("Datum", (q, d) => d ? q.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id) : q.OrderBy(o => o.OrderDate).ThenBy(o => o.Id)),
            ["total"] = ("Summe", (q, d) => d ? q.OrderByDescending(o => o.Total) : q.OrderBy(o => o.Total)),
        },
        DefaultSort = "date",
        DefaultDescending = true,
    };
}
