using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Service.Business;

/// <summary>
/// The installations of the company (E-09) for pages and API alike: the list, what is due, making, changing and deleting, and planning a maintenance. An installation has one
/// open maintenance at most, whoever plans how often: whoever plans holds its row, and the database takes no second one.
/// </summary>
public sealed class AssetService
{
    private readonly ServiceScope _scope;
    private readonly ILogger<AssetService> _logger;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal AssetService(ServiceScope scope, ILogger<AssetService> logger)
    {
        _scope = scope;
        _logger = logger;
    }

    private ServiceDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a customer.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        var language = _scope.Actor.Language;
        var (contact, name) = await ServiceOrderService.NamedContactAsync(_scope, request, AssetList.ContactFilter, ct);
        return ServiceFilters.Named((await SpecAsync(null, ct)).Describe(language), language, (AssetList.ContactFilter, "service.Filter.Contact", contact, name));
    }

    /// <summary>One page of the installations.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<AssetDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ServiceModule.Read);
        var page = await ListRunner.RunAsync(Db.Asset.AsNoTracking(), request, await SpecAsync(request, ct), a => a, ct);
        return new PageResult<AssetDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    private async Task<ListSpec<Asset>> SpecAsync(ListRequest? request, CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return AssetList.Spec(Db, request, default, default);
        }

        return AssetList.Spec(Db, request, await _scope.TodayAsync(ct), await _scope.DueUntilAsync(ct))
            .WithCustomFields(ServiceNames.AssetRecord, a => a.CustomValues, await _scope.Fields.FiltersAsync(ServiceNames.AssetRecord, ct));
    }

    /// <summary>An installation with its custom fields; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<AssetDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        return await Db.Asset.AsNoTracking().FirstOrDefaultAsync(a => a.AppId == id, ct) is { } asset
            ? (await ToDtosAsync([asset], ct))[0] with { CustomFields = CustomFieldJson.Element(asset.CustomValues) }
            : null;
    }

    /// <summary>Every installation whose maintenance is due (within the days of the setting), the most pressing first.</summary>
    /// <param name="unplanned">Only those no maintenance is open for.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<AssetDto>> DueAsync(bool unplanned = false, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        var due = AssetList.IsDue(Db.Asset.AsNoTracking(), await _scope.DueUntilAsync(ct));
        return await ToDtosAsync(await (unplanned ? AssetList.WithoutOpen(Db, due) : due).OrderBy(a => a.NextMaintenance).ThenBy(a => a.Id).ToListAsync(ct), ct);
    }

    /// <summary>How many installations <paramref name="contact"/> has that are looked after.</summary>
    internal Task<int> CountAsync(Guid contact, CancellationToken ct) => Db.Asset.CountAsync(a => a.ContactId == contact && a.IsActive, ct);

    private async Task<List<AssetDto>> ToDtosAsync(IReadOnlyList<Asset> assets, CancellationToken ct)
    {
        var (today, until) = (await _scope.TodayAsync(ct), await _scope.DueUntilAsync(ct));
        var ids = assets.Select(a => (long?)a.Id).ToList();
        var open = (await ServiceScope.Open(Db.ServiceOrder.AsNoTracking()).Where(o => o.Kind == ServiceOrderKind.Maintenance && ids.Contains(o.AssetId))
            .Select(o => new { Asset = o.AssetId!.Value, o.AppId, o.Number }).ToListAsync(ct)).ToDictionary(o => o.Asset);
        return
        [
            .. assets.Select(a => new AssetDto
            {
                Id = a.AppId,
                Revision = a.Revision,
                Number = a.Number,
                Name = a.Name,
                SerialNumber = a.SerialNumber,
                ContactId = a.ContactId,
                ContactName = a.ContactName,
                Location = a.Location,
                InstalledOn = a.InstalledOn,
                IntervalMonths = a.IntervalMonths,
                LastMaintenance = a.LastMaintenance,
                NextMaintenance = a.NextMaintenance,
                IsDue = a.IsActive && a.NextMaintenance <= until,
                IsOverdue = a.IsActive && a.NextMaintenance < today,
                IsActive = a.IsActive,
                Notes = a.Notes,
                OpenMaintenanceId = open.GetValueOrDefault(a.Id)?.AppId,
                OpenMaintenanceNumber = open.GetValueOrDefault(a.Id)?.Number,
                Created = a.CreateDate,
                Updated = a.UpdateDate,
            }),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>
    /// Makes an installation with the next number, or changes the one with <paramref name="id"/>. When it gets another customer, its maintenance goes with it as long as nobody began it;
    /// one in progress stays with the customer before, and so does all that is done.
    /// </summary>
    /// <param name="input">What makes it.</param>
    /// <param name="id">The installation; null for a new one.</param>
    /// <param name="custom">The custom fields of a form (key to texts); null takes <see cref="AssetInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>out_of_range</c>, <c>interval_required</c>, <c>in_future</c>, <c>contact_not_found</c>,
    /// <c>id_taken</c>; custom fields: <see cref="ServiceFieldsException"/>.
    /// </exception>
    public async Task<AssetDto> SaveAsync(AssetInput input, Guid? id = null, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ServiceModule.Read, ServiceModule.Assets);
        while (true)
        {
            if (await TrySaveAsync(input, id, custom, ct) is { } saved)
            {
                return await FindAsync(saved, ct) ?? throw ServiceScope.NotFound();
            }
        }
    }

    /// <summary>Saves it; null when a maintenance was planned or ended meanwhile, so it is read once more.</summary>
    private async Task<Guid?> TrySaveAsync(AssetInput input, Guid? id, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            Asset asset;
            ServiceOrder? maintenance = null;
            if (id is { } known)
            {
                asset = await Db.Asset.FirstOrDefaultAsync(a => a.AppId == known, ct) ?? throw ServiceScope.NotFound();

                // everybody takes the order before the installation, and once both are held nobody plans or ends one
                maintenance = await ServiceScope.OpenMaintenanceAsync(Db, asset.Id, null, ct);
                if (maintenance is not null && !await Db.LockAsync(maintenance, ct))
                {
                    return null;
                }

                if (!await Db.LockAsync(asset, ct))
                {
                    throw ServiceScope.NotFound();
                }

                if (await ServiceScope.Open(Db.ServiceOrder.AsNoTracking()).Where(o => o.AssetId == asset.Id && o.Kind == ServiceOrderKind.Maintenance).Select(o => (long?)o.Id).FirstOrDefaultAsync(ct) != maintenance?.Id)
                {
                    return null;
                }

                Db.ExpectRevision(asset, input.Revision);
            }
            else
            {
                asset = new Asset { AppId = ServiceScope.NewId(input.Id) };
                if (await Db.Asset.AnyAsync(a => a.AppId == asset.AppId, ct))
                {
                    throw ServiceScope.Taken();
                }
            }

            var before = asset.ContactId;
            await ApplyAsync(asset, input, custom, ct);
            if (id is null)
            {
                asset.Number = await _scope.Numbers.NextAsync(Db, ServiceModule.AssetRange, await _scope.TodayAsync(ct), ct);
                Db.Add(asset);
            }

            // one with a customer of its own (a landlord who pays) keeps it
            if (asset.ContactId != before && maintenance is { Status: ServiceOrderStatus.New or ServiceOrderStatus.Scheduled } && maintenance.ContactId == before)
            {
                (maintenance.ContactId, maintenance.ContactName) = (asset.ContactId, asset.ContactName);
                var items = await Db.ServiceOrderItem.AsNoTracking().Where(i => i.OrderId == maintenance.Id).OrderBy(i => i.WorkDate).ThenBy(i => i.Id).ToListAsync(ct);
                Db.Publish(ServiceEvents.Updated, 1, await _scope.EventAsync(maintenance, asset.AppId, items, ct));
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return asset.AppId;
        }
    }

    private async Task ApplyAsync(Asset asset, AssetInput input, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        var name = ServiceScope.Clean(input.Name, Asset.NameLength, nameof(input.Name)) ?? throw ServiceScope.At(nameof(input.Name), "required", "service.Error.NameRequired");
        var serial = ServiceScope.Clean(input.SerialNumber, Asset.SerialLength, nameof(input.SerialNumber));
        var location = ServiceScope.Clean(input.Location, Asset.LocationLength, nameof(input.Location));
        var notes = ServiceScope.Clean(input.Notes, Asset.TextLength, nameof(input.Notes));
        if (!ServiceRules.IsInterval(input.IntervalMonths))
        {
            throw ServiceScope.At(nameof(input.IntervalMonths), "out_of_range", "service.Error.Interval", ServiceRules.MaxInterval);
        }

        var today = await _scope.TodayAsync(ct);
        if (input.LastMaintenance > today)
        {
            throw ServiceScope.At(nameof(input.LastMaintenance), "in_future", "service.Error.LastInFuture");
        }

        // a day that was only sent back does not hold up a new interval or another day to count from; one that was changed counts
        // another day of installation moves only the day that was calculated from it, never one a person chose
        var sameStart = (input.LastMaintenance ?? input.InstalledOn) == (asset.LastMaintenance ?? asset.InstalledOn)
            || (input.LastMaintenance == asset.LastMaintenance && asset.NextMaintenance != ServiceRules.NextAfter(asset.InstalledOn, asset.IntervalMonths));
        var chosen = input.NextMaintenance is { } day && (day != asset.NextMaintenance || (input.IntervalMonths == asset.IntervalMonths && sameStart)) ? input.NextMaintenance : null;
        if (chosen is not null && input.IntervalMonths is null)
        {
            throw ServiceScope.At(nameof(input.IntervalMonths), "interval_required", "service.Error.IntervalRequired");
        }

        var (contact, contactName) = await _scope.ContactAsync(input.ContactId, asset.ContactId, asset.ContactName, ct);
        var values = await _scope.CustomAsync(ServiceNames.AssetRecord, custom, input.CustomFields, asset.CustomValues, ct);

        asset.Name = name;
        asset.SerialNumber = serial;
        (asset.ContactId, asset.ContactName) = (contact, contactName);
        asset.Location = location;
        asset.InstalledOn = input.InstalledOn;
        asset.IntervalMonths = input.IntervalMonths;
        asset.LastMaintenance = input.LastMaintenance;
        asset.NextMaintenance = input.IntervalMonths is null ? null : chosen ?? ServiceRules.NextAfter(input.LastMaintenance ?? input.InstalledOn ?? today, input.IntervalMonths);
        asset.IsActive = input.IsActive;
        asset.Notes = notes;
        asset.CustomValues = values;
    }

    /// <summary>Deletes an installation nobody made an order for; one with orders is switched off instead.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>asset_has_orders</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Assets);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var asset = await Db.Asset.FirstOrDefaultAsync(a => a.AppId == id, ct) is { } found && await Db.LockAsync(found, ct) ? found : throw ServiceScope.NotFound();
        Db.ExpectRevision(asset, revision);
        if (await Db.ServiceOrder.AnyAsync(o => o.AssetId == asset.Id, ct))
        {
            throw new BizException("asset_has_orders", "service.Error.AssetHasOrders");
        }

        asset.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- maintenance

    /// <summary>Makes the order for the next maintenance of an installation: on its day, or without one when that has passed.</summary>
    /// <returns>The order.</returns>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>asset_inactive</c>, <c>maintenance_open</c> (the order is named in the message).</exception>
    public async Task<Guid> PlanMaintenanceAsync(Guid assetId, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Write);
        return await PlanAsync(assetId, null, ct) ?? throw ServiceScope.NotFound();
    }

    /// <summary>Makes it; with <paramref name="until"/> only when the maintenance is due until then, nobody planned for its day before and none is open: null when it was not needed.</summary>
    private async Task<Guid?> PlanAsync(Guid assetId, DateOnly? until, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        if (await Db.Asset.FirstOrDefaultAsync(a => a.AppId == assetId, ct) is not { } asset || !await Db.LockAsync(asset, ct))
        {
            return null;
        }

        var open = await ServiceScope.OpenMaintenanceAsync(Db, asset.Id, null, ct);
        if (until is { } limit)
        {
            if (open is not null || !asset.IsActive || asset.NextMaintenance is not { } next || next > limit || asset.PlannedFor == next)
            {
                return null;
            }
        }
        else if (!asset.IsActive)
        {
            throw new BizException("asset_inactive", "service.Error.AssetInactive");
        }
        else if (open is not null)
        {
            throw ServiceScope.MaintenanceOpen(open);
        }

        var today = await _scope.TodayAsync(ct);
        var day = asset.NextMaintenance >= today ? asset.NextMaintenance : null;
        var language = BizLanguages.Normalize((await _scope.CompanyAsync(ct)).Language);
        var title = Text.In(language, "service.Maintenance.Of", asset.Name);
        var order = new ServiceOrder
        {
            AppId = Guid.CreateVersion7(),
            Number = await _scope.Numbers.NextAsync(Db, ServiceModule.OrderRange, today, ct),
            Title = title.Length <= ServiceOrder.TitleLength ? title : title[..ServiceOrder.TitleLength],
            Kind = ServiceOrderKind.Maintenance,
            Status = day is null ? ServiceOrderStatus.New : ServiceOrderStatus.Scheduled,
            ScheduledDate = day,
            Asset = asset,
            ContactId = asset.ContactId,
            ContactName = asset.ContactName,
        };
        asset.PlannedFor = asset.NextMaintenance;
        Db.Add(order);
        Db.Publish(ServiceEvents.Created, 1, await _scope.EventAsync(order, asset.AppId, [], ct));
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return order.AppId;
    }

    /// <summary>
    /// Plans every maintenance that is due when the company wants that (<see cref="ServiceModule.AutoPlanKey"/>), as the system of the company. A day is planned once: an order
    /// somebody gave up or deleted does not come back. One that fails is tried again the next time and stops none of the others.
    /// </summary>
    /// <returns>How many orders it made.</returns>
    internal async Task<int> PlanDueAsync(CancellationToken ct)
    {
        if (!_scope.AutoPlan)
        {
            return 0;
        }

        var until = await _scope.DueUntilAsync(ct);
        var due = await AssetList.WithoutOpen(Db, AssetList.IsDue(Db.Asset.AsNoTracking(), until)).Where(a => a.PlannedFor == null || a.PlannedFor != a.NextMaintenance)
            .OrderBy(a => a.NextMaintenance).ThenBy(a => a.Id).Select(a => a.AppId).ToListAsync(ct);
        var made = 0;
        foreach (var asset in due)
        {
            try
            {
                made += await PlanAsync(asset, until, ct) is null ? 0 : 1;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "The maintenance of the installation {Asset} could not be planned; it is tried again in an hour.", asset);
            }
        }

        return made;
    }
}
