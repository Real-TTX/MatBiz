using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Events;

/// <summary>
/// The state of the delivery in the actor's company (the page "Events"): what waits, what was given up, which webhook deliveries failed, and
/// "deliver again" for a given-up event. Needs <see cref="KernelRights.EventsRead"/> and a company.
/// </summary>
public sealed class EventLogService
{
    private readonly IBizHost _host;
    private readonly IEventTopology _topology;
    private readonly IServiceProvider _services;

    public EventLogService(IBizHost host, IEventTopology topology, IServiceProvider services)
    {
        _host = host;
        _topology = topology;
        _services = services;
    }

    /// <summary>The counters of the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<EventSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        var company = Require();
        int pending = 0, givenUp = 0;
        foreach (var outbox in _topology.Outboxes)
        {
            var rows = Outbox(outbox).AsNoTracking().Where(m => m.CompanyId == company);
            pending += await rows.CountAsync(m => m.ProcessedDate == null, ct);
            givenUp += await rows.CountAsync(m => m.ProcessedDate != null && m.LastError != null, ct);
        }

        var failed = await _services.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().CountAsync(d => d.State == DeliveryState.Failed, ct);
        return new EventSummaryDto(pending, givenUp, failed);
    }

    /// <summary>The given-up events of the company, newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<FailedEventDto>> FailedAsync(PageQuery? query = null, CancellationToken ct = default)
    {
        var company = Require();
        var page = (query ?? new PageQuery()).Normalized();
        var take = page.Skip + page.PageSize;
        var total = 0;
        var items = new List<FailedEventDto>();
        foreach (var outbox in _topology.Outboxes)
        {
            var rows = Outbox(outbox).AsNoTracking().Where(m => m.CompanyId == company && m.ProcessedDate != null && m.LastError != null);
            total += await rows.CountAsync(ct);
            var found = await rows.OrderByDescending(m => m.ProcessedDate).ThenByDescending(m => m.Id).Take(take).ToListAsync(ct);
            items.AddRange(found.Select(m => new FailedEventDto(
                outbox.Source,
                m.EventId,
                m.Type,
                m.Version,
                Utc(m.OccurredDate),
                m.Attempts,
                m.LastError,
                m.ProcessedDate is { } at ? Utc(at) : null)));
        }

        var shown = items.OrderByDescending(i => i.GivenUpUtc).ThenByDescending(i => i.EventId).Skip(page.Skip).Take(page.PageSize).ToList();
        return new PageResult<FailedEventDto>(shown, total, total, page.Page, page.PageSize);
    }

    /// <summary>Makes a given-up event of the company due again, with all its attempts; handlers that had it already do not get it again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c> (no given-up event with this id in this outbox).</exception>
    public async Task RetryAsync(string source, Guid eventId, CancellationToken ct = default)
    {
        var company = Require();
        var outbox = _topology.Outboxes.FirstOrDefault(o => string.Equals(o.Source, source, StringComparison.Ordinal)) ?? throw NotFound();
        var db = (BizDbContext)_services.GetRequiredService(outbox.ContextType);
        var message = await db.OutboxMessage
            .FirstOrDefaultAsync(m => m.EventId == eventId && m.CompanyId == company && m.ProcessedDate != null && m.LastError != null, ct)
            ?? throw NotFound();
        message.ProcessedDate = null;
        message.NextAttemptDate = null;
        message.Attempts = 0;
        await db.SaveChangesAsync(ct);
    }

    private long Require()
    {
        var actor = _host.Actor;
        var company = actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        return actor.Has(KernelRights.EventsRead) ? company : throw new BizException("forbidden", "events.Error.Forbidden");
    }

    private DbSet<OutboxMessage> Outbox(OutboxDefinition outbox) => ((BizDbContext)_services.GetRequiredService(outbox.ContextType)).OutboxMessage;

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static BizException NotFound() => new("not_found", "events.Error.EventNotFound");
}
