using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Site.Data;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>
/// The construction sites of the company (E-07) for pages and API alike: the list, one site with its orders, how far it is, making, changing and deleting, its state. Whoever changes
/// a site holds its row. Measuring is <see cref="MeasurementService"/>, billing <see cref="SiteBillingService"/>.
/// </summary>
public sealed class SiteService
{
    private readonly SiteScope _scope;
    private readonly SiteInvoices _invoices;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal SiteService(SiteScope scope, SiteInvoices invoices)
    {
        _scope = scope;
        _invoices = invoices;
    }

    private SiteDbContext Db => _scope.Db;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    /// <summary>What a customer keeps back of a new site.</summary>
    public decimal RetentionPercent => _scope.RetentionPercent;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a customer.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        var contact = Guid.TryParse(request?.Filters.GetValueOrDefault(SiteList.ContactFilter), out var id) && _scope.Actor.Has(SiteScope.ReadContacts) ? await _scope.Contacts.FindAsync(id, ct) : null;

        // somebody who is no member any more comes with the request, a customer is named here
        var free = request is null ? null : request with { Filters = request.Filters.Where(f => f.Key == SiteList.ManagerFilter).ToDictionary(f => f.Key, f => f.Value) };
        return SiteList.Named((await SpecAsync(free, ct)).Describe(_scope.Actor.Language), _scope.Actor.Language, contact);
    }

    /// <summary>One page of the sites.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<SiteDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(SiteModule.Read);
        var page = await ListRunner.RunAsync(Db.BuildingSite.AsNoTracking(), request, await SpecAsync(request, ct), s => s, ct);
        return new PageResult<SiteDto>(await ToDtosAsync(page.Items, full: false, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    private async Task<ListSpec<BuildingSite>> SpecAsync(ListRequest? request, CancellationToken ct)
    {
        if (_scope.Actor.CompanyId is null)
        {
            return SiteList.Spec(request, [], null, _scope.Actor.Language);
        }

        var persons = await _scope.People.MembersAsync(ct);
        return SiteList.Spec(request, [.. persons.Select(p => (p.PersonId, p.Name))], _scope.Actor.PersonId, _scope.Actor.Language)
            .WithCustomFields(SiteNames.SiteRecord, s => s.CustomValues, await _scope.Fields.FiltersAsync(SiteNames.SiteRecord, ct));
    }

    /// <summary>How many sites the search finds, without anything that costs more: for the search and the tabs.</summary>
    internal async Task<IReadOnlyList<(Guid Id, string Number, string Name, string? Contact)>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var page = await ListRunner.RunAsync(Db.BuildingSite.AsNoTracking(), new ListRequest { Search = text, PageSize = max }, await SpecAsync(null, ct), s => s, ct);
        return [.. page.Items.Select(s => (s.AppId, s.Number, s.Name, s.ContactName))];
    }

    /// <summary>Number, name and customer of a site; null when there is none.</summary>
    internal async Task<(Guid Id, string Number, string Name, string? Contact)?> NameAsync(Guid id, CancellationToken ct) =>
        await Db.BuildingSite.AsNoTracking().Where(s => s.AppId == id).Select(s => new { s.AppId, s.Number, s.Name, s.ContactName }).FirstOrDefaultAsync(ct) is { } found
            ? (found.AppId, found.Number, found.Name, found.ContactName)
            : null;

    /// <summary>A site with its orders and custom fields; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<SiteDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        return await Db.BuildingSite.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == id, ct) is { } site ? (await ToDtosAsync([site], full: true, ct))[0] : null;
    }

    /// <summary>The site an order belongs to; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<Guid?> OfOrderAsync(Guid order, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        return await Db.SiteOrder.AsNoTracking().Where(o => o.OrderId == order).Select(o => (Guid?)o.Site!.AppId).FirstOrDefaultAsync(ct);
    }

    /// <summary>What there is to do.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<(int Running, int Accepted)> SummaryAsync(CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        var counts = await Db.BuildingSite.AsNoTracking().GroupBy(s => s.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return (counts.Find(c => c.Key == SiteStatus.Running)?.Count ?? 0, counts.Find(c => c.Key == SiteStatus.Accepted)?.Count ?? 0);
    }

    /// <summary>How many sites of <paramref name="contact"/> are not closed.</summary>
    internal Task<int> CountAsync(Guid contact, CancellationToken ct) => Db.BuildingSite.CountAsync(s => s.ContactId == contact && s.Status != SiteStatus.Closed, ct);

    /// <summary>The people who can run a site or measure.</summary>
    public Task<IReadOnlyList<PersonRefDto>> PeopleAsync(CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        return _scope.People.MembersAsync(ct);
    }

    private async Task<List<SiteDto>> ToDtosAsync(IReadOnlyList<BuildingSite> sites, bool full, CancellationToken ct)
    {
        var ids = sites.Select(s => s.Id).ToList();
        var orders = (await _scope.OrdersAsync(Db, ids, ct)).ToLookup(o => o.Row.SiteId);
        var done = await SiteScope.DoneAsync(Db, ids, ct);
        List<OrderOfSite> all = [.. orders.SelectMany(g => g)];
        var invoices = _scope.SeesInvoices ? await _invoices.ForAsync(Db, ids, all, drafts: true, ct) : [];
        var unbilled = _scope.SeesInvoices ? await _scope.BillableAsync(Db, ids, all, ct) : [];
        var percent = _scope.SeesInvoices ? await RestsAsync([.. sites.Where(s => s.Status == SiteStatus.Running).Select(s => s.Id)], all, ct) : [];
        var outdated = _scope.SeesInvoices ? await _scope.OutdatedAsync(Db, ids, all, ct) : [];
        var names = await _scope.NamesAsync(sites.Select(s => s.ManagerId).OfType<long>(), ct);
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        return
        [
            .. sites.Select(s =>
            {
                var own = orders[s.Id].ToList();
                var billed = invoices.GetValueOrDefault(s.Id) ?? [];
                var draft = billed.Find(i => i is { Row: not null, Document.Phase: DocumentPhase.Draft });
                return new SiteDto
                {
                    Id = s.AppId,
                    Revision = s.Revision,
                    Number = s.Number,
                    Name = s.Name,
                    Status = s.Status,
                    NextStatuses = SiteRules.NextStatuses(s.Status),
                    NextStep = StepOf(
                        s, own.Count > 0, draft is not null, unbilled.Contains(s.Id), billed.Exists(i => i is { Counts: true, Row.Kind: SiteInvoiceKind.Final }), outdated.Contains(s.Id),
                        percent.TryGetValue(s.Id, out var rest) ? rest : null),
                    ContactId = s.ContactId,
                    ContactName = s.ContactName,
                    Street = s.Street,
                    PostalCode = s.PostalCode,
                    City = s.City,
                    ManagerId = s.ManagerId,
                    ManagerName = s.ManagerId is { } manager ? names.GetValueOrDefault(manager) : null,
                    StartDate = s.StartDate,
                    AcceptanceDate = s.AcceptanceDate,
                    WarrantyUntil = s.WarrantyUntil,
                    RetentionPercent = s.RetentionPercent,
                    RetentionDueDate = s.RetentionDueDate,
                    ReverseCharge = s.ReverseCharge,
                    PrivateCustomer = s.PrivateCustomer,
                    Notes = full ? s.Notes : null,
                    Orders = !full ? [] : [.. own.Select(o => new SiteOrderDto
                    {
                        OrderId = o.Row.OrderId,
                        Number = o.Document?.Number,
                        Subject = o.Document?.Subject,
                        IsChangeOrder = o.Row.IsChangeOrder,
                        IsCancelled = !o.Counts,
                        Net = _scope.SeesOrders ? o.Document?.Totals.Net : null,
                    })],
                    OrderCount = own.Count,
                    OrderNet = _scope.SeesOrders ? own.Where(o => o.Counts).Sum(o => o.Document!.Totals.Net) : null,
                    BilledNet = _scope.SeesInvoices ? billed.Where(i => i.Counts).Sum(i => i.Billed.Net) : null,
                    Currency = own.Select(o => o.Document?.Currency).FirstOrDefault(c => c is not null) ?? currency,
                    ProgressPercent = ProgressOf(own, done),
                    DraftInvoiceId = draft?.Document.Id,
                    HasFinalInvoice = _scope.SeesInvoices ? billed.Exists(i => i.Row?.Kind == SiteInvoiceKind.Final && i.Document.Phase is (DocumentPhase.Draft or DocumentPhase.Issued)) : null,
                    IsFinalInvoiceOutdated = _scope.SeesInvoices ? outdated.Contains(s.Id) : null,
                    CustomFields = full ? CustomFieldJson.Element(s.CustomValues) : null,
                    Created = s.CreateDate,
                    Updated = s.UpdateDate,
                };
            }),
        ];
    }

    /// <summary>Of those of <paramref name="sites"/> that are billed in percent, whether something of their orders is not billed yet.</summary>
    private async Task<Dictionary<long, bool>> RestsAsync(IReadOnlyCollection<long> sites, IReadOnlyCollection<OrderOfSite> orders, CancellationToken ct)
    {
        var percent = (await _scope.BasesAsync(Db, sites, ct)).Where(b => b.Value == BillingBasis.Percent).Select(b => b.Key).ToHashSet();
        var own = orders.Where(o => o.Counts && percent.Contains(o.Row.SiteId)).ToList();
        var quantities = await _scope.QuantitiesAsync(own, ct);
        return own.GroupBy(o => o.Row.SiteId).ToDictionary(g => g.Key, g => g.SelectMany(o => o.Lines).Any(l => quantities.GetValueOrDefault(l.Id) is { } known && known.Open != 0m));
    }

    /// <summary>What comes next. Who may not see invoices does not hear of them.</summary>
    /// <param name="outdated">Whether the final invoice has to be made again: the site must not be closed as if everything was billed.</param>
    /// <param name="percentRest">Whether something is left to bill of a site that is billed in percent, where nobody has to measure; null for one that is measured.</param>
    private SiteStep StepOf(BuildingSite site, bool orders, bool draft, bool unbilled, bool final, bool outdated, bool? percentRest)
    {
        var step = SiteRules.NextStep(site.Status, orders, draft, unbilled, final);
        if (outdated && step == SiteStep.Close)
        {
            return SiteStep.None;
        }

        return _scope.SeesInvoices ? step == SiteStep.Measure && percentRest is { } rest ? rest ? SiteStep.BillProgress : SiteStep.None : step
            : SiteRules.NextStep(site.Status, orders, hasDraft: false, hasUnbilled: false, hasFinal: false) is var open && open == SiteStep.BillFinal ? SiteStep.None : open;
    }

    /// <summary>How much of the orders is done by value; more than was ordered counts as all of it.</summary>
    private static decimal? ProgressOf(List<OrderOfSite> orders, Dictionary<Guid, DoneOfLine> done)
    {
        var lines = orders.Where(o => o.Counts).SelectMany(o => o.Lines).Where(l => l.Quantity != 0m && l.Amount > 0m).ToList();
        var all = lines.Sum(l => l.Amount);
        return all == 0m || !lines.Exists(l => done.ContainsKey(l.Id)) ? null
            : Rounding.Commercial(lines.Sum(l => done.TryGetValue(l.Id, out var state) ? l.Amount * Math.Clamp(state.Of(l.Quantity) / l.Quantity, 0m, 1m) : 0m) * 100m / all, 1);
    }

    /// <summary>How far every line of the orders is, and the extra work.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<SiteProgressDto> ProgressAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        var site = await Db.BuildingSite.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == id, ct) ?? throw SiteScope.NotFound();
        var orders = await _scope.OrdersAsync(Db, [site.Id], ct);
        var done = await SiteScope.DoneAsync(Db, [site.Id], ct);
        var quantities = _scope.SeesInvoices ? await _scope.QuantitiesAsync(orders, ct) : null;

        // what was done beyond an order has a line of its own on the final invoice, which the order knows nothing of
        var own = new List<DocumentDto>();
        if (_scope.SeesInvoices)
        {
            own.AddRange(((await _invoices.ForAsync(Db, [site.Id], orders, drafts: true, ct)).GetValueOrDefault(site.Id) ?? [])
                .Where(i => i.Row is not null && i.Document.Phase is (DocumentPhase.Draft or DocumentPhase.Issued)).Select(i => i.Document));
        }

        decimal Beyond(Guid line) => own.Sum(d => d.Lines.FirstOrDefault(l => l.Id == SiteStatement.LineId(d.Id, line))?.Quantity ?? 0m);
        var extras = await Db.MeasurementLine.AsNoTracking().Where(l => l.Measurement!.SiteId == site.Id && l.Measurement.Status == MeasurementStatus.Final && l.OrderLineId == null)
            .OrderBy(l => l.Id).ToListAsync(ct);
        return new SiteProgressDto
        {
            SiteId = site.AppId,
            Orders =
            [
                .. orders.Where(o => o.Counts).Select(o => new SiteProgressOrderDto(o.Row.OrderId, o.Document!.Number, o.Row.IsChangeOrder,
                [
                    .. o.Lines.Select((line, index) =>
                    {
                        var state = done.GetValueOrDefault(line.Id);
                        var quantity = state?.Of(line.Quantity);
                        var billed = quantities?.GetValueOrDefault(line.Id);
                        return new SiteProgressLineDto
                        {
                            OrderLineId = line.Id,
                            Position = index + 1,
                            Name = line.Name,
                            Unit = line.Unit,
                            Ordered = line.Quantity,
                            Percent = state?.Percent,
                            Day = state?.Day,
                            Done = quantity,
                            DonePercent = state is null ? null : state.Percent ?? (line.Quantity == 0m ? null : Rounding.Commercial(quantity!.Value * 100m / line.Quantity, 1)),
                            Billed = quantities is null ? null : (billed is null ? 0m : billed.Taken + billed.Drafted) + Beyond(line.Id),
                        };
                    }),
                ])),
            ],
            Extras = [.. extras.Select(l => MeasurementService.ToDto(l, _scope.SeesOrders))],
        };
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>What a new site for <paramref name="order"/> starts with: its customer, where the goods go, its subject.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>order_not_found</c>.</exception>
    public async Task<SiteInput> FromOrderAsync(Guid order, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write, SiteModule.ReadOrders);
        var document = await OrderAsync(order, ct);
        var place = document.ShippingAddress ?? document.BillingAddress;
        return new SiteInput
        {
            OrderId = document.Id,
            Name = SiteScope.Cut(document.Subject ?? document.Contact?.Name ?? document.Number ?? string.Empty, BuildingSite.NameLength),
            ContactId = document.ContactId,
            Street = place?.Street is { } street ? SiteScope.Cut(street, BuildingSite.StreetLength) : null,
            PostalCode = place?.PostalCode is { } code ? SiteScope.Cut(code, BuildingSite.PostalCodeLength) : null,
            City = place?.City is { } city ? SiteScope.Cut(city, BuildingSite.CityLength) : null,
            RetentionPercent = _scope.RetentionPercent,
            PrivateCustomer = document.Contact is { IsBusiness: false },
        };
    }

    /// <summary>Makes a site with the next number, or changes the one with <paramref name="id"/>.</summary>
    /// <param name="input">What makes it.</param>
    /// <param name="id">The site; null for a new one.</param>
    /// <param name="custom">The custom fields of a form (key to texts); null takes <see cref="SiteInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>contact_not_found</c>, <c>contact_of_orders</c>, <c>not_member</c>, <c>retention</c>,
    /// <c>private_builder</c>, <c>gross_reverse_charge</c>, <c>site_closed</c>, <c>id_taken</c>, and for the order what <see cref="AddOrderAsync"/> refuses; custom fields:
    /// <see cref="SiteFieldsException"/>.
    /// </exception>
    public async Task<SiteDto> SaveAsync(SiteInput input, Guid? id = null, IReadOnlyDictionary<string, string[]>? custom = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(SiteModule.Read, SiteModule.Write);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            BuildingSite site;
            List<OrderOfSite> orders = [];
            DocumentDto? order = null;
            if (id is { } known)
            {
                site = await SiteScope.HoldAsync(Db, known, ct);
                Db.ExpectRevision(site, input.Revision);
                if (!SiteRules.IsOpen(site.Status))
                {
                    throw new BizException("site_closed", "site.Error.Closed");
                }

                orders = await _scope.OrdersAsync(Db, [site.Id], ct);
            }
            else
            {
                site = new BuildingSite { AppId = SiteScope.NewId(input.Id), RetentionPercent = _scope.RetentionPercent };
                if (await Db.BuildingSite.AnyAsync(s => s.AppId == site.AppId, ct))
                {
                    throw SiteScope.Taken();
                }

                if (input.OrderId is { } first)
                {
                    _scope.Demand(SiteModule.ReadOrders);
                    order = await OrderAsync(first, ct);
                    await RequireFreeAsync(first, ct);
                    input = input with { ContactId = order.ContactId };
                }
            }

            await ApplyAsync(site, input, order is null ? orders : [new OrderOfSite(new SiteOrder(), order)], custom, ct);
            if (id is null)
            {
                site.Number = await _scope.Numbers.NextAsync(Db, SiteModule.SiteRange, await _scope.TodayAsync(ct), ct);
                Db.Add(site);
                if (order is not null)
                {
                    Db.Add(new SiteOrder { AppId = Guid.CreateVersion7(), Site = site, OrderId = order.Id });
                }

                Db.Publish(SiteEvents.Created, 1, EventOf(site));
            }

            if (Db.ChangeTracker.HasChanges())
            {
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            saved = site.AppId;
        }

        return await FindAsync(saved, ct) ?? throw SiteScope.NotFound();
    }

    /// <summary>Checks everything, then puts it into <paramref name="site"/>.</summary>
    private async Task ApplyAsync(BuildingSite site, SiteInput input, List<OrderOfSite> orders, IReadOnlyDictionary<string, string[]>? custom, CancellationToken ct)
    {
        var name = SiteScope.Clean(input.Name, BuildingSite.NameLength, nameof(input.Name)) ?? throw SiteScope.At(nameof(input.Name), "required", "site.Error.NameRequired");
        var street = SiteScope.Clean(input.Street, BuildingSite.StreetLength, nameof(input.Street));
        var code = SiteScope.Clean(input.PostalCode, BuildingSite.PostalCodeLength, nameof(input.PostalCode));
        var city = SiteScope.Clean(input.City, BuildingSite.CityLength, nameof(input.City));
        var notes = SiteScope.Clean(input.Notes, BuildingSite.TextLength, nameof(input.Notes));
        var retention = input.RetentionPercent ?? site.RetentionPercent;
        if (!SiteRules.IsRetention(retention))
        {
            throw SiteScope.At(nameof(input.RetentionPercent), "retention", "site.Error.Retention");
        }

        if (input is { ReverseCharge: true, PrivateCustomer: true })
        {
            throw SiteScope.At(nameof(input.PrivateCustomer), "private_builder", "site.Error.PrivateBuilder");
        }

        if (input.ReverseCharge && orders.Exists(o => o.Document?.PriceMode == PriceMode.Gross))
        {
            // the tax inside a gross price would become part of the price
            throw SiteScope.At(nameof(input.ReverseCharge), "gross_reverse_charge", "site.Error.GrossReverseCharge");
        }

        if (input.ManagerId is { } manager && manager != site.ManagerId && (await _scope.People.FindAsync([manager], ct)).Count == 0)
        {
            throw SiteScope.At(nameof(input.ManagerId), "not_member", "site.Error.NotMember");
        }

        var (contact, contactName) = orders.Find(o => o.Document is not null) is { Document: { } billed }
            ? input.ContactId is null || input.ContactId == billed.ContactId
                ? (billed.ContactId, billed.Contact?.Name)
                : throw SiteScope.At(nameof(input.ContactId), "contact_of_orders", "site.Error.ContactOfOrders")
            : await _scope.ContactAsync(input.ContactId, site.ContactId, site.ContactName, ct);
        var values = await _scope.CustomAsync(custom, input.CustomFields, site.CustomValues, ct);

        site.Name = name;
        (site.ContactId, site.ContactName) = (contact, contactName);
        (site.Street, site.PostalCode, site.City) = (street, code, city);
        site.ManagerId = input.ManagerId;
        site.StartDate = input.StartDate;
        site.WarrantyUntil = input.WarrantyUntil;
        site.RetentionPercent = retention;
        site.RetentionDueDate = input.RetentionDueDate;
        site.ReverseCharge = input.ReverseCharge;
        site.PrivateCustomer = input.PrivateCustomer;
        site.Notes = notes;
        site.CustomValues = values;
    }

    /// <summary>Deletes a site without orders, sheets and invoices.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>site_in_use</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var site = await SiteScope.HoldAsync(Db, id, ct);
        Db.ExpectRevision(site, revision);
        if (await Db.SiteOrder.AnyAsync(o => o.SiteId == site.Id, ct) || await Db.Measurement.AnyAsync(m => m.SiteId == site.Id, ct) || await Db.SiteInvoice.AnyAsync(i => i.SiteId == site.Id, ct))
        {
            throw new BizException("site_in_use", "site.Error.InUse");
        }

        site.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Moves a site to <paramref name="status"/>; one that stands there already stays as it is.</summary>
    /// <param name="id">The site.</param>
    /// <param name="status">The state it gets.</param>
    /// <param name="date">The day of acceptance, needed for <see cref="SiteStatus.Accepted"/> unless the site has one.</param>
    /// <param name="revision">The revision the caller saw; null does not check.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>status_not_allowed</c>, <c>date_required</c>, <c>day</c>, <c>site_settled</c>, <c>invoice_draft</c>.
    /// </exception>
    public async Task<SiteDto> SetStatusAsync(Guid id, SiteStatus status, DateOnly? date = null, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var site = await SiteScope.HoldAsync(Db, id, ct);
            if (site.Status != status || (status == SiteStatus.Accepted && date is { } other && other != site.AcceptanceDate))
            {
                Db.ExpectRevision(site, revision);
                if (!SiteRules.CanFollow(site.Status, status))
                {
                    throw SiteScope.At(nameof(SiteStatusInput.Status), "status_not_allowed", "site.Error.StatusNotAllowed");
                }

                var live = await Db.SiteInvoice.Where(i => i.SiteId == site.Id && i.Status != SiteInvoiceStatus.Cancelled).Select(i => new { i.Kind, i.Status }).ToListAsync(ct);
                switch (status)
                {
                    case SiteStatus.Accepted when site.Status == SiteStatus.Running:
                        var day = date ?? throw SiteScope.At(nameof(SiteStatusInput.Date), "date_required", "site.Error.DateRequired");
                        if (!SiteRules.IsWorkDay(day, await _scope.TodayAsync(ct)) || day < site.StartDate)
                        {
                            throw SiteScope.At(nameof(SiteStatusInput.Date), "day", "site.Error.AcceptanceDay");
                        }

                        site.AcceptanceDate = day;
                        break;
                    case SiteStatus.Running when site.Status == SiteStatus.Accepted:
                        if (live.Find(i => i.Kind == SiteInvoiceKind.Final) is { } final)
                        {
                            throw await _scope.SettledAsync(Db, site, final.Status, ct);
                        }

                        site.AcceptanceDate = null;
                        break;
                    case SiteStatus.Closed when live.Exists(i => i.Status == SiteInvoiceStatus.Draft):
                        throw new BizException("site_settled", "site.Error.OpenPaper");
                }

                var accepted = status == SiteStatus.Accepted && site.Status == SiteStatus.Running;
                site.Status = status;
                if (accepted)
                {
                    Db.Publish(SiteEvents.Accepted, 1, EventOf(site));
                }

                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw SiteScope.NotFound();
    }

    private static SiteEvent EventOf(BuildingSite site) => new()
    {
        Id = site.AppId,
        Number = site.Number,
        Name = site.Name,
        Status = site.Status,
        ContactId = site.ContactId,
        ContactName = site.ContactName,
        AcceptanceDate = site.AcceptanceDate,
    };

    // ------------------------------------------------------------------------------------------------------------- the orders

    /// <summary>Adds an order to a site: the first one, or a further one as a Nachtrag. One that is there already stays.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>order_not_found</c>, <c>order_not_confirmed</c>, <c>order_taken</c>, <c>order_differs</c>, <c>gross_reverse_charge</c>,
    /// <c>site_closed</c>, <c>site_settled</c>.
    /// </exception>
    public async Task<SiteDto> AddOrderAsync(Guid id, Guid order, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write, SiteModule.ReadOrders);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var site = await SiteScope.HoldAsync(Db, id, ct);
            var orders = await _scope.OrdersAsync(Db, [site.Id], ct);
            if (!orders.Exists(o => o.Row.OrderId == order))
            {
                Db.ExpectRevision(site, revision);
                await _scope.RequireOpenAsync(Db, site, ct);
                var document = await OrderAsync(order, ct);
                await RequireFreeAsync(order, ct);
                RequireSame(site, document, orders);
                await RequireSamePricesAsync(site, document, orders, ct);
                (site.ContactId, site.ContactName) = (document.ContactId, document.Contact?.Name);
                Db.Add(new SiteOrder { AppId = Guid.CreateVersion7(), Site = site, OrderId = order, IsChangeOrder = orders.Count > 0 });
                Db.ShowAnew(site);
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw SiteScope.NotFound();
    }

    /// <summary>Takes an order off a site as long as nothing of it was measured or billed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>order_in_use</c>, <c>site_closed</c>, <c>site_settled</c>.</exception>
    public async Task<SiteDto> RemoveOrderAsync(Guid id, Guid order, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var site = await SiteScope.HoldAsync(Db, id, ct);
            Db.ExpectRevision(site, revision);
            await _scope.RequireOpenAsync(Db, site, ct);
            var orders = await _scope.OrdersAsync(Db, [site.Id], ct);
            var gone = orders.Find(o => o.Row.OrderId == order) ?? throw SiteScope.NotFound();
            var lines = gone.Lines.Select(l => (Guid?)l.Id).ToList();

            // the prices of extra work are net or gross as this order is: a cancelled one that is still listed does not hold them
            if (!orders.Exists(o => o.Counts && o.Row.OrderId != order) && await Db.MeasurementLine.AnyAsync(l => l.Measurement!.SiteId == site.Id && l.OrderLineId == null && l.UnitPrice != null, ct))
            {
                throw new BizException("order_in_use", "site.Error.OrderInUse.Extras");
            }

            var used = await Db.MeasurementLine.AnyAsync(l => l.Measurement!.SiteId == site.Id && (lines.Contains(l.OrderLineId) || (l.OrderLineId == null && orders.Count == 1)), ct)
                || await Db.LineProgress.AnyAsync(p => p.SiteId == site.Id && lines.Contains(p.OrderLineId), ct)
                || (await _scope.QuantitiesAsync([gone], ct)).Values.Any(q => q.Taken != 0m || q.Drafted != 0m);
            if (used)
            {
                throw new BizException("order_in_use", "site.Error.OrderInUse");
            }

            var row = await Db.SiteOrder.FirstAsync(o => o.Id == gone.Row.Id, ct);
            row.Site = site;
            row.UpdateState = UpdateState.Deleted;

            // the oldest of those that stay is the first one
            if (!row.IsChangeOrder && await Db.SiteOrder.Where(o => o.SiteId == site.Id && o.Id != row.Id).OrderBy(o => o.Id).FirstOrDefaultAsync(ct) is { } next)
            {
                next.Site = site;
                next.IsChangeOrder = false;
            }

            Db.ShowAnew(site);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw SiteScope.NotFound();
    }

    /// <summary>Confirmed orders that can come to the site: of its customer, on no site yet.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<DocumentListItem>> OrderChoicesAsync(Guid id, string? search = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write, SiteModule.ReadOrders);
        var site = await Db.BuildingSite.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == id, ct) ?? throw SiteScope.NotFound();
        var found = await _scope.Documents.ListAsync(
            new DocumentQuery(SalesDocuments.Order, search, Phase: DocumentPhase.Issued, ContactId: site.ContactId, Page: new PageQuery(1, 100)), ct);
        var ids = found.Items.Select(i => i.Id).ToList();
        var taken = await Db.SiteOrder.AsNoTracking().Where(o => ids.Contains(o.OrderId)).Select(o => o.OrderId).ToListAsync(ct);
        return [.. found.Items.Where(i => !taken.Contains(i.Id))];
    }

    /// <summary>A confirmed order the one who acts may read.</summary>
    private async Task<DocumentDto> OrderAsync(Guid id, CancellationToken ct)
    {
        var order = await _scope.Documents.GetAsync(id, ct);
        return order is not { TypeId: SalesDocuments.Order, Kind: DocumentKind.Regular } ? throw SiteScope.At(nameof(SiteInput.OrderId), "order_not_found", "site.Error.OrderNotFound")
            : order.Phase == DocumentPhase.Issued ? order
            : throw SiteScope.At(nameof(SiteInput.OrderId), "order_not_confirmed", "site.Error.OrderNotConfirmed");
    }

    private async Task RequireFreeAsync(Guid order, CancellationToken ct)
    {
        // two people who add it to two sites at once: the second one waits here and sees the first
        await Db.LockAllAsync<SiteOrder>(ct);
        if (await Db.SiteOrder.AsNoTracking().Where(o => o.OrderId == order).Select(o => o.Site!.Number).FirstOrDefaultAsync(ct) is { } number)
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "order_taken", "site.Error.OrderTaken", number);
        }
    }

    /// <summary>
    /// The price of extra work is net or gross, and in the currency, as the order was when somebody wrote it: when only cancelled orders are left, a new one has to be the same. Without
    /// the prices, which can be taken away, any order can come.
    /// </summary>
    private async Task RequireSamePricesAsync(BuildingSite site, DocumentDto order, List<OrderOfSite> orders, CancellationToken ct)
    {
        if (!orders.Exists(o => o.Counts) && orders.FindLast(o => o.Document is not null)?.Document is { } last && (last.PriceMode != order.PriceMode || last.Currency != order.Currency)
            && await Db.MeasurementLine.AnyAsync(l => l.Measurement!.SiteId == site.Id && l.OrderLineId == null && l.UnitPrice != null, ct))
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "order_differs", "site.Error.OrderDiffers.Extras");
        }
    }

    /// <summary>One invoice bills all orders of a site: they have the same buyer, currency, price mode, tax case and discount.</summary>
    private static void RequireSame(BuildingSite site, DocumentDto order, List<OrderOfSite> orders)
    {
        if (site.ReverseCharge && order.PriceMode == PriceMode.Gross)
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "gross_reverse_charge", "site.Error.GrossReverseCharge");
        }

        if (site.ContactId is not null && site.ContactId != order.ContactId)
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "order_differs", "site.Error.OrderDiffers.Customer");
        }

        if (orders.Find(o => o.Counts)?.Document is not { } first)
        {
            return;
        }

        if (first.ContactId != order.ContactId || (first.ContactId is null && (first.Contact?.Name != order.Contact?.Name || first.BillingAddress != order.BillingAddress)) || first.Currency != order.Currency || first.PriceMode != order.PriceMode || first.TaxCase != order.TaxCase)
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "order_differs", "site.Error.OrderDiffers");
        }

        if (first.DiscountPercent != order.DiscountPercent || first.DiscountAmount is not null || order.DiscountAmount is not null)
        {
            throw SiteScope.At(nameof(SiteInput.OrderId), "order_differs", "site.Error.OrderDiffers.Discount");
        }
    }
}
