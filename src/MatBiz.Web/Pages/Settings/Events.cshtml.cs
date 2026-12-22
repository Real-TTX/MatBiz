using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

using MatBiz.Web.Hosting;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The events of the company (<c>/Settings/Events</c>): the counters, the given-up events with "Deliver again", and the catalogue of the
/// modules that are on with the fields and a sample of every payload, which receivers of webhooks build against. Without a company 404,
/// without <see cref="KernelRights.EventsRead"/> 403.
/// </summary>
[RequireRight(KernelRights.EventsRead)]
public sealed class EventsModel(IBizHost host, EventLogService log, IEventCatalog catalog) : UiPageModel
{
    public EventSummaryDto Summary { get; private set; } = new(0, 0, 0);

    public PageResult<FailedEventDto> Failed { get; private set; } = new([], 0, 0, 1, PageQuery.DefaultPageSize);

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<EventContractDto> Events { get; private set; } = [];

    /// <summary>A sample payload of <paramref name="contract"/>.</summary>
    public static string Sample(EventContractDto contract) => EventCatalog.Sample(contract);

    /// <summary>The name of a module from the catalogue (<c>&lt;id&gt;.Module.Name</c>), else its id.</summary>
    public static string ModuleName(string moduleId) => TextCatalog.Find(moduleId + ".Module.Name", BizLanguages.Current) ?? moduleId;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse() is { } refused)
        {
            return refused;
        }

        await LoadAsync(ct);
        return Page();
    }

    /// <summary>Delivers a given-up event again.</summary>
    public async Task<IActionResult> OnPostRetryAsync(string? source, Guid eventId, CancellationToken ct)
    {
        if (Refuse() is { } refused)
        {
            return refused;
        }

        try
        {
            await log.RetryAsync(source ?? string.Empty, eventId, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            FlashError(Text.T(ex.TextKey));
            return Redirect("/Settings/Events");
        }

        Flash(Text.T("events.Failed.Retried"));
        return Redirect("/Settings/Events");
    }

    private IActionResult? Refuse()
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return NotFound();
        }

        return actor.Has(KernelRights.EventsRead) ? null : StatusCode(StatusCodes.Status403Forbidden);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Summary = await log.SummaryAsync(ct);
        Failed = await log.FailedAsync(new PageQuery(ListQuery.Page(Request)), ct);
        Pager = new PagerModel { Page = Failed.Page, PageSize = Failed.PageSize, Total = Failed.Matching, Url = p => "/Settings/Events?page=" + p };
        Events = catalog.Describe();
    }
}
