using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Channels.Pages;

/// <summary>One order from a channel: buyer, address, lines.</summary>
[RequirePermission(ChannelsModule.Permissions.Read)]
public sealed class OrderModel(ChannelOrders orders, IRecordLinks links) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public ChannelOrder Order { get; private set; } = null!;

    public IReadOnlyList<ChannelOrderItem> Items { get; private set; } = [];

    public string? ProductHref(long? productId) => productId is { } id ? $"/channels/Product?id={id}" : null;

    public string? ArticleHref(long? productId) => links.Href("products.product", productId);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await orders.FindAsync(Id, HttpContext.RequestAborted) is not { } order)
        {
            return NotFound();
        }

        Order = order;
        Items = ChannelOrders.ItemsOf(order);
        Head(order.BuyerName, $"{ChannelLabels.Of(order.Channel)} · {order.ExternalId}", ("Vertriebskanäle", null), ("Bestellungen", "/channels/Orders"), (order.ExternalId, null));
        return Page();
    }
}
