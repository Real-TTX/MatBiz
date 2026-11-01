using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Modules.Channels.Services;

/// <summary>What a channel with an API can do. The adapters read their settings in the active tenant.</summary>
public interface IChannelAdapter
{
    ChannelKind Channel { get; }

    /// <summary>Whether the settings of the channel are complete; when not, <see cref="Missing"/> says what is missing.</summary>
    bool IsConfigured { get; }

    string? Missing { get; }

    /// <summary>Puts an offer online, or brings an online offer (with <c>Listing.ExternalId</c>) up to date.</summary>
    Task<PublishResult> PublishAsync(Listing listing, AdText ad, CancellationToken ct);

    /// <summary>Takes an offer offline: null when done, else the reason it failed.</summary>
    Task<string?> EndAsync(Listing listing, CancellationToken ct);

    /// <summary>The orders since a moment (in UTC).</summary>
    Task<IReadOnlyList<ExternalOrder>> FetchOrdersAsync(DateTime sinceUtc, CancellationToken ct);
}

public sealed record PublishResult(string? ExternalId, string? Url, string? Error)
{
    /// <summary>What the channel has of the pictures now (kept with the offer, see <c>Listing.SyncedImages</c>).</summary>
    public string? SyncedImages { get; init; }

    public static PublishResult Failed(string error) => new(null, null, error);
}

/// <summary>
/// The background work of the API channels (Shopify, eBay), every two minutes: put queued offers online, update changed ones, end the ones that are to
/// end, and every ten minutes fetch the orders. It works tenant by tenant, as an actor of the platform; a channel that is not set up is left alone and
/// the offer says why.
/// </summary>
public sealed class ChannelWorker(IServiceScopeFactory scopes, ILogger<ChannelWorker> logger, TimeProvider clock) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan OrderInterval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the host finish its start (migrations) first.
        await Task.Delay(TimeSpan.FromSeconds(30), clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Die Vertriebskanäle konnten nicht abgeglichen werden.");
            }

            await Task.Delay(Interval, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>One pass over all tenants with work on an API channel.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        List<long> tenants;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChannelsDbContext>();
            tenants = await db.Listing.IgnoreQueryFilters().Where(l => l.UpdateState != Sdk.Data.UpdateState.Deleted
                    && (l.Channel == ChannelKind.Shopify || l.Channel == ChannelKind.Ebay))
                .Select(l => l.TenantId).Distinct().ToListAsync(ct);
        }

        foreach (var tenant in tenants)
        {
            await RunTenantAsync(tenant, ct);
        }
    }

    public async Task RunTenantAsync(long tenantId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var platform = scope.ServiceProvider.GetRequiredService<IPlatformContext>();
        using var actor = platform.RunAs(null, tenantId, "Vertriebskanäle");
        if (scope.ServiceProvider.GetService<IModuleStatus>() is { } status && !status.IsEnabled(ChannelsModule.ModuleId))
        {
            return;
        }

        var channels = scope.ServiceProvider.GetRequiredService<ChannelService>();
        foreach (var adapter in scope.ServiceProvider.GetServices<IChannelAdapter>())
        {
            if (!channels.IsEnabled(adapter.Channel))
            {
                continue;
            }

            await SyncChannelAsync(scope.ServiceProvider, adapter, ct);
        }
    }

    private async Task SyncChannelAsync(IServiceProvider services, IChannelAdapter adapter, CancellationToken ct)
    {
        var db = services.GetRequiredService<ChannelsDbContext>();
        var channels = services.GetRequiredService<ChannelService>();
        var work = await db.Listing.AsNoTracking().Where(l => l.Channel == adapter.Channel
                && (l.Status == ListingStatus.Queued || l.Status == ListingStatus.Ending || (l.Status == ListingStatus.Active && l.NeedsUpdate)))
            .OrderBy(l => l.UpdateDate).Take(50).ToListAsync(ct);
        if (!adapter.IsConfigured)
        {
            foreach (var listing in work.Where(l => l.LastError != adapter.Missing))
            {
                await channels.MarkFailedAsync(listing.Id, adapter.Missing ?? "Der Kanal ist nicht eingerichtet.", ct);
            }

            return;
        }

        foreach (var listing in work)
        {
            try
            {
                if (listing.Status == ListingStatus.Ending)
                {
                    var error = listing.ExternalId is null ? null : await adapter.EndAsync(listing, ct);
                    if (error is null)
                    {
                        await channels.MarkEndedAsync(listing.Id, ct);
                    }
                    else
                    {
                        await channels.MarkFailedAsync(listing.Id, error, ct);
                    }

                    continue;
                }

                // An article that was just made may not be known here yet (its event follows): the offer waits; a deleted one ends by its event.
                var product = await channels.ProductAsync(listing.ProductId, ct);
                if (product is null)
                {
                    continue;
                }

                var ad = await channels.ComposeAsync(product, listing.Channel, listing, ct);
                var result = await adapter.PublishAsync(listing, ad, ct);
                if (result.Error is not null)
                {
                    // An id the channel already gave (an eBay offer that could not be published yet) is kept: the next try reuses it.
                    await channels.MarkFailedAsync(listing.Id, result.Error, ct, result.ExternalId);
                }
                else if (listing.Status == ListingStatus.Active)
                {
                    await channels.MarkUpdatedAsync(listing.Id, ct, result.SyncedImages);
                }
                else
                {
                    await channels.MarkPublishedAsync(listing.Id, result.ExternalId, result.Url, ct, result.SyncedImages);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
            {
                logger.LogWarning(ex, "Angebot {Listing} auf {Channel}: Fehler beim Abgleich.", listing.Id, adapter.Channel);
                await channels.MarkFailedAsync(listing.Id, $"{ChannelLabels.Of(adapter.Channel)} ist nicht erreichbar oder antwortet unerwartet: {ex.Message}", ct);
            }
        }

        await FetchOrdersAsync(services, adapter, ct);
    }

    private async Task FetchOrdersAsync(IServiceProvider services, IChannelAdapter adapter, CancellationToken ct)
    {
        var db = services.GetRequiredService<ChannelsDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var sync = await db.ChannelSync.FirstOrDefaultAsync(s => s.Channel == adapter.Channel, ct);
        if (sync is null)
        {
            sync = new ChannelSync { TenantId = db.CurrentTenantId, Channel = adapter.Channel };
            db.ChannelSync.Add(sync);
        }
        else if (sync.OrdersFetchedDate is { } last && now - last < OrderInterval)
        {
            return;
        }

        // The first time: the last week; afterwards with an overlap (an order is taken once).
        var since = (sync.OrdersFetchedDate ?? now.AddDays(-7)).AddHours(-1);
        try
        {
            var orders = await adapter.FetchOrdersAsync(since, ct);
            var importer = services.GetRequiredService<ChannelOrders>();
            foreach (var order in orders)
            {
                await importer.ImportAsync(adapter.Channel, order, ct);
            }

            sync.OrdersFetchedDate = now;
            sync.LastError = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Bestellungen von {Channel}: Fehler beim Abholen.", adapter.Channel);
            sync.LastError = ChannelService.Cut(ex.Message, 1000);
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>The tile of the dashboard: how many offers are online, and how many wait for a person (to put online or to end on a channel without API).</summary>
public sealed class ChannelsTile(ChannelsDbContext db) : IDashboardTile
{
    public string? Permission => ChannelsModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var online = await db.Listing.CountAsync(l => l.Status == ListingStatus.Active, ct);
        var waiting = await db.Listing.CountAsync(l => (l.Status == ListingStatus.Queued || l.Status == ListingStatus.Ending || l.Status == ListingStatus.Failed
            || (l.Status == ListingStatus.Active && l.NeedsUpdate)), ct);
        return new DashboardTileValue("Online auf Kanälen", online.ToString(System.Globalization.CultureInfo.InvariantCulture),
            waiting == 0 ? "nichts zu tun" : $"{waiting} warten auf Abgleich", "share", "/channels", waiting == 0 ? null : "warn");
    }
}
