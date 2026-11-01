using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>
/// Sales: one row per article that is on a channel, its channels as badges (online, waiting, failed). Which channels an article is on is chosen on the
/// article itself ("Vertriebskanäle", "Speichern und veröffentlichen") or on the page of the article here.
/// </summary>
[RequirePermission(ChannelsModule.Permissions.Read)]
public sealed class IndexModel(ChannelService channels, IPlatformContext platform, IEventReplay replay, MatCmsExport matCms, IRecordLinks links) : PageModelBase
{
    public sealed class OpenModel
    {
        [Display(Name = "Artikel")]
        public long? ProductId { get; set; }
    }

    [BindProperty]
    public OpenModel Open { get; set; } = new();

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ChannelsModule.Permissions.Write);

    public bool IsFirst { get; private set; }

    /// <summary>The module knows no article yet (switched on after the articles were made): they have to be read in once.</summary>
    public bool NoArticles { get; private set; }

    public IReadOnlyList<ChannelKind> Enabled => channels.EnabledChannels;

    /// <summary>Per channel: online, waiting, failed.</summary>
    public List<(ChannelKind Channel, int Online, int Waiting, int Failed)> Summary { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    /// <summary>The articles for the picker (MatUi FORM-25): name, number, final price.</summary>
    public async Task<IActionResult> OnGetProductsAsync(string? q, int? page)
    {
        var query = channels.Products();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = SqlLike.Contains(q);
            query = query.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Number, like) || (p.Manufacturer != null && EF.Functions.ILike(p.Manufacturer, like))
                || (p.SerialNumber != null && EF.Functions.ILike(p.SerialNumber, like)));
        }

        var number = Math.Max(1, page ?? 1);
        var total = await query.CountAsync(HttpContext.RequestAborted);
        var items = await query.OrderBy(p => p.Name).Skip((number - 1) * 20).Take(20).ToListAsync(HttpContext.RequestAborted);
        return new JsonResult(new
        {
            items = items.Select(p => new
            {
                value = p.ProductId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                name = p.Manufacturer is null ? p.Name : $"{p.Manufacturer} {p.Name}",
                description = $"{p.Number}" + (ChannelService.FinalPrice(p) is { } price ? $" · {Fmt.Money(price)}" : "") + (p.IsUnique ? " · Einzelstück" : ""),
            }),
            more = number * 20 < total,
            total,
        });
    }

    /// <summary>Opens an article on its page of channels.</summary>
    public IActionResult OnPostOpen()
        => Open.ProductId is { } id ? Redirect($"/channels/Product?id={id}") : Redirect("/channels");

    /// <summary>The articles as a file for the product import of the MatCMS shop.</summary>
    public async Task<IActionResult> OnGetMatCmsAsync()
    {
        var result = await matCms.BuildAsync(HttpContext.RequestAborted);
        return File(result.Content, "text/csv; charset=utf-8", $"matcms-shop-produkte-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>Reads the articles in from their events (once after switching the module on; again at any time, nothing doubles).</summary>
    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(ChannelsModule.ModuleId, ChannelsModule.ProductEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Artikel." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: die Artikel sind jetzt bekannt.");
        return Redirect("/channels");
    }

    private async Task LoadAsync()
    {
        var ct = HttpContext.RequestAborted;
        Head("Vertrieb", platform.TenantName, ("Vertriebskanäle", null), ("Artikel im Vertrieb", null));
        NoArticles = !await channels.Products().AnyAsync(ct);
        var counts = await channels.Listings().GroupBy(l => new { l.Channel, l.Status, l.NeedsUpdate })
            .Select(g => new { g.Key.Channel, g.Key.Status, g.Key.NeedsUpdate, Count = g.Count() }).ToListAsync(ct);
        Summary = [.. Enabled.Union(counts.Select(c => c.Channel).Distinct()).OrderBy(c => c).Select(c => (c,
            counts.Where(x => x.Channel == c && x.Status == ListingStatus.Active).Sum(x => x.Count),
            counts.Where(x => x.Channel == c && (x.Status is ListingStatus.Queued or ListingStatus.Ending || (x.Status == ListingStatus.Active && x.NeedsUpdate))).Sum(x => x.Count),
            counts.Where(x => x.Channel == c && x.Status == ListingStatus.Failed).Sum(x => x.Count)))];

        var listings = channels.Listings();
        var rows = channels.Products().Where(p => listings.Any(l => l.ProductId == p.ProductId));
        var result = await ListBuilder.RunAsync(rows, Request, Spec(listings), ct);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        // "Nothing yet" only when there is no offer at all: an article saved a moment ago may still be on its way here (its event follows).
        IsFirst = result.Toolbar.Total == 0 && !Request.Query.Any() && !await listings.AnyAsync(ct);
        var ids = result.Items.Select(p => p.ProductId).ToList();
        var byProduct = (await listings.Where(l => ids.Contains(l.ProductId)).OrderBy(l => l.Channel).ToListAsync(ct)).ToLookup(l => l.ProductId);
        Table = TableModel.Of("sales-table", "Artikel im Vertrieb", result.Items,
        [
            (new TableColumn("Artikel"), p => Ui.NameWithSub(ChannelService.DefaultTitle(p, ChannelKind.Shopify), $"/channels/Product?id={p.ProductId}", p.Number)),
            (new TableColumn("Kanäle"), p => Badges(byProduct[p.ProductId])),
            (new TableColumn("Endpreis", Numeric: true, HideOnPhone: true), p => Ui.Text(ChannelService.FinalPrice(p) is { } price ? Fmt.Money(price) : "–")),
            (new TableColumn("Zu tun", HideOnPhone: true), p => Todo(byProduct[p.ProductId])),
        ],
        p => CanWrite && links.Href("products.product", p.ProductId) is not null
            ? [new RowAction("eye", "Öffnen", $"/channels/Product?id={p.ProductId}"), new RowAction("edit", "Artikel bearbeiten", $"/products/Edit?id={p.ProductId}")]
            : [new RowAction("eye", "Öffnen", $"/channels/Product?id={p.ProductId}")]);
        Table = Table with { EmptyIcon = "share" };
    }

    /// <summary>A badge per channel: its name, in the tone of the state (the words of the state as a tooltip and for screen readers).</summary>
    private static IHtmlContent Badges(IEnumerable<Listing> listings)
        => new HtmlString(string.Join(" ", listings.Where(l => l.Status != ListingStatus.Ended).Select(l =>
            $"<span class=\"mat-pill mat-pill--{ChannelLabels.Tone(l.Status)}\" title=\"{System.Net.WebUtility.HtmlEncode(ChannelLabels.Of(l.Status))}\">"
            + $"{System.Net.WebUtility.HtmlEncode(ChannelLabels.Of(l.Channel))}<span class=\"mat-sr-only\">: {System.Net.WebUtility.HtmlEncode(ChannelLabels.Of(l.Status))}</span></span>")));

    private static IHtmlContent Todo(IEnumerable<Listing> listings)
    {
        var todo = listings.Select(l => l.Status switch
        {
            ListingStatus.Queued when !ChannelService.IsAutomated(l.Channel) => $"auf {ChannelLabels.Of(l.Channel)} einstellen",
            ListingStatus.Ending when !ChannelService.IsAutomated(l.Channel) => $"auf {ChannelLabels.Of(l.Channel)} löschen",
            ListingStatus.Active when l.NeedsUpdate && !ChannelService.IsAutomated(l.Channel) => $"auf {ChannelLabels.Of(l.Channel)} ändern",
            ListingStatus.Failed => $"{ChannelLabels.Of(l.Channel)}: Fehler",
            _ => null,
        }).OfType<string>().ToList();
        return todo.Count == 0 ? Ui.None : Ui.Text(string.Join(" · ", todo));
    }

    private static ListSpec<ProductRef> Spec(IQueryable<Listing> listings) => new()
    {
        Id = "sales",
        Action = "/channels",
        Label = "Artikel im Vertrieb",
        Noun = "Artikel",
        SearchPlaceholder = "Artikel, Nummer oder Seriennummer …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Number, like) || (p.SerialNumber != null && EF.Functions.ILike(p.SerialNumber, like))
                || (p.Manufacturer != null && EF.Functions.ILike(p.Manufacturer, like)));
        },
        Filters =
        [
            new FilterSpec<ProductRef>("kanal", "Kanal", ListBuilder.EnumOptions<ChannelKind>(ChannelLabels.Of),
                (q, v) => q.Where(p => listings.Any(l => l.ProductId == p.ProductId && l.Channel == Enum.Parse<ChannelKind>(v) && l.Status != ListingStatus.Ended))),
            new FilterSpec<ProductRef>("status", "Status", ListBuilder.EnumOptions<ListingStatus>(ChannelLabels.Of),
                (q, v) => q.Where(p => listings.Any(l => l.ProductId == p.ProductId && l.Status == Enum.Parse<ListingStatus>(v)))),
            new FilterSpec<ProductRef>("offen", "Zu tun", [new("ja", "Wartet auf Abgleich oder Fehler")],
                (q, v) => q.Where(p => listings.Any(l => l.ProductId == p.ProductId && (l.Status == ListingStatus.Queued || l.Status == ListingStatus.Ending
                    || l.Status == ListingStatus.Failed || (l.Status == ListingStatus.Active && l.NeedsUpdate))))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<ProductRef>, bool, IOrderedQueryable<ProductRef>>)>
        {
            ["changed"] = ("Geändert", (q, d) => d
                ? q.OrderByDescending(p => listings.Where(l => l.ProductId == p.ProductId).Max(l => l.UpdateDate))
                : q.OrderBy(p => listings.Where(l => l.ProductId == p.ProductId).Max(l => l.UpdateDate))),
            ["name"] = ("Artikel", (q, d) => d ? q.OrderByDescending(p => p.Name) : q.OrderBy(p => p.Name)),
            ["number"] = ("Artikelnummer", (q, d) => d ? q.OrderByDescending(p => p.Number) : q.OrderBy(p => p.Number)),
        },
        DefaultSort = "changed",
        DefaultDescending = true,
    };
}
