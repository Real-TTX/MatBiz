using System.Globalization;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Sales.Business;

/// <summary>
/// The key figure of the module on "Heute" (K-18): how many quotes wait for the customer's answer and what they are worth net. It does not follow
/// the period of the page: a quote waits until it is answered.
/// </summary>
internal sealed class OpenQuotesTile(SalesService sales) : ITile
{
    public string Id => "sales.openQuotes";

    public string? Permission => SalesModule.QuotesRead;

    public TileSize Size => TileSize.Small;

    public int Order => 200;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var open = await sales.OpenQuotesAsync(ct);

        // the sum in the currency of the company; quotes in another one stand beside it, never added up with it
        var own = open.Sums.FirstOrDefault(s => string.Equals(s.Currency, context.Currency, StringComparison.OrdinalIgnoreCase));
        var others = open.Sums.Where(s => s != own).Select(s => HomeClock.Money(s.Net, s.Currency, context.Culture)).ToList();
        var note = open.Count == 0
            ? context.Text("sales.Tile.OpenQuotes.None")
            : context.Text(open.Count == 1 ? "sales.Tile.OpenQuotes.One" : "sales.Tile.OpenQuotes.Count", context.Number(open.Count));
        return new TileDto(Id, TileKind.Kpi, context.Text("sales.Tile.OpenQuotes"))
        {
            Icon = SalesModule.QuoteIcon,
            Href = "/sales/Quotes?status=" + QuoteStates.Sent,
            Kpi = new KpiTile(context.Money(own?.Net ?? 0m), Note: others.Count == 0 ? note : note + " \u00b7 " + string.Join(" \u00b7 ", others)) { RawValue = own?.Net ?? 0m },
        };
    }
}

/// <summary>The quotes that wait for an answer, at "Angebote".</summary>
internal sealed class QuotesBadge(IBizHost host, IDocuments documents) : IMenuBadge
{
    public string Href => "/sales/Quotes";

    public Task<MenuBadge?> GetAsync(CancellationToken ct) =>
        SalesBadges.CountAsync(host, documents, SalesDocuments.Quote, QuoteStates.Sent, SalesModule.QuotesRead, "sales.Badge.Quotes", ct);
}

/// <summary>The orders that are not confirmed yet, at "Aufträge".</summary>
internal sealed class OrdersBadge(IBizHost host, IDocuments documents) : IMenuBadge
{
    public string Href => "/sales/Orders";

    public Task<MenuBadge?> GetAsync(CancellationToken ct) =>
        SalesBadges.CountAsync(host, documents, SalesDocuments.Order, OrderStates.Open, SalesModule.OrdersRead, "sales.Badge.Orders", ct);
}

internal static class SalesBadges
{
    /// <summary>How many documents of <paramref name="typeId"/> are in <paramref name="state"/>; null for none or without the right.</summary>
    public static async Task<MenuBadge?> CountAsync(IBizHost host, IDocuments documents, string typeId, string state, string right, string labelKey, CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || !host.Actor.Has(right))
        {
            return null;
        }

        var count = (await documents.SummaryAsync(new DocumentQuery(typeId, State: state), ct)).Count;
        return count == 0 ? null : MenuBadge.Count(count, MenuBadgeTone.Accent, Text.In(host.Actor.Language, labelKey, count));
    }
}

/// <summary>
/// "Zu erledigen" (K-17): a quote the customer has that ends within <see cref="Days"/> days or has ended, until it is answered. One point per quote
/// under the stable key <c>sales.quote.expires:&lt;id&gt;</c>.
/// </summary>
public sealed class SalesTodoSource(IBizHost host, IDocuments documents) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "quote.expires";

    /// <summary>How many days before its end a quote is brought up.</summary>
    public const int Days = 7;

    /// <summary>The key of a quote's point.</summary>
    public static string KeyOf(Guid quote) => "sales.quote.expires:" + quote.ToString("D");

    public string Module => ModuleIds.Sales;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var today = Today();
        var live = new List<string>();
        for (var page = 1; ; page++)
        {
            var found = await documents.ListAsync(
                new DocumentQuery(SalesDocuments.Quote, State: QuoteStates.Sent, ValidUntilTo: today.AddDays(Days), Page: new PageQuery(page, PageQuery.MaxPageSize)),
                ct);
            foreach (var quote in found.Items)
            {
                var ended = quote.ValidUntil < today;
                live.Add(KeyOf(quote.Id));
                await sink.RaiseAsync(
                    new TodoSignal(KeyOf(quote.Id), Module, Kind, ended ? "sales.Todo.Ended" : "sales.Todo.Ends")
                    {
                        Args = [quote.Number ?? string.Empty, quote.ContactName ?? string.Empty],
                        Record = new RecordRef(SalesDocuments.Quote, quote.Id),
                        ActionKey = "sales.Todo.Open",
                        ActionHref = "/sales/Quotes/Details?id=" + quote.Id.ToString("D"),
                        Icon = SalesModule.QuoteIcon,
                        Severity = ended ? TodoSeverity.Warn : TodoSeverity.Info,
                        DueDate = quote.ValidUntil,
                        Permission = SalesModule.QuotesWrite,
                    },
                    ct);
            }

            if (page * PageQuery.MaxPageSize >= found.Matching || found.Items.Count == 0)
            {
                break;
            }
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }

    /// <summary>Today in the company the source runs for.</summary>
    private DateOnly Today() => DateOnly.FromDateTime(HomeClock.Local(host.Clock.GetUtcNow(), host.Actor.TimeZone));
}
