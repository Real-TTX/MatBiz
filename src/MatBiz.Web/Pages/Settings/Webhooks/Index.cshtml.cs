using MatBiz.Contracts.Events;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

using MatBiz.Web.Hosting;

namespace MatBiz.Web.Pages.Settings.Webhooks;

/// <summary>The webhooks of the company (<c>/Settings/Webhooks</c>): a list, each with its own edit page. Without a company 404, without <see cref="KernelRights.WebhooksManage"/> 403.</summary>
[RequireRight(KernelRights.WebhooksManage)]
public sealed class IndexModel(IBizHost host, WebhookService webhooks) : UiPageModel
{
    public IReadOnlyList<WebhookDto> Webhooks { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (WebhookPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        Webhooks = await webhooks.ListAsync(ct);
        return Page();
    }
}

/// <summary>What the pages of the webhooks share.</summary>
internal static class WebhookPages
{
    /// <summary>404 without a company, 403 without <see cref="KernelRights.WebhooksManage"/>; null when the actor may.</summary>
    public static IActionResult? Refuse(UiPageModel page, IBizHost host)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return page.NotFound();
        }

        return actor.Has(KernelRights.WebhooksManage) ? null : page.StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>The tone of the pill of a delivery's state.</summary>
    public static string Tone(DeliveryState state) => state switch
    {
        DeliveryState.Delivered => "ok",
        DeliveryState.Failed => "error",
        _ => "busy",
    };
}
