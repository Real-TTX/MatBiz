using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>
/// One article on all channels: per channel its offer (or none), what to do next, and the text the channel gets. On a channel without API a person
/// reports here (or through the browser extension) that the offer is online, changed, deleted or sold.
/// </summary>
[RequirePermission(ChannelsModule.Permissions.Read)]
public sealed class ProductModel(ChannelService channels, IPlatformContext platform, IRecordLinks links, IProductChannels choice) : PageModelBase
{
    /// <summary>The article (id of the module "products").</summary>
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    /// <summary>Opened from a link to an offer (record page "channels.listing").</summary>
    [BindProperty(SupportsGet = true)]
    public long? Listing { get; set; }

    public ProductRef Product { get; private set; } = null!;

    public string? ConditionLabel { get; private set; }

    public string? ProductHref { get; private set; }

    public bool CanWrite => platform.Has(ChannelsModule.Permissions.Write);

    public sealed record ChannelView(ChannelKind Channel, bool Enabled, Listing? Listing, AdText Ad);

    public List<ChannelView> Views { get; private set; } = [];

    /// <summary>The switches per channel on top of the page.</summary>
    public ProductChannelForm Form { get; private set; } = new([], new HashSet<string>());

    /// <summary>Saves the choice of channels; with <paramref name="publish"/> the checked ones go online.</summary>
    public async Task<IActionResult> OnPostChannelsAsync(bool publish)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var choices = ProductChannelPost.Read(Request.Form);
        var problems = await choice.SaveAsync(Id, choices, publish, HttpContext.RequestAborted);
        var count = choices.Count(c => c.Selected && !problems.ContainsKey(c.Key));
        Flash(publish && count > 0 ? $"Wird auf {Ui.Plural(count, "Kanal", "Kanälen")} veröffentlicht." : "Die Kanäle sind gespeichert.");
        if (problems.Count > 0)
        {
            FlashError(string.Join(" ", problems.Select(p => $"{p.Key}: {p.Value}")));
        }

        return Redirect($"/channels/Product?id={Id}");
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Listing is { } listingId && await channels.FindAsync(listingId, HttpContext.RequestAborted) is { } listing)
        {
            return Redirect($"/channels/Product?id={listing.ProductId}");
        }

        return await LoadAsync() ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostEditAsync(long listingId, string? title, decimal? price, string? category)
        => await RunAsync(() => channels.EditAsync(listingId, title, price, category, HttpContext.RequestAborted), "Das Angebot ist geändert.");

    public async Task<IActionResult> OnPostPublishedAsync(long listingId, string? url, string? externalId)
        => await RunAsync(() => channels.MarkPublishedAsync(listingId, externalId, url, HttpContext.RequestAborted), "Als online gemeldet.");

    public async Task<IActionResult> OnPostUpdatedAsync(long listingId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await channels.MarkUpdatedAsync(listingId, HttpContext.RequestAborted);
        Flash("Die Änderung ist als übernommen gemeldet.");
        return Redirect($"/channels/Product?id={Id}");
    }

    public async Task<IActionResult> OnPostEndAsync(long listingId)
        => await RunAsync(() => channels.EndAsync(listingId, "von Hand beendet", HttpContext.RequestAborted), "Das Angebot wird beendet.");

    public async Task<IActionResult> OnPostEndedAsync(long listingId)
        => await RunAsync(() => channels.MarkEndedAsync(listingId, HttpContext.RequestAborted), "Als gelöscht gemeldet.");

    public async Task<IActionResult> OnPostSoldAsync(long listingId, decimal? price, string? buyer)
        => await RunAsync(() => channels.MarkSoldAsync(listingId, price, buyer, HttpContext.RequestAborted),
            "Als verkauft gemeldet: die anderen Angebote enden, der Vertrieb legt einen Auftrag an.");

    private async Task<IActionResult> RunAsync(Func<Task<ChangeResult<Listing>>> action, string success)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await action();
        if (result.Succeeded)
        {
            Flash(success);
        }
        else
        {
            FlashError(string.Join(" ", result.Errors.Values));
        }

        return Redirect($"/channels/Product?id={Id}");
    }

    private async Task<bool> LoadAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (await channels.ProductAsync(Id, ct) is not { } product)
        {
            return false;
        }

        Product = product;
        ConditionLabel = await channels.ConditionLabelAsync(product.Condition, ct);
        ProductHref = links.Href("products.product", product.ProductId);
        var listings = await channels.OfProductAsync(Id, ct);
        foreach (var channel in Enum.GetValues<ChannelKind>())
        {
            var listing = listings.FirstOrDefault(l => l.Channel == channel);
            var enabled = channels.IsEnabled(channel);
            if (enabled || listing is not null)
            {
                Views.Add(new ChannelView(channel, enabled, listing, await channels.ComposeAsync(product, channel, listing, ct)));
            }
        }

        var sub = string.Join(" · ", new[] { product.Number, ConditionLabel, ChannelService.FinalPrice(product) is { } final ? $"Endpreis {Fmt.Money(final)}" : null }
            .Where(x => x is not null));
        var states = await choice.OfAsync(product.ProductId, ct);
        Form = new ProductChannelForm(states, states.Where(s => s.Selected).Select(s => s.Key).ToHashSet(StringComparer.Ordinal));
        Head(product.Name, sub, ("Vertriebskanäle", null), ("Artikel im Vertrieb", "/channels"), (product.Name, null));
        return true;
    }
}
