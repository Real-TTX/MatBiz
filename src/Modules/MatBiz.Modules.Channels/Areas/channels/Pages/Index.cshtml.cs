using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>A row of the list of offers: the offer and its article (read model).</summary>
public sealed class ListingRow
{
    public Listing Listing { get; init; } = null!;

    public ProductRef? Product { get; init; }
}

/// <summary>
/// The offers on all channels: what is online, what waits (for the background work or for a person with the browser extension), what failed. Above
/// the list a form offers an article on a channel.
/// </summary>
[RequirePermission(ChannelsModule.Permissions.Read)]
public sealed class IndexModel(ChannelService channels, IPlatformContext platform, IEventReplay replay, MatCmsExport matCms) : PageModelBase
{
    public sealed class OfferModel
    {
        [Display(Name = "Artikel")]
        public long? ProductId { get; set; }

        [Display(Name = "Kanal")]
        public ChannelKind? Channel { get; set; }

        [Display(Name = "Preis")]
        public decimal? Price { get; set; }
    }

    [BindProperty]
    public OfferModel Offer { get; set; } = new();

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ChannelsModule.Permissions.Write);

    public bool IsFirst { get; private set; }

    /// <summary>The module knows no article yet (switched on after the articles were made): they have to be read in once.</summary>
    public bool NoArticles { get; private set; }

    public List<SelectListItem> Channels { get; private set; } = [];

    public IReadOnlyList<ChannelKind> Enabled => channels.EnabledChannels;

    /// <summary>Per channel: online, waiting, failed.</summary>
    public List<(ChannelKind Channel, int Online, int Waiting, int Failed)> Summary { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    /// <summary>The articles for the picker (MatUi FORM-25): name, number, final price.</summary>
    public async Task<IActionResult> OnGetProductsAsync(string? q, int? page)
    {
        var query = channels.Products().Where(p => p.Status == "Active");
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

    public async Task<IActionResult> OnPostOfferAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (Offer.ProductId is not { } productId || Offer.Channel is not { } channel)
        {
            ModelState.AddModelError(Offer.ProductId is null ? "Offer.ProductId" : "Offer.Channel", Offer.ProductId is null ? "Bitte wähle einen Artikel." : "Bitte wähle einen Kanal.");
            await LoadAsync();
            return Page();
        }

        var result = await channels.OfferAsync(productId, channel, null, Offer.Price, null, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field is "ProductId" or "Channel" or "Price" ? "Offer." + field : string.Empty, message);
            }

            await LoadAsync();
            return Page();
        }

        Flash(ChannelService.IsAutomated(channel)
            ? $"Der Artikel wird auf {ChannelLabels.Of(channel)} eingestellt (in den nächsten Minuten)."
            : $"Der Artikel wartet auf {ChannelLabels.Of(channel)}: mit der Browser-Erweiterung „MatBiz“ einstellen.");
        return Redirect($"/channels/Product?id={productId}");
    }

    private async Task LoadAsync()
    {
        Head("Vertriebskanäle", platform.TenantName, ("Vertriebskanäle", null), ("Angebote", null));
        Channels = [.. Enabled.Select(c => new SelectListItem(ChannelLabels.Of(c), c.ToString()))];
        NoArticles = !await channels.Products().AnyAsync(HttpContext.RequestAborted);
        var counts = await channels.Listings().GroupBy(l => new { l.Channel, l.Status, l.NeedsUpdate })
            .Select(g => new { g.Key.Channel, g.Key.Status, g.Key.NeedsUpdate, Count = g.Count() }).ToListAsync(HttpContext.RequestAborted);
        Summary = [.. Enabled.Union(counts.Select(c => c.Channel).Distinct()).OrderBy(c => c).Select(c => (c,
            counts.Where(x => x.Channel == c && x.Status == ListingStatus.Active).Sum(x => x.Count),
            counts.Where(x => x.Channel == c && (x.Status is ListingStatus.Queued or ListingStatus.Ending || (x.Status == ListingStatus.Active && x.NeedsUpdate))).Sum(x => x.Count),
            counts.Where(x => x.Channel == c && x.Status == ListingStatus.Failed).Sum(x => x.Count)))];

        var rows = from l in channels.Listings()
                   join p in channels.Products() on l.ProductId equals p.ProductId into products
                   from p in products.DefaultIfEmpty()
                   select new ListingRow { Listing = l, Product = p };
        var result = await ListBuilder.RunAsync(rows, Request, Spec(), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0 && !Request.Query.Any();
        Table = TableModel.Of("listing-table", "Angebote", result.Items,
        [
            (new TableColumn("Artikel"), r => Ui.NameWithSub(r.Product is null ? $"Artikel {r.Listing.ProductId}" : r.Product.Name, $"/channels/Product?id={r.Listing.ProductId}",
                r.Product?.Number)),
            (new TableColumn("Kanal"), r => Ui.Text(ChannelLabels.Of(r.Listing.Channel))),
            (new TableColumn("Preis", Numeric: true, HideOnPhone: true), r => r.Product is null ? Ui.None : Ui.Text(channels.PriceOn(r.Product, r.Listing.Channel, r.Listing) is { } price ? Fmt.Money(price) : "–")),
            (new TableColumn("Status"), r => Ui.Concat(Ui.Pill(ChannelLabels.Of(r.Listing.Status), ChannelLabels.Tone(r.Listing.Status)),
                r.Listing.NeedsUpdate ? Ui.Pill("Änderung offen", "warn") : Ui.Text(""))),
            (new TableColumn("Geändert", HideOnPhone: true), r => Ui.Text(Fmt.Moment(r.Listing.UpdateDate))),
        ],
        r => r.Listing.ExternalUrl is { } url && ChannelService.IsWebAddress(url)
            ? [new RowAction("eye", "Öffnen", $"/channels/Product?id={r.Listing.ProductId}"), new RowAction("link", $"Auf {ChannelLabels.Of(r.Listing.Channel)} ansehen", url)]
            : [new RowAction("eye", "Öffnen", $"/channels/Product?id={r.Listing.ProductId}")]);
        Table = Table with { EmptyIcon = "share" };
    }

    private static ListSpec<ListingRow> Spec() => new()
    {
        Id = "listings",
        Action = "/channels",
        Label = "Angebote",
        Noun = "Angebote",
        SearchPlaceholder = "Artikel, Nummer oder Seriennummer …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(r => r.Product != null && (EF.Functions.ILike(r.Product.Name, like) || EF.Functions.ILike(r.Product.Number, like)
                || (r.Product.SerialNumber != null && EF.Functions.ILike(r.Product.SerialNumber, like))));
        },
        Filters =
        [
            new FilterSpec<ListingRow>("kanal", "Kanal", ListBuilder.EnumOptions<ChannelKind>(ChannelLabels.Of), (q, v) => q.Where(r => r.Listing.Channel == Enum.Parse<ChannelKind>(v))),
            new FilterSpec<ListingRow>("status", "Status", ListBuilder.EnumOptions<ListingStatus>(ChannelLabels.Of), (q, v) => q.Where(r => r.Listing.Status == Enum.Parse<ListingStatus>(v))),
            new FilterSpec<ListingRow>("offen", "Zu tun", [new("ja", "Wartet auf Abgleich oder Fehler")],
                (q, v) => q.Where(r => r.Listing.Status == ListingStatus.Queued || r.Listing.Status == ListingStatus.Ending || r.Listing.Status == ListingStatus.Failed
                    || (r.Listing.Status == ListingStatus.Active && r.Listing.NeedsUpdate))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<ListingRow>, bool, IOrderedQueryable<ListingRow>>)>
        {
            ["changed"] = ("Geändert", (q, d) => d ? q.OrderByDescending(r => r.Listing.UpdateDate) : q.OrderBy(r => r.Listing.UpdateDate)),
            ["name"] = ("Artikel", (q, d) => d ? q.OrderByDescending(r => r.Product!.Name) : q.OrderBy(r => r.Product!.Name)),
            ["channel"] = ("Kanal", (q, d) => d ? q.OrderByDescending(r => r.Listing.Channel) : q.OrderBy(r => r.Listing.Channel)),
        },
        DefaultSort = "changed",
        DefaultDescending = true,
    };
}
