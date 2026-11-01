using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>
/// The products of the Shopify shop next to the articles of MatBiz: link the ones that match, take over the others as new articles. Done once at the
/// start; afterwards MatBiz keeps the articles and Shopify gets them.
/// </summary>
[RequirePermission(ChannelsModule.Permissions.Write)]
public sealed class ShopifyModel(ShopifyImport import, ShopifyAdapter shopify, ChannelService channels, IPlatformContext platform) : PageModelBase
{
    public IReadOnlyList<ShopifyMatch> Matches { get; private set; } = [];

    public string? Problem { get; private set; }

    public bool CanCreate => import.CanCreate;

    public async Task OnGetAsync()
    {
        Head("Aus Shopify übernehmen", platform.TenantName, ("Vertriebskanäle", null), ("Artikel im Vertrieb", "/channels"), ("Shopify", null));
        Problem = !channels.IsEnabled(ChannelKind.Shopify) ? "Shopify ist nicht eingeschaltet." : shopify.Missing;
        if (Problem is null)
        {
            try
            {
                Matches = await import.MatchAsync(HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Problem = "Shopify antwortet nicht wie erwartet: " + ex.Message;
            }
        }
    }

    public async Task<IActionResult> OnPostLinkAsync(string shopifyId, long productId)
    {
        var match = (await import.MatchAsync(HttpContext.RequestAborted)).FirstOrDefault(m => m.Product.Id == shopifyId);
        if (match is null)
        {
            FlashError("Das Shopify-Produkt gibt es nicht (mehr).");
        }
        else if (await import.LinkAsync(match.Product, productId, HttpContext.RequestAborted) is { } error)
        {
            FlashError(error);
        }
        else
        {
            Flash($"„{match.Product.Title}“ ist mit dem Artikel verknüpft.");
        }

        return Redirect("/channels/Shopify");
    }

    /// <summary>Takes over one product (shopifyId) or all products that are neither linked nor match an article (no id).</summary>
    public async Task<IActionResult> OnPostCreateAsync(string? shopifyId)
    {
        var matches = (await import.MatchAsync(HttpContext.RequestAborted)).Where(m => m.Listing is null && m.Candidate is null
            && (shopifyId is null || m.Product.Id == shopifyId)).ToList();
        var made = new List<string>();
        var failed = new List<string>();
        foreach (var match in matches)
        {
            var (number, error) = await import.CreateAsync(match.Product, HttpContext.RequestAborted);
            if (error is null)
            {
                made.Add(number!);
            }
            else
            {
                failed.Add($"„{match.Product.Title}“: {error}");
            }
        }

        if (made.Count > 0)
        {
            Flash($"{Ui.Plural(made.Count, "Artikel", "Artikel")} übernommen ({string.Join(", ", made.Take(5))}{(made.Count > 5 ? " …" : "")}).");
        }

        if (failed.Count > 0)
        {
            FlashError(string.Join(" ", failed.Take(3)));
        }

        return Redirect("/channels/Shopify");
    }
}
