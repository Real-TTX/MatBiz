using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

using MatBiz.Contracts.Rights;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Pages.Settings.Webhooks;

/// <summary>
/// A webhook (<c>/Settings/Webhooks/Edit</c>): new (without id), change, a new secret, a test, delete, and its last deliveries. The secret is
/// shown in the answer of the creation or the renewal only, never again.
/// </summary>
[RequireRight(KernelRights.WebhooksManage)]
public sealed class EditModel(IBizHost host, WebhookService webhooks, IEventCatalog catalog) : UiPageModel
{
    /// <summary>How many deliveries the page shows.</summary>
    public const int DeliveriesShown = 20;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Address { get; set; }

    [BindProperty]
    public bool IsActive { get; set; } = true;

    /// <summary>The chosen types, joined by a comma (the picker posts them so); empty for every type.</summary>
    [BindProperty]
    public string? EventTypes { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The name the webhook had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>The secret, right after it was made; null on every other answer.</summary>
    public string? NewSecret { get; private set; }

    /// <summary>The types of event to choose from: those of the modules that are on.</summary>
    public IReadOnlyList<Choice> Events { get; private set; } = [];

    /// <summary>The last deliveries (of a stored webhook).</summary>
    public IReadOnlyList<WebhookDeliveryDto> Deliveries { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (WebhookPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        if (Id is { } id)
        {
            if (await webhooks.GetAsync(id, ct) is not { } hook)
            {
                return NotFound();
            }

            Show(hook);
        }

        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (WebhookPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        WebhookSavedDto saved;
        try
        {
            saved = await webhooks.SaveAsync(new WebhookInput(Id, Name, Address, Types(), IsActive, Revision), ct);
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await PrepareAsync(ct);
            return Page();
        }

        if (saved.Secret is null)
        {
            Flash(Text.T("events.Webhooks.Saved"));
            return Redirect("/Settings/Webhooks");
        }

        // a new webhook: its secret is shown on this answer only
        ModelState.Clear();
        Show(saved.Webhook);
        NewSecret = saved.Secret;
        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSecretAsync(CancellationToken ct) => await OnExistingAsync(async id =>
    {
        var renewed = await webhooks.RenewSecretAsync(id, ct);
        ModelState.Clear();
        Show(renewed.Webhook);
        NewSecret = renewed.Secret;
        await PrepareAsync(ct);
        return Page();
    });

    public async Task<IActionResult> OnPostTestAsync(CancellationToken ct) => await OnExistingAsync(async id =>
    {
        await webhooks.SendTestAsync(id, ct);
        Flash(Text.T("events.Webhooks.TestSent"));
        return Redirect("/Settings/Webhooks/Edit?id=" + id);
    });

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => await OnExistingAsync(async id =>
    {
        await webhooks.DeleteAsync(id, Revision, ct);
        Flash(Text.T("events.Webhooks.Deleted"));
        return Redirect("/Settings/Webhooks");
    });

    /// <summary>The tone of a delivery's pill.</summary>
    public static string Tone(DeliveryState state) => WebhookPages.Tone(state);

    private async Task<IActionResult> OnExistingAsync(Func<Guid, Task<IActionResult>> action)
    {
        if (WebhookPages.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            return await action(id);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await PrepareAsync(HttpContext.RequestAborted);
            return Page();
        }
    }

    private void Show(WebhookDto hook)
    {
        Id = hook.Id;
        Name = hook.Name;
        Address = hook.Url;
        IsActive = hook.IsActive;
        EventTypes = string.Join(',', hook.EventTypes);
        Revision = hook.Revision;
        Shown = hook.Name;
    }

    /// <summary>The field of the form a rule names (the address is <c>Address</c> here: <c>Url</c> is the page's own helper).</summary>
    private static string? FieldOf(string? field) => field == nameof(WebhookInput.Url) ? nameof(Address) : field;

    private List<string> Types() =>
        [.. (EventTypes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private async Task PrepareAsync(CancellationToken ct)
    {
        Events = [.. catalog.Events.Select(e => e.Type).Distinct(StringComparer.Ordinal).Select(t => new Choice(t, t))];
        if (Id is { } id && Revision is not null)
        {
            Deliveries = (await webhooks.DeliveriesAsync(id, new PageQuery(1, DeliveriesShown), ct)).Items;
        }
    }
}
