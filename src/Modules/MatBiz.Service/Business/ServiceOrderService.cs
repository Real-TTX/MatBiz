using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Service;
using MatBiz.Domain;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Service.Business;

/// <summary>
/// The service orders of the company (E-09) for pages and API alike: the list, one order with its hours and material, making, changing and deleting, its state, and booking on
/// it. Whoever changes an order holds its row, so two people never decide on what the other one is changing. Billing is <see cref="ServiceBillingService"/>.
/// </summary>
public sealed class ServiceOrderService
{
    /// <summary>The most hours and material of an order.</summary>
    public const int MaxItems = 500;

    private readonly ServiceScope _scope;
    private readonly ServiceStock _stock;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal ServiceOrderService(ServiceScope scope, ServiceStock stock)
    {
        _scope = scope;
        _stock = stock;
    }

    private ServiceDbContext Db => _scope.Db;

    /// <summary>The price of an hour from the settings; null when nobody set one.</summary>
    public decimal? HourlyRate => _scope.HourlyRate;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a customer and an installation.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        var language = _scope.Actor.Language;
        var (contact, name) = await NamedContactAsync(_scope, request, OrderList.ContactFilter, ct);
        var asset = Guid.TryParse(request?.Filters.GetValueOrDefault(OrderList.AssetFilter), out var id) && _scope.Actor.Has(ServiceModule.Read)
            ? await Db.Asset.AsNoTracking().Where(a => a.AppId == id).Select(a => a.Number + " \u00b7 " + a.Name).FirstOrDefaultAsync(ct)
            : null;

        // somebody who is no member any more comes with the request, a customer and an installation are named here
        var free = request is null ? null : request with { Filters = request.Filters.Where(f => f.Key == OrderList.TechnicianFilter).ToDictionary(f => f.Key, f => f.Value) };
        return ServiceFilters.Named(
            (await SpecAsync(free, ct)).Describe(language),
            language,
            (OrderList.ContactFilter, "service.Filter.Contact", contact, name),
            (OrderList.AssetFilter, "service.Filter.Asset", asset is null ? null : id, asset));
    }

    /// <summary>The customer a request names, when the one who acts may read it.</summary>
    internal static async Task<(Guid? Id, string? Name)> NamedContactAsync(ServiceScope scope, ListRequest? request, string filter, CancellationToken ct) =>
        Guid.TryParse(request?.Filters.GetValueOrDefault(filter), out var id) && scope.Actor.Has(ServiceScope.ReadContacts) && await scope.Contacts.FindAsync(id, ct) is { } found ? (id, found.Name) : (null, null);

    /// <summary>One page of the orders.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<ServiceOrderDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ServiceModule.Read);
        var page = await ListRunner.RunAsync(Db.ServiceOrder.AsNoTracking().Include(o => o.Asset), request, await SpecAsync(request, ct), o => o, ct);
        return new PageResult<ServiceOrderDto>(await ToDtosAsync(page.Items, full: false, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    private async Task<ListSpec<ServiceOrder>> SpecAsync(ListRequest? request, CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return OrderList.Spec(Db, request, [], null, default, _scope.Actor.Language);
        }

        var persons = await _scope.People.MembersAsync(ct);
        return OrderList.Spec(Db, request, [.. persons.Select(p => (p.PersonId, p.Name))], _scope.Actor.PersonId, await _scope.TodayAsync(ct), _scope.Actor.Language)
            .WithCustomFields(ServiceNames.OrderRecord, o => o.CustomValues, await _scope.Fields.FiltersAsync(ServiceNames.OrderRecord, ct));
    }

    /// <summary>An order with its hours, material and custom fields; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ServiceOrderDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        return await Db.ServiceOrder.AsNoTracking().Include(o => o.Asset).FirstOrDefaultAsync(o => o.AppId == id, ct) is { } order ? (await ToDtosAsync([order], full: true, ct))[0] : null;
    }

    /// <summary>The order that stands on <paramref name="invoice"/> (or its draft); null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ServiceOrderDto?> OfInvoiceAsync(Guid invoice, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        return await Db.ServiceOrder.AsNoTracking().Include(o => o.Asset).FirstOrDefaultAsync(o => o.InvoiceId == invoice, ct) is { } order ? (await ToDtosAsync([order], full: true, ct))[0] : null;
    }

    /// <summary>What there is to do.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ServiceSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        var (today, me) = (await _scope.TodayAsync(ct), _scope.Actor.PersonId);
        var open = await ServiceScope.Open(Db.ServiceOrder.AsNoTracking()).Select(o => new { o.TechnicianId, o.ScheduledDate }).ToListAsync(ct);
        var due = await AssetList.WithoutOpen(Db, AssetList.IsDue(Db.Asset.AsNoTracking(), await _scope.DueUntilAsync(ct))).Select(a => a.NextMaintenance).ToListAsync(ct);
        return new ServiceSummaryDto(
            open.Count,
            open.Count(o => me is not null && o.TechnicianId == me),
            open.Count(o => o.ScheduledDate < today),
            await Db.ServiceOrder.CountAsync(o => o.Status == ServiceOrderStatus.Done && Db.ServiceOrderItem.Any(i => i.OrderId == o.Id), ct),
            due.Count,
            due.Count(d => d < today));
    }

    /// <summary>How many open orders <paramref name="contact"/> has.</summary>
    internal Task<int> CountAsync(Guid contact, CancellationToken ct) => ServiceScope.Open(Db.ServiceOrder).CountAsync(o => o.ContactId == contact, ct);

    private async Task<List<ServiceOrderDto>> ToDtosAsync(IReadOnlyList<ServiceOrder> orders, bool full, CancellationToken ct)
    {
        var ids = orders.Select(o => o.Id).ToList();
        var items = (await Db.ServiceOrderItem.AsNoTracking().Where(i => ids.Contains(i.OrderId)).OrderBy(i => i.WorkDate).ThenBy(i => i.Id).ToListAsync(ct)).ToLookup(i => i.OrderId);
        var names = await _scope.NamesAsync(orders.Select(o => o.TechnicianId).Concat(full ? items.SelectMany(g => g).Select(i => i.PersonId) : []).OfType<long>(), ct);
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var today = await _scope.TodayAsync(ct);
        var invoices = _scope.Actor.Has(ServiceModule.ReadInvoices);
        var billed = new Dictionary<Guid, DocumentDto>();
        foreach (var id in full && invoices ? orders.Select(o => o.InvoiceId).OfType<Guid>() : [])
        {
            if (await _scope.Documents.GetAsync(id, ct) is { } invoice)
            {
                billed[id] = invoice;
            }
        }

        return
        [
            .. orders.Select(o =>
            {
                var own = items[o.Id].ToList();
                var invoice = o.InvoiceId is { } made ? billed.GetValueOrDefault(made) : null;
                return new ServiceOrderDto
                {
                    Id = o.AppId,
                    Revision = o.Revision,
                    Number = o.Number,
                    Title = o.Title,
                    Kind = o.Kind,
                    Priority = o.Priority,
                    Status = o.Status,
                    NextStatuses = ServiceRules.NextStatuses(o.Status),
                    ContactId = o.ContactId,
                    ContactName = o.ContactName,
                    AssetId = o.Asset?.AppId,
                    AssetNumber = o.Asset?.Number,
                    AssetName = o.Asset?.Name,
                    TechnicianId = o.TechnicianId,
                    TechnicianName = o.TechnicianId is { } technician ? names.GetValueOrDefault(technician) : null,
                    ScheduledDate = o.ScheduledDate,
                    IsLate = ServiceRules.IsOpen(o.Status) && o.ScheduledDate < today,
                    DoneDate = o.DoneDate,
                    SuggestedDoneDate = full && ServiceRules.IsOpen(o.Status) ? DoneDay(o, own, today) : null,
                    Description = full ? o.Description : null,
                    Resolution = full ? o.Resolution : null,
                    Hours = ServiceRules.Hours(own.Select(i => (i.Kind, i.Quantity))),
                    Amount = ServiceRules.Amount(own.Select(i => (i.Quantity, i.UnitPrice))),
                    MissingPrices = own.Count(i => i.UnitPrice is null),
                    Currency = currency,
                    ItemCount = own.Count,
                    InvoiceId = invoices ? o.InvoiceId : null,
                    InvoiceNumber = invoices ? o.InvoiceNumber : null,
                    InvoiceAmount = invoice?.Totals.Net,
                    InvoiceCurrency = invoice?.Currency,
                    Items = !full ? [] : [.. own.Select(i => new ServiceOrderItemDto
                    {
                        Id = i.AppId,
                        Revision = i.Revision,
                        Kind = i.Kind,
                        WorkDate = i.WorkDate,
                        Description = i.Description,
                        Quantity = i.Quantity,
                        Unit = i.Unit,
                        UnitPrice = i.UnitPrice,
                        Amount = ServiceRules.Amount(i.Quantity, i.UnitPrice),
                        ItemId = i.ItemId,
                        PersonId = i.PersonId,
                        PersonName = i.PersonId is { } person ? names.GetValueOrDefault(person) ?? i.PersonName : i.PersonName,
                    })],
                    CustomFields = full ? CustomFieldJson.Element(o.CustomValues) : null,
                    Created = o.CreateDate,
                    Updated = o.UpdateDate,
                };
            }),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>Makes an order with the next number, or changes the one with <paramref name="id"/>.</summary>
    /// <param name="input">What makes it.</param>
    /// <param name="id">The order; null for a new one.</param>
    /// <param name="custom">The custom fields of a form (key to texts); null takes <see cref="ServiceOrderInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>invalid</c>, <c>asset_required</c>, <c>asset_not_found</c>, <c>maintenance_open</c>,
    /// <c>contact_not_found</c>, <c>not_member</c>, <c>order_closed</c>, <c>order_done</c>, <c>resolution_required</c>, <c>id_taken</c>; custom fields: <see cref="ServiceFieldsException"/>.
    /// </exception>
    public async Task<ServiceOrderDto> SaveAsync(ServiceOrderInput input, Guid? id = null, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ServiceModule.Read, ServiceModule.Write);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            ServiceOrder order;
            if (id is { } known)
            {
                order = await ServiceScope.HoldAsync(Db, known, ct);
                Db.ExpectRevision(order, input.Revision);
                if (order.Status is ServiceOrderStatus.Billed or ServiceOrderStatus.Cancelled)
                {
                    throw Closed();
                }
            }
            else
            {
                order = new ServiceOrder { AppId = ServiceScope.NewId(input.Id) };
                if (await Db.ServiceOrder.AnyAsync(o => o.AppId == order.AppId, ct))
                {
                    throw ServiceScope.Taken();
                }
            }

            var asset = await ApplyAsync(order, input, custom, ct);
            if (id is null)
            {
                order.Number = await _scope.Numbers.NextAsync(Db, ServiceModule.OrderRange, await _scope.TodayAsync(ct), ct);
                Db.Add(order);
            }

            if (Db.ChangeTracker.HasChanges())
            {
                Db.Publish(id is null ? ServiceEvents.Created : ServiceEvents.Updated, 1, await _scope.EventAsync(order, asset, id is null ? [] : await ItemsAsync(order, ct), ct));
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            saved = order.AppId;
        }

        return await FindAsync(saved, ct) ?? throw ServiceScope.NotFound();
    }

    /// <summary>Checks everything, then puts it into <paramref name="order"/>.</summary>
    /// <returns>The installation of the order.</returns>
    private async Task<Guid?> ApplyAsync(ServiceOrder order, ServiceOrderInput input, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        var title = ServiceScope.Clean(input.Title, ServiceOrder.TitleLength, nameof(input.Title)) ?? throw ServiceScope.At(nameof(input.Title), "required", "service.Error.TitleRequired");
        var description = ServiceScope.Clean(input.Description, ServiceOrder.TextLength, nameof(input.Description));
        var resolution = ServiceScope.Clean(input.Resolution, ServiceOrder.TextLength, nameof(input.Resolution));
        if (!Enum.IsDefined(input.Kind))
        {
            throw ServiceScope.At(nameof(input.Kind), "invalid", "service.Error.Kind");
        }

        if (!Enum.IsDefined(input.Priority))
        {
            throw ServiceScope.At(nameof(input.Priority), "invalid", "service.Error.Priority");
        }

        var done = order.Status == ServiceOrderStatus.Done;
        if (done && resolution is null)
        {
            throw ServiceScope.At(nameof(input.Resolution), "resolution_required", "service.Error.ResolutionRequired");
        }

        var asset = await AssetAsync(order, input, ct);
        if (done && input.Kind != order.Kind)
        {
            // a maintenance that is done has moved the next one already
            throw ServiceScope.At(nameof(input.Kind), "order_done", "service.Error.OrderDone");
        }

        if (input.Kind == ServiceOrderKind.Maintenance && asset is null)
        {
            throw ServiceScope.At(nameof(input.AssetId), "asset_required", "service.Error.AssetRequired");
        }

        if (input.TechnicianId is { } technician && technician != order.TechnicianId && (await _scope.People.FindAsync([technician], ct)).Count == 0)
        {
            throw ServiceScope.At(nameof(input.TechnicianId), "not_member", "service.Error.NotMember");
        }

        // an order keeps its own customer, whoever has the installation by now; only one without a customer takes the one of the installation, and a maintenance that is moved to another one
        var moved = order.Id != 0 && input.Kind == ServiceOrderKind.Maintenance && asset is not null && asset.Id != order.AssetId && input.ContactId == order.ContactId;
        var wanted = done ? input.ContactId ?? order.ContactId : moved ? asset!.ContactId ?? input.ContactId : input.ContactId ?? asset?.ContactId;
        var (contact, contactName) = wanted is not null && wanted == asset?.ContactId
            ? (wanted, (await _scope.Contacts.FindAsync(wanted.Value, ct))?.Name ?? asset!.ContactName)
            : await _scope.ContactAsync(wanted, order.ContactId, order.ContactName, ct);
        var values = await _scope.CustomAsync(ServiceNames.OrderRecord, custom, input.CustomFields, order.CustomValues, ct);

        order.Title = title;
        order.Kind = input.Kind;
        order.Priority = input.Priority;
        (order.AssetId, order.Asset) = (asset?.Id, asset);
        (order.ContactId, order.ContactName) = (contact, contactName);
        order.TechnicianId = input.TechnicianId;
        order.ScheduledDate = input.ScheduledDate;
        order.Description = description;
        order.Resolution = resolution;
        order.CustomValues = values;

        // scheduled is what has a day and was not begun
        order.Status = order.Status switch
        {
            ServiceOrderStatus.New when order.ScheduledDate is not null => ServiceOrderStatus.Scheduled,
            ServiceOrderStatus.Scheduled when order.ScheduledDate is null => ServiceOrderStatus.New,
            var status => status,
        };
        return asset?.AppId;
    }

    /// <summary>The installation of <paramref name="input"/>; held when the order is a maintenance that is open, and then no other one is.</summary>
    private async Task<Asset?> AssetAsync(ServiceOrder order, ServiceOrderInput input, CancellationToken ct)
    {
        var asset = input.AssetId is { } id ? await Db.Asset.FirstOrDefaultAsync(a => a.AppId == id, ct) ?? throw ServiceScope.At(nameof(input.AssetId), "asset_not_found", "service.Error.AssetNotFound") : null;
        if (order.Status == ServiceOrderStatus.Done)
        {
            return asset?.Id == order.AssetId ? asset : throw ServiceScope.At(nameof(input.AssetId), "order_done", "service.Error.OrderDone");
        }

        if (asset is null)
        {
            return null;
        }

        // held also for other orders: the installation is not deleted while one is made for it
        if (!await Db.LockAsync(asset, ct))
        {
            throw ServiceScope.At(nameof(input.AssetId), "asset_not_found", "service.Error.AssetNotFound");
        }

        if (input.Kind == ServiceOrderKind.Maintenance)
        {
            if (await ServiceScope.OpenMaintenanceAsync(Db, asset.Id, order.Id == 0 ? null : order.Id, ct) is { } open)
            {
                throw ServiceScope.MaintenanceOpen(open);
            }

            asset.PlannedFor = asset.NextMaintenance;
        }

        return asset;
    }

    /// <summary>Deletes an order that is not done and has nothing on it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>order_done</c>, <c>order_has_items</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Write);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var order = await ServiceScope.HoldAsync(Db, id, ct);
        Db.ExpectRevision(order, revision);
        if (order.Status is ServiceOrderStatus.Done or ServiceOrderStatus.Billed)
        {
            throw new BizException("order_done", "service.Error.OrderDone");
        }

        if (await Db.ServiceOrderItem.AnyAsync(i => i.OrderId == order.Id, ct))
        {
            throw new BizException("order_has_items", "service.Error.OrderHasItems");
        }

        order.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- the state

    /// <summary>
    /// Moves an order to <paramref name="status"/>; one that stands there already stays as it is, but is refused when it is done and <paramref name="resolution"/> or
    /// <paramref name="doneDate"/> say something else: that would be lost. A maintenance that is done moves the next one of its installation, and gives the dates back when it is taken up again.
    /// </summary>
    /// <param name="id">The order.</param>
    /// <param name="status">The state it gets.</param>
    /// <param name="resolution">What was done; needed for done unless the order has it.</param>
    /// <param name="revision">The revision the caller saw; null does not check.</param>
    /// <param name="doneDate">The day the work was done; null takes the suggested one (<see cref="ServiceOrderDto.SuggestedDoneDate"/>).</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>status_not_allowed</c>, <c>date_required</c>, <c>resolution_required</c>, <c>too_long</c>, <c>maintenance_open</c>,
    /// <c>day</c>, <c>order_done</c>.
    /// </exception>
    public async Task<ServiceOrderDto> SetStatusAsync(
        Guid id, ServiceOrderStatus status, string? resolution = null, long? revision = null, DateOnly? doneDate = null, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var order = await ServiceScope.HoldAsync(Db, id, ct);
            var said = status == ServiceOrderStatus.Done ? ServiceScope.Clean(resolution, ServiceOrder.TextLength, nameof(ServiceStatusInput.Resolution)) : null;
            if (order.Status == status)
            {
                // somebody else was first: what this one wrote is not in the order, so it does not hear that all is well
                if (status == ServiceOrderStatus.Done && ((said is not null && !ServiceScope.SameText(said, order.Resolution)) || (doneDate is { } other && other != order.DoneDate)))
                {
                    Db.ExpectRevision(order, revision);
                    throw ServiceScope.At(nameof(ServiceStatusInput.Resolution), "order_done", "service.Error.DoneBefore");
                }
            }
            else
            {
                Db.ExpectRevision(order, revision);
                if (!ServiceRules.CanFollow(order.Status, status))
                {
                    throw ServiceScope.At(nameof(ServiceStatusInput.Status), "status_not_allowed", "service.Error.StatusNotAllowed");
                }

                var items = await ItemsAsync(order, ct);
                var asset = order.AssetId is { } key ? await ServiceScope.HoldAssetAsync(Db, key, ct) : null;
                switch (status)
                {
                    case ServiceOrderStatus.Scheduled when order.ScheduledDate is null:
                        throw ServiceScope.At(nameof(order.ScheduledDate), "date_required", "service.Error.DateRequired");
                    case ServiceOrderStatus.Done:
                        order.Resolution = said ?? order.Resolution ?? throw ServiceScope.At(nameof(ServiceStatusInput.Resolution), "resolution_required", "service.Error.ResolutionRequired");
                        await FinishAsync(order, asset, items, doneDate, ct);
                        break;
                    case ServiceOrderStatus.InProgress when order.Status == ServiceOrderStatus.Done:
                        await TakeUpAsync(order, asset, ct);
                        break;
                }

                order.Status = status;
                Db.Publish(status == ServiceOrderStatus.Done ? ServiceEvents.Completed : ServiceEvents.Updated, 1, await _scope.EventAsync(order, asset?.AppId, items, ct));
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await AfterAsync(id, ct);
    }

    private static DateOnly DoneDay(ServiceOrder order, List<ServiceOrderItem> items, DateOnly today) =>
        ServiceRules.DoneDay(order.DoneBefore, ServiceRules.LastWork([.. items.Select(i => (i.Kind, i.WorkDate))], order.ScheduledDate), today);

    private async Task FinishAsync(ServiceOrder order, Asset? asset, List<ServiceOrderItem> items, DateOnly? wanted, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var day = wanted ?? DoneDay(order, items, today);
        if (!ServiceRules.IsDoneDay(day, today))
        {
            throw ServiceScope.At(nameof(ServiceStatusInput.DoneDate), "day", "service.Error.DoneDay");
        }

        (order.DoneDate, order.DoneBefore) = (day, null);
        if (order.Kind == ServiceOrderKind.Maintenance && asset is not null)
        {
            (order.AssetLastBefore, order.AssetNextBefore) = (asset.LastMaintenance, asset.NextMaintenance);

            // one that is entered late does not turn the installation back behind a later maintenance
            if (asset.LastMaintenance is null || day >= asset.LastMaintenance)
            {
                (asset.LastMaintenance, asset.NextMaintenance) = (day, ServiceRules.NextAfter(day, asset.IntervalMonths));
            }

            order.AssetNextSet = asset.NextMaintenance;

            // an order that is done is no plan for the day that comes: the job plans that one
            if (asset.PlannedFor == asset.NextMaintenance)
            {
                asset.PlannedFor = null;
            }
        }

        if (items.Any(i => i.ItemId is not null))
        {
            // goods that left before and wait to come back leave again, also when the stock is off just now: they were counted
            var follows = _scope.Stock.Available
                || await Db.OrderCompletion.AnyAsync(c => c.OrderAppId == order.AppId && c.BooksStock && c.ReopenedDate != null && c.ReversalBookedDate == null, ct);
            Db.Add(new OrderCompletion { AppId = Guid.CreateVersion7(), OrderAppId = order.AppId, OrderNumber = order.Number, DoneDate = today, BooksStock = follows });
        }
    }

    private async Task TakeUpAsync(ServiceOrder order, Asset? asset, CancellationToken ct)
    {
        if (order.Kind == ServiceOrderKind.Maintenance && asset is not null)
        {
            if (await ServiceScope.OpenMaintenanceAsync(Db, asset.Id, order.Id, ct) is { } open)
            {
                throw ServiceScope.MaintenanceOpen(open);
            }

            // whoever changed the dates since meant it
            if (asset.LastMaintenance == order.DoneDate && asset.NextMaintenance == order.AssetNextSet)
            {
                (asset.LastMaintenance, asset.NextMaintenance) = (order.AssetLastBefore, order.AssetNextBefore);
            }

            // this order is the plan for that day again; the next one counts as not planned, also when the job had planned it and somebody gave that up
            asset.PlannedFor = asset.NextMaintenance;
        }

        order.DoneBefore = order.DoneDate;
        (order.DoneDate, order.AssetLastBefore, order.AssetNextBefore, order.AssetNextSet) = (null, null, null, null);
        var today = await _scope.TodayAsync(ct);
        foreach (var completion in await Db.OrderCompletion.Where(c => c.OrderAppId == order.AppId && c.ReopenedDate == null).ToListAsync(ct))
        {
            completion.ReopenedDate = today;
        }
    }

    // ------------------------------------------------------------------------------------------------------------- hours and material

    /// <summary>Books hours or material on an open order; an item with an id the order has already is not booked again.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>order_closed</c>, <c>hours</c>, <c>quantity</c>, <c>price</c>, <c>day</c>, <c>required</c>, <c>too_long</c>, <c>item_not_found</c>,
    /// <c>not_member</c>, <c>used_item</c>, <c>too_many</c>, <c>id_taken</c>.
    /// </exception>
    public Task<ServiceOrderDto> AddItemAsync(Guid orderId, ServiceOrderItemInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithItemsAsync(orderId, async (order, items) =>
        {
            if (input.Id is { } chosen && chosen != Guid.Empty)
            {
                if (items.Any(i => i.AppId == chosen))
                {
                    return false;
                }

                if (await Db.ServiceOrderItem.AnyAsync(i => i.AppId == chosen, ct))
                {
                    throw ServiceScope.Taken();
                }
            }

            if (!ServiceRules.IsOpen(order.Status))
            {
                throw Closed();
            }

            if (items.Count >= MaxItems)
            {
                throw new BizException("too_many", "service.Error.TooManyItems", MaxItems);
            }

            var item = new ServiceOrderItem { AppId = ServiceScope.NewId(input.Id), Order = order, Kind = input.Kind };
            await ApplyAsync(order, item, input, ct);
            Db.Add(item);
            items.Add(item);
            return true;
        }, ct);
    }

    /// <summary>Changes hours or material. Once the order is done only the day, the text and the price can be corrected, once it is billed nothing.</summary>
    /// <exception cref="BizException">As <see cref="AddItemAsync"/>, and <c>conflict</c>, <c>order_done</c>.</exception>
    public Task<ServiceOrderDto> ChangeItemAsync(Guid orderId, Guid itemId, ServiceOrderItemInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithItemsAsync(orderId, async (order, items) =>
        {
            var item = items.FirstOrDefault(i => i.AppId == itemId) ?? throw ServiceScope.NotFound();
            Db.ExpectRevision(item, input.Revision);
            if (order.Status != ServiceOrderStatus.Done && !ServiceRules.IsOpen(order.Status))
            {
                throw Closed();
            }

            if (input.Kind != item.Kind)
            {
                throw ServiceScope.At(nameof(input.Kind), "invalid", "service.Error.ItemKind");
            }

            if (order.Status == ServiceOrderStatus.Done && (input.Quantity != item.Quantity || input.ItemId != item.ItemId))
            {
                // the stock follows what was used when the order was done
                throw ServiceScope.At(nameof(input.Quantity), "order_done", "service.Error.OrderDone");
            }

            await ApplyAsync(order, item, input, ct);
            return Db.ChangeTracker.HasChanges();
        }, ct);
    }

    /// <summary>Removes hours or material from an open order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>order_closed</c>.</exception>
    public Task<ServiceOrderDto> RemoveItemAsync(Guid orderId, Guid itemId, long? revision = null, CancellationToken ct = default) => WithItemsAsync(orderId, (order, items) =>
    {
        var item = items.FirstOrDefault(i => i.AppId == itemId) ?? throw ServiceScope.NotFound();
        Db.ExpectRevision(item, revision);
        if (!ServiceRules.IsOpen(order.Status))
        {
            throw Closed();
        }

        item.UpdateState = UpdateState.Deleted;
        items.Remove(item);
        return Task.FromResult(true);
    }, ct);

    /// <summary>Changes the items of a held order; <paramref name="change"/> says whether something changed.</summary>
    private async Task<ServiceOrderDto> WithItemsAsync(Guid orderId, Func<ServiceOrder, List<ServiceOrderItem>, Task<bool>> change, CancellationToken ct)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var order = await ServiceScope.HoldAsync(Db, orderId, ct);
            var items = await ItemsAsync(order, ct);
            if (await change(order, items))
            {
                var asset = order.AssetId is null ? (Guid?)null : await Db.Asset.Where(a => a.Id == order.AssetId).Select(a => (Guid?)a.AppId).FirstOrDefaultAsync(ct);
                Db.ShowAnew(order);
                Db.Publish(ServiceEvents.Updated, 1, await _scope.EventAsync(order, asset, items, ct));
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await AfterAsync(orderId, ct);
    }

    private async Task<List<ServiceOrderItem>> ItemsAsync(ServiceOrder order, CancellationToken ct)
    {
        var items = await Db.ServiceOrderItem.Where(i => i.OrderId == order.Id).OrderBy(i => i.WorkDate).ThenBy(i => i.Id).ToListAsync(ct);
        items.ForEach(i => i.Order = order);
        return items;
    }

    private async Task ApplyAsync(ServiceOrder order, ServiceOrderItem item, ServiceOrderItemInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Kind))
        {
            throw ServiceScope.At(nameof(input.Kind), "invalid", "service.Error.ItemKind");
        }

        var today = await _scope.TodayAsync(ct);
        var day = input.WorkDate ?? today;
        var description = ServiceScope.Clean(input.Description, ServiceOrderItem.DescriptionLength, nameof(input.Description));
        switch (ServiceRules.Check(input.Kind, input.Quantity, input.UnitPrice, day, today))
        {
            case ServiceItemProblem.Hours:
                throw ServiceScope.At(nameof(input.Quantity), "hours", "service.Error.Hours");
            case ServiceItemProblem.Quantity:
                throw ServiceScope.At(nameof(input.Quantity), "quantity", "service.Error.Quantity");
            case ServiceItemProblem.Price:
                throw ServiceScope.At(nameof(input.UnitPrice), "price", "service.Error.Price");
            case ServiceItemProblem.Day:
                throw ServiceScope.At(nameof(input.WorkDate), "day", "service.Error.Day");
        }

        if (input.Kind == ServiceItemKind.Labor)
        {
            await WorkerAsync(item, input.PersonId, ct);
            item.UnitPrice = input.UnitPrice ?? _scope.HourlyRate;
        }
        else
        {
            var known = input.ItemId is { } id ? await _scope.Items.FindAsync(id, ct) : null;
            var another = known is not null && item.Id != 0 && input.ItemId != item.ItemId;
            if (input.ItemId is not null && known is null && input.ItemId != item.ItemId)
            {
                throw ServiceScope.At(nameof(input.ItemId), "item_not_found", "service.Error.ItemNotFound");
            }

            if (known is not null && input.ItemId != item.ItemId && (await _scope.MarginGoodsAsync([known.AppId], ct)).Count > 0)
            {
                throw ServiceScope.At(nameof(input.ItemId), "used_item", "service.Error.UsedItem", known.Name);
            }

            // a form sends back what stood there: only what a person changed holds against another article
            description = another && ServiceScope.SameText(description, item.Description) ? null : description;
            var price = another && input.UnitPrice == item.UnitPrice ? null : input.UnitPrice;
            if (price is not null && !another && item.Id != 0 && known is not null && price == item.UnitPrice && input.Quantity != item.Quantity
                && await PriceAsync(order, known.AppId, item.Quantity, item.WorkDate, ct) == price)
            {
                // it was the price of the article for the quantity before; one a person made stays
                price = null;
            }

            description ??= known is null ? null : known.Name.Length <= ServiceOrderItem.DescriptionLength ? known.Name : known.Name[..ServiceOrderItem.DescriptionLength];
            if (description is null)
            {
                throw ServiceScope.At(nameof(input.Description), "required", "service.Error.MaterialRequired");
            }

            // what an article that is gone was sold in stays
            if (input.ItemId is null)
            {
                (item.Unit, item.RateClass) = (null, null);
            }
            else if (known is not null)
            {
                var unit = string.IsNullOrWhiteSpace(known.UnitLabel) ? known.Unit : known.UnitLabel;
                (item.Unit, item.RateClass) = (unit.Length <= ServiceOrderItem.UnitLength ? unit : unit[..ServiceOrderItem.UnitLength], known.RateClass);
            }

            item.ItemId = input.ItemId;
            item.UnitPrice = price ?? (input.ItemId is { } article ? await PriceAsync(order, article, input.Quantity, day, ct) : null);
        }

        item.WorkDate = day;
        item.Description = description;
        item.Quantity = input.Quantity;
    }

    private async Task WorkerAsync(ServiceOrderItem item, long? wanted, CancellationToken ct)
    {
        // left out, new hours are those of who books; hours that are changed stay whose they are, also when they are nobody's
        var person = wanted ?? (item.Id == 0 ? _scope.Actor.PersonId : item.PersonId);
        if (person is null || (person == item.PersonId && item.PersonName is not null))
        {
            return;
        }

        if ((await _scope.People.FindAsync([person.Value], ct)).FirstOrDefault() is not { } worker)
        {
            if (wanted is not null)
            {
                throw ServiceScope.At(nameof(ServiceOrderItemInput.PersonId), "not_member", "service.Error.NotMember");
            }

            // an administrator who is no member books hours of nobody
            return;
        }

        (item.PersonId, item.PersonName) = (worker.PersonId, worker.Name.Length <= ServiceOrderItem.NameLength ? worker.Name : worker.Name[..ServiceOrderItem.NameLength]);
    }

    /// <summary>What a piece of an article costs the customer of the order without tax; null when it has no price.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<decimal?> PriceAsync(Guid orderId, Guid item, decimal quantity, DateOnly? day = null, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        var order = await Db.ServiceOrder.AsNoTracking().FirstOrDefaultAsync(o => o.AppId == orderId, ct) ?? throw ServiceScope.NotFound();
        return await PriceAsync(order, item, quantity, day ?? await _scope.TodayAsync(ct), ct);
    }

    private async Task<decimal?> PriceAsync(ServiceOrder order, Guid item, decimal quantity, DateOnly day, CancellationToken ct)
    {
        string? group = null;
        if (order.ContactId is { } contact && await _scope.Contacts.FindAsync(contact, ct) is { } customer)
        {
            group = (await _scope.Contacts.SnapshotAsync(contact, ct: ct))?.PriceGroup is { Length: > 0 } own ? own : customer.Group;
        }

        return (await _scope.Items.LineAsync(new ItemLineRequest(item, quantity, group, day, PriceMode.Net), ct))?.UnitPrice is { } price ? Rounding.Commercial(price, 4) : null;
    }

    /// <summary>The people who can be named as who does or did it.</summary>
    public Task<IReadOnlyList<PersonRefDto>> TechniciansAsync(CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read);
        return _scope.People.MembersAsync(ct);
    }

    /// <summary>The order after a change of its state or its items: the stock follows it at once, or, when it cannot, with the event.</summary>
    private async Task<ServiceOrderDto> AfterAsync(Guid id, CancellationToken ct)
    {
        await _stock.TrySyncAsync(id, ct);
        return await FindAsync(id, ct) ?? throw ServiceScope.NotFound();
    }

    private static BizException Closed() => new("order_closed", "service.Error.OrderClosed");
}
