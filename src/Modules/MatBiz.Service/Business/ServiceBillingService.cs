using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Service;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Service.Business;

/// <summary>
/// Makes the draft of an invoice of a done order (E-09). The draft and the mark at the order are one transaction on the held row of the order, so an order is on one invoice at
/// most, whoever clicks how often: asked again, it answers with that one. When the draft is deleted or its invoice cancelled, the order is done and can be billed again; what counts
/// is always how the document stands, never the order the news of it comes in.
/// </summary>
public sealed class ServiceBillingService
{
    private readonly ServiceScope _scope;
    private readonly ServiceOrderService _orders;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal ServiceBillingService(ServiceScope scope, ServiceOrderService orders)
    {
        _scope = scope;
        _orders = orders;
    }

    private ServiceDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts may bill orders: with the right for it, and with invoices to read and write.</summary>
    public bool MayBill => _scope.Actor.Has(ServiceModule.Bill) && _scope.Actor.Has(ServiceModule.ReadInvoices) && _scope.Actor.Has(ServiceModule.WriteInvoices);

    /// <summary>
    /// The invoice (or draft) that names a done order as its reference although the order does not stand on it: a copy of one that was cancelled, for instance. Null for none, and for who
    /// may not bill.
    /// </summary>
    public async Task<ServiceInvoiceRef?> OtherInvoiceAsync(ServiceOrderDto order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        return MayBill && order.Status == ServiceOrderStatus.Done ? await OtherInvoiceAsync(order.Number, ct) : null;
    }

    private async Task<ServiceInvoiceRef?> OtherInvoiceAsync(string number, CancellationToken ct)
    {
        foreach (var phase in new[] { DocumentPhase.Issued, DocumentPhase.Draft })
        {
            if ((await _scope.Documents.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Phase: phase) { Reference = number }, ct)).Items is [var first, ..])
            {
                return new ServiceInvoiceRef(first.Id, first.Number);
            }
        }

        return null;
    }

    /// <summary>Makes the draft of an invoice with everything on the order; one that stands on an invoice already answers with that one.</summary>
    /// <param name="orderId">The order.</param>
    /// <param name="revision">The revision the caller saw; null does not check.</param>
    /// <param name="again">Bills it although another invoice names it already (<see cref="OtherInvoiceAsync(ServiceOrderDto, CancellationToken)"/>).</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>not_done</c>, <c>no_items</c>, <c>no_contact</c>, <c>contact_locked</c>, <c>price_missing</c>, <c>used_item</c>,
    /// <c>invoice_exists</c>, and what the document core refuses.
    /// </exception>
    public async Task<ServiceBillingDto> BillAsync(Guid orderId, long? revision = null, bool again = false, CancellationToken ct = default)
    {
        _scope.Demand(ServiceModule.Read, ServiceModule.Bill, ServiceModule.ReadInvoices, ServiceModule.WriteInvoices);
        Db.ChangeTracker.Clear();
        var (invoice, existing) = await _scope.Documents.TogetherAsync((work, token) => MakeAsync(orderId, revision, again, work, token), ct);
        return new ServiceBillingDto(await _orders.FindAsync(orderId, ct) ?? throw ServiceScope.NotFound(), invoice, existing);
    }

    /// <summary>The draft with the mark at the order, in the transaction of the document core. A refusal leaves nothing.</summary>
    private async Task<(Guid Invoice, bool Existing)> MakeAsync(Guid orderId, long? revision, bool again, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<ServiceDbContext>(work.Connection, work.Transaction, ct);

        // whoever comes second waits here, and then sees what the first one did
        var order = await ServiceScope.HoldAsync(db, orderId, ct);

        // the news of an invoice may still be on its way
        await SettleAsync(db, order, ct);
        if (order.InvoiceId is { } known)
        {
            await db.SaveChangesAsync(ct);
            return (known, true);
        }

        if (order.Status != ServiceOrderStatus.Done)
        {
            throw new BizException("not_done", "service.Error.NotDone");
        }

        if (!db.ChangeTracker.HasChanges())
        {
            db.ExpectRevision(order, revision);
        }

        var items = await db.ServiceOrderItem.AsNoTracking().Where(i => i.OrderId == order.Id).OrderBy(i => i.WorkDate).ThenBy(i => i.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            throw ServiceScope.At(nameof(ServiceOrderDto.Items), "no_items", "service.Error.NoItems");
        }

        var customer = order.ContactId ?? throw ServiceScope.At(nameof(order.ContactId), "no_contact", "service.Error.NoContact");
        if (items.Any(i => i.UnitPrice is null))
        {
            throw ServiceScope.At(nameof(ServiceOrderDto.Items), "price_missing", "service.Error.PriceMissing");
        }

        if ((await _scope.Contacts.FindAsync(customer, ct))?.Status == ContactStatus.Locked)
        {
            throw ServiceScope.At(nameof(order.ContactId), "contact_locked", "service.Error.ContactLocked");
        }

        var material = items.Select(i => i.ItemId).OfType<Guid>().Distinct().ToList();
        if (await _scope.MarginGoodsAsync(material, ct) is [var used, ..])
        {
            throw ServiceScope.At(nameof(ServiceOrderDto.Items), "used_item", "service.Error.UsedItem", items.First(i => i.ItemId == used).Description ?? string.Empty);
        }

        if (!again && await OtherInvoiceAsync(order.Number, ct) is { } other)
        {
            throw other.Number is { } number
                ? new BizException("invoice_exists", "service.Error.InvoiceExists", number)
                : new BizException("invoice_exists", "service.Error.InvoiceExists.Draft");
        }

        var invoice = await _scope.Documents.CreateAsync(InvoicingDocuments.Invoice, await InvoiceAsync(order, customer, items, ct), ct);
        (order.InvoiceId, order.InvoiceNumber, order.Status) = (invoice.Id, null, ServiceOrderStatus.Billed);
        await PublishAsync(db, order, items, ServiceEvents.Billed, ct);
        await db.SaveChangesAsync(ct);
        return (invoice.Id, false);
    }

    /// <summary>
    /// The invoice: the customer as it is now, net prices, the day the work was done as its supply, the order as its reference, a line for everything on it. Its tax case is the one
    /// the customer has; without one it is proposed for a service.
    /// </summary>
    private async Task<DocumentInput> InvoiceAsync(ServiceOrder order, Guid customer, List<ServiceOrderItem> items, CancellationToken ct)
    {
        const string type = InvoicingDocuments.Invoice;
        var input = await _scope.Editor.ApplyContactAsync(type, await _scope.Editor.NewAsync(type, _scope.Services.GetRequiredService<IInvoiceDefaults>().Invoice, ct), customer, ct: ct);
        var snapshot = await _scope.Contacts.SnapshotAsync(customer, ct: ct);
        if (snapshot?.TaxCase is not { Length: > 0 } own || own != input.TaxCase)
        {
            var taxes = _scope.Services.GetRequiredService<ITaxProfiles>();
            var situation = await taxes.SituationAsync(TaxDirection.Output, input.Contact, SupplyKind.Service, ct);
            input = input with { TaxCase = TaxEngine.Suggest(await taxes.ForCompanyAsync(ct), situation) };
        }

        input = input with { PriceMode = PriceMode.Net, SupplyDate = order.DoneDate, SupplyDateTo = null, Reference = order.Number, Subject = order.Title };
        var language = BizLanguages.Normalize(snapshot?.Language ?? (await _scope.CompanyAsync(ct)).Language);
        var known = (await _scope.Items.FindManyAsync([.. items.Select(i => i.ItemId).OfType<Guid>().Distinct()], ct)).Select(i => i.AppId).ToHashSet();
        var lines = new List<DocumentLineInput>();
        foreach (var item in items)
        {
            if (item.Kind == ServiceItemKind.Labor)
            {
                lines.Add(new DocumentLineInput
                {
                    Name = Text.In(language, "service.Invoice.Work"),
                    Description = string.Join(": ", new[] { item.WorkDate.ToString("d", HomeClock.CultureOf(language)), item.Description }.Where(t => !string.IsNullOrEmpty(t))),
                    Unit = Text.In(language, "service.Invoice.Hours"),
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice!.Value,
                    RateClass = TaxRateClasses.Standard,
                });
                continue;
            }

            // an article that is gone is billed as it was booked
            var line = item.ItemId is { } article && known.Contains(article)
                ? await _scope.Editor.ResolveLineAsync(type, input, article, item.Quantity, item.UnitPrice, ct)
                : new DocumentLineInput { Quantity = item.Quantity, UnitPrice = item.UnitPrice!.Value, RateClass = item.RateClass ?? TaxRateClasses.Standard };
            lines.Add(line with { Name = item.Description, Unit = item.Unit ?? line.Unit });
        }

        return input with { Lines = lines };
    }

    private async Task PublishAsync(ServiceDbContext db, ServiceOrder order, List<ServiceOrderItem> items, string type, CancellationToken ct)
    {
        var asset = order.AssetId is null ? (Guid?)null : await db.Asset.Where(a => a.Id == order.AssetId).Select(a => (Guid?)a.AppId).FirstOrDefaultAsync(ct);
        db.Publish(type, 1, await _scope.EventAsync(order, asset, items, ct));
    }

    // ------------------------------------------------------------------------------------------------------------- what became of the invoice

    /// <summary>Looks at an invoice something happened to: deleted as a draft or cancelled, its order can be billed again. As the system of the company.</summary>
    internal async Task FollowAsync(Guid document, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        if (await Db.ServiceOrder.AsNoTracking().Where(o => o.InvoiceId == document).Select(o => (Guid?)o.AppId).FirstOrDefaultAsync(ct) is not { } id)
        {
            return;
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var order = await ServiceScope.HoldAsync(Db, id, ct);
        await SettleAsync(Db, order, ct);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Makes up for what nobody told while the module was off. As the system of the company.</summary>
    internal async Task CatchUpAsync(CancellationToken ct)
    {
        foreach (var invoice in await Db.ServiceOrder.AsNoTracking().Where(o => o.InvoiceId != null).Select(o => o.InvoiceId!.Value).ToListAsync(ct))
        {
            await FollowAsync(invoice, ct);
        }
    }

    /// <summary>Brings a held order to where its invoice stands now.</summary>
    private async Task SettleAsync(ServiceDbContext db, ServiceOrder order, CancellationToken ct)
    {
        if (order.InvoiceId is not { } id)
        {
            return;
        }

        var invoice = await _scope.Documents.GetAsync(id, ct);
        switch (invoice?.Phase)
        {
            case DocumentPhase.Draft:
                return;
            case DocumentPhase.Issued:
                order.InvoiceNumber = invoice.Number;
                return;
            default:
                // deleted as a draft, or taken back completely
                (order.InvoiceId, order.InvoiceNumber, order.Status) = (null, null, ServiceOrderStatus.Done);
                await PublishAsync(db, order, await db.ServiceOrderItem.AsNoTracking().Where(i => i.OrderId == order.Id).OrderBy(i => i.WorkDate).ThenBy(i => i.Id).ToListAsync(ct), ServiceEvents.Updated, ct);
                return;
        }
    }
}

/// <summary>An invoice that names an order (<see cref="ServiceBillingService.OtherInvoiceAsync(ServiceOrderDto, CancellationToken)"/>).</summary>
/// <param name="Id">The invoice or its draft.</param>
/// <param name="Number">Its number; null for a draft.</param>
public sealed record ServiceInvoiceRef(Guid Id, string? Number);

/// <summary>What the module invoicing and the document core tell: every news only says which invoice to look at, so twice, late and in any order come to the same.</summary>
internal sealed class ServiceBillingHandler(ServiceBillingService billing) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Type == DocumentEvents.Deleted
            ? envelope.DataAs<DocumentDeletedEvent>() is { TypeId: InvoicingDocuments.Invoice } deleted ? billing.FollowAsync(deleted.AppId, ct) : Task.CompletedTask
            : billing.FollowAsync(envelope.DataAs<InvoiceEvent>().AppId, ct);
    }
}
