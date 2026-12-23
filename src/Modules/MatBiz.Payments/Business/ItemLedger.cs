using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>An invoice and its credit notes in the open items, held by the running transaction (<see cref="ItemLedger.HoldAsync"/>).</summary>
internal sealed class ItemFamily
{
    private readonly State _before;

    public ItemFamily(OpenItem invoice, IEnumerable<OpenItem> notes)
    {
        Invoice = invoice;
        Notes = [.. notes.OrderBy(n => n.Id)];
        _before = Now;
    }

    /// <summary>The item of the invoice.</summary>
    public OpenItem Invoice { get; }

    /// <summary>The items of its credit notes, the oldest first.</summary>
    public List<OpenItem> Notes { get; }

    /// <summary>All of them, the invoice first.</summary>
    public IEnumerable<OpenItem> Items => Notes.Prepend(Invoice);

    /// <summary>What the invoice shows as open.</summary>
    public decimal Open => Items.Sum(i => i.Open);

    /// <summary>The money received less the money given back.</summary>
    public decimal Paid => Items.Sum(i => i.Paid);

    /// <summary>What was settled without money; what the invoice and its own credit notes settled of each other is not in it.</summary>
    public decimal Settled => Items.Sum(i => i.Discount + i.WrittenOff + i.Offset);

    /// <summary>What the module invoicing has to hear of: it counts the credit notes itself.</summary>
    public bool IsChanged => Now != _before;

    private State Now => new(Paid, Settled, Invoice.DunningLevel, Items.Max(i => i.PaidDate));

    /// <summary>The state for the event.</summary>
    public OpenItemEvent ToEvent() => new()
    {
        DocumentAppId = Invoice.DocumentAppId,
        DocumentNumber = Invoice.DocumentNumber,
        ContactAppId = Invoice.ContactAppId,
        Currency = Invoice.Currency,
        Amount = Invoice.Amount,
        Credited = Notes.Sum(n => n.Amount + n.Rounding),
        Paid = Paid,
        Settled = Settled,
        Open = Open,
        PaidDate = Items.Max(i => i.PaidDate),
        DunningLevel = Invoice.DunningLevel,
        Sequence = Invoice.Sequence,
    };

    private readonly record struct State(decimal Paid, decimal Settled, int Level, DateOnly? PaidDate);
}

/// <summary>
/// The open items and what keeps them right (V-10): items come from what the module invoicing issued (<see cref="FollowAsync"/>), and every booking holds the
/// invoice and all its credit notes in one statement in the order of their ids, then reads (<see cref="HoldAsync"/>), changes, and closes them
/// (<see cref="Close"/>): the credit notes go against their own invoice as far as it is open, and the invoice hears of its new state with a number that rises.
/// </summary>
/// <remarks>
/// What the events guarantee (K-07): at least once, and in the order they were published only as long as none fails, for a failed one is tried again later while the
/// others go on. So no event is taken by its word: each one says which invoice to look at, and <see cref="FollowAsync"/> brings its items to the state invoicing
/// has now. Twice, late or in another order it finds nothing to do, and no table of handled events is needed.
/// </remarks>
internal sealed class ItemLedger(PaymentScope scope)
{
    private PaymentsDbContext Db => scope.Db;

    // ------------------------------------------------------------------------------------------------------------- what invoicing issued

    /// <summary>
    /// Brings the items of an invoice and its credit notes to what the module invoicing has: opens what is missing, offsets the credit notes, and takes note of a
    /// cancellation. Runs as the system; safe to repeat and to run twice at the same moment.
    /// </summary>
    /// <returns>Whether the invoice has an item now: false for a draft, another kind of document or one of another company.</returns>
    public async Task<bool> FollowAsync(Guid invoiceId, CancellationToken ct)
    {
        using var system = scope.Host.RunAs(BizActor.System(scope.RequireCompany()));

        // the invoice first, then its credit notes: one that is cancelled by now has all of them. What is missed comes with its own event
        if (await scope.Invoices.GetAsync(invoiceId, ct) is not { } issued || issued.Invoice.TypeId != InvoicingDocuments.Invoice)
        {
            return false;
        }

        var notes = await scope.Invoices.CreditNotesAsync(invoiceId, ct);
        var today = await scope.TodayAsync(ct);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);

        // a row that is not there yet cannot be held: two that open the same item wait for each other here
        await HoldNameAsync("invoice:" + invoiceId.ToString("N"), ct);
        var found = (await LoadAsync([invoiceId], ct)).ToDictionary(i => i.DocumentAppId);
        if (!found.TryGetValue(invoiceId, out var invoice))
        {
            invoice = NewItem(issued.Invoice);
            Db.Add(invoice);
            Open(invoice, issued.Balance, today);
        }

        // saved one after the other: the item of the invoice has the lowest id of them, so who holds the rows in order meets it first
        await Db.SaveChangesAsync(ct);
        foreach (var note in notes.Where(n => !found.ContainsKey(n.Invoice.AppId)))
        {
            Db.Add(NewItem(note.Invoice));
            await Db.SaveChangesAsync(ct);
        }

        var family = new ItemFamily(invoice, (await Db.OpenItem.Where(i => i.CounterOfAppId == invoiceId).ToListAsync(ct)));
        if (issued.Phase == DocumentPhase.Cancelled && !invoice.Cancelled)
        {
            await CancelAsync(family, today, ct);
        }

        // what the invoice did not hear (the module was switched off before the event arrived) is said again as it was
        var unheard = issued.Balance is { } balance && balance.Sequence < invoice.Sequence && !family.IsChanged;
        Close([family]);
        if (unheard)
        {
            Db.Publish(PaymentsEvents.ItemChanged, 1, family.ToEvent());
        }

        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Catches up with what was issued, credited and cancelled while the module was off: every invoice something is open of there, and every one something is open
    /// of here. An item that is there stays the same one.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        var open = (await scope.Invoices.OpenAsync(ct: ct)).Select(i => i.Invoice.AppId);
        var known = await Db.OpenItem.AsNoTracking().Where(i => i.Open != 0m).Select(i => i.CounterOfAppId ?? i.DocumentAppId).Distinct().ToListAsync(ct);
        foreach (var invoice in open.Union(known).ToList())
        {
            await FollowAsync(invoice, ct);
        }
    }

    /// <summary>The item of a document, opened first when its event did not arrive yet; null for a draft and for one that does not exist.</summary>
    public async Task<OpenItem?> OfDocumentAsync(Guid documentId, CancellationToken ct)
    {
        if (await FindAsync(documentId, ct) is { } known)
        {
            return known;
        }

        var issued = await scope.Invoices.GetAsync(documentId, ct);
        return issued is not null && await FollowAsync(issued.Invoice.CounterOfAppId ?? documentId, ct) ? await FindAsync(documentId, ct) : null;
    }

    private Task<OpenItem?> FindAsync(Guid documentId, CancellationToken ct) => Db.OpenItem.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == documentId, ct);

    private static OpenItem NewItem(InvoiceEvent document)
    {
        var item = new OpenItem
        {
            AppId = Guid.CreateVersion7(),
            DocumentAppId = document.AppId,
            DocumentType = document.TypeId,
            DocumentNumber = document.Number,
            CounterOfAppId = document.CounterOfAppId,
            ContactAppId = document.ContactAppId,
            ContactNumber = document.ContactNumber,
            ContactName = document.ContactName,
            DocumentDate = document.InvoiceDate,
            DueDate = document.DueDate,
            Currency = document.Currency,
            Amount = document.Payable,
            DiscountPercent = document.CashDiscountPercent,
            DiscountUntil = document.CashDiscountUntil,
            Taxes = TaxParts.Write(TaxParts.Of(document.Taxes)),
        };
        item.Settle();
        return item;
    }

    /// <summary>What the invoice has as paid already when its item is opened (the module was not on then) is taken over, and its number goes on from there.</summary>
    private void Open(OpenItem item, InvoiceBalanceDto? balance, DateOnly today)
    {
        if (balance is null || (balance.Sequence == 0 && balance.Paid == 0m && balance.Settled == 0m))
        {
            return;
        }

        item.Sequence = balance.Sequence;
        item.DunningLevel = balance.DunningLevel;
        if (balance.Paid == 0m && balance.Settled == 0m)
        {
            return;
        }

        var payment = new Payment
        {
            AppId = Guid.CreateVersion7(),
            Kind = PaymentKind.Opening,
            PaymentDate = balance.PaidDate ?? today,
            Amount = balance.Paid,
            Currency = item.Currency,
            ContactAppId = item.ContactAppId,
            ContactNumber = item.ContactNumber,
            ContactName = item.ContactName,
        };
        Db.Add(payment);
        if (balance.Paid != 0m)
        {
            Allocate(payment, item, AllocationKind.Payment, balance.Paid);
        }

        if (balance.Settled != 0m)
        {
            Allocate(payment, item, AllocationKind.Offset, balance.Settled);
        }
    }

    /// <summary>
    /// The invoice was taken back completely: nothing is owed, so cash discount and write-offs on it hold no longer (what is left to give back is the money that
    /// came in), and the cents by which rounded credit notes miss the invoice are evened out, as invoicing does.
    /// </summary>
    private async Task CancelAsync(ItemFamily family, DateOnly today, CancellationToken ct)
    {
        var invoice = family.Invoice;
        invoice.Cancelled = true;
        if (family.Notes.Count > 0)
        {
            family.Notes[^1].Rounding -= invoice.Amount + family.Notes.Sum(n => n.Amount + n.Rounding);
        }

        if (invoice.Discount == 0m && invoice.WrittenOff == 0m)
        {
            return;
        }

        var payment = new Payment
        {
            AppId = Guid.CreateVersion7(),
            Kind = PaymentKind.Cancellation,
            PaymentDate = today,
            Currency = invoice.Currency,
            ContactAppId = invoice.ContactAppId,
            ContactNumber = invoice.ContactNumber,
            ContactName = invoice.ContactName,
        };
        Db.Add(payment);
        var gone = await StandingAsync(a => a.OpenItemId == invoice.Id && (a.Kind == AllocationKind.CashDiscount || a.Kind == AllocationKind.WriteOff), ct);
        foreach (var allocation in gone)
        {
            TakeBack(payment, invoice, allocation);
        }

        Db.Publish(PaymentsEvents.PaymentRecorded, 1, PaymentMap.ToEvent(payment, null, null));
    }

    // ------------------------------------------------------------------------------------------------------------- holding and closing

    /// <summary>
    /// Holds the items of <paramref name="invoices"/> and of all their credit notes until the running transaction ends and reads them: one statement, in the order
    /// of their ids, so two bookings over the same invoices wait for each other and never circle.
    /// </summary>
    public async Task<List<ItemFamily>> HoldAsync(IReadOnlyCollection<Guid> invoices, CancellationToken ct)
    {
        var items = await LoadAsync(invoices, ct);
        return [.. items.Where(i => i.CounterOfAppId is null).Select(i => new ItemFamily(i, items.Where(n => n.CounterOfAppId == i.DocumentAppId)))];
    }

    private async Task<List<OpenItem>> LoadAsync(IReadOnlyCollection<Guid> invoices, CancellationToken ct)
    {
        var ids = invoices.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        // EF1003: the schema is the module's own name, never a value of a person; everything else is a parameter
#pragma warning disable EF1003
        await Db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM \"" + Db.DatabaseSchema + "\".\"OpenItem\" WHERE \"CompanyId\" = {0} AND (\"DocumentAppId\" = ANY ({1}) OR \"CounterOfAppId\" = ANY ({1})) ORDER BY \"Id\" FOR NO KEY UPDATE",
            [Db.CurrentCompanyId, ids],
            ct);
#pragma warning restore EF1003
        return await Db.OpenItem.Where(i => ids.Contains(i.DocumentAppId) || (i.CounterOfAppId != null && ids.Contains(i.CounterOfAppId.Value))).OrderBy(i => i.Id).ToListAsync(ct);
    }

    /// <summary>Holds bookings by their keys, the oldest first; always before the items.</summary>
    public async Task HoldPaymentsAsync(IReadOnlyCollection<long> payments, CancellationToken ct)
    {
#pragma warning disable EF1003
        await Db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM \"" + Db.DatabaseSchema + "\".\"Payment\" WHERE \"CompanyId\" = {0} AND \"Id\" = ANY ({1}) ORDER BY \"Id\" FOR NO KEY UPDATE",
            [Db.CurrentCompanyId, payments.ToArray()],
            ct);
#pragma warning restore EF1003
    }

    /// <summary>Holds a dunning letter: who makes its PDF, sends its mail or hears of that mail waits for the others.</summary>
    public async Task HoldNoticeAsync(Guid notice, CancellationToken ct)
    {
#pragma warning disable EF1003
        await Db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM \"" + Db.DatabaseSchema + "\".\"DunningNotice\" WHERE \"CompanyId\" = {0} AND \"AppId\" = {1} FOR NO KEY UPDATE",
            [Db.CurrentCompanyId, notice],
            ct);
#pragma warning restore EF1003
    }

    /// <summary>Lets the running transaction alone work on <paramref name="name"/> in the company; every other one that names it waits.</summary>
    public async Task HoldNameAsync(string name, CancellationToken ct)
    {
        var key = Db.DatabaseSchema + ":" + Db.CurrentCompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + name;
        await Db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>
    /// Ends a booking on <paramref name="families"/>: works out what is open, sends the credit notes against their own invoice as far as that is open, and tells the
    /// invoice its new state (saved with the caller's next save).
    /// </summary>
    public void Close(IReadOnlyCollection<ItemFamily> families)
    {
        foreach (var family in families)
        {
            foreach (var item in family.Items)
            {
                item.Settle();
            }

            foreach (var note in family.Notes)
            {
                var own = SettlementRules.OwnOffset(family.Invoice.Open, note.Open);
                if (own != 0m)
                {
                    family.Invoice.Credited += own;
                    note.Credited -= own;
                    family.Invoice.Settle();
                    note.Settle();
                }
            }

            if (family.IsChanged)
            {
                family.Invoice.Sequence++;
                Db.Publish(PaymentsEvents.ItemChanged, 1, family.ToEvent());
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- allocations

    /// <summary>Books <paramref name="amount"/> on <paramref name="item"/>; cash discount and write-offs carry their parts per tax case and rate.</summary>
    public static Allocation Allocate(Payment payment, OpenItem item, AllocationKind kind, decimal amount)
    {
        var allocation = new Allocation { Payment = payment, OpenItem = item, Kind = kind, Amount = amount };
        if (kind is AllocationKind.CashDiscount or AllocationKind.WriteOff)
        {
            allocation.Taxes = TaxParts.Write(CashDiscountRules.Split(TaxParts.Read(item.Taxes), amount));
        }

        payment.Allocations.Add(allocation);
        Apply(item, kind, amount, payment.PaymentDate);
        return allocation;
    }

    /// <summary>Takes <paramref name="allocation"/> back with <paramref name="payment"/>: the same amounts with the other sign, tax by tax.</summary>
    public static void TakeBack(Payment payment, OpenItem item, Allocation allocation)
    {
        payment.Allocations.Add(new Allocation
        {
            Payment = payment,
            OpenItem = item,
            Kind = allocation.Kind,
            Amount = -allocation.Amount,
            Taxes = TaxParts.Write([.. TaxParts.Read(allocation.Taxes).Select(t => t with { Net = -t.Net, Tax = -t.Tax, Gross = -t.Gross })]),
            ReversesId = allocation.Id,
        });
        Apply(item, allocation.Kind, -allocation.Amount, null);
    }

    /// <summary>The allocations that match and that nothing took back.</summary>
    public Task<List<Allocation>> StandingAsync(System.Linq.Expressions.Expression<Func<Allocation, bool>> which, CancellationToken ct) =>
        Db.Allocation.AsNoTracking().Where(which).Where(a => a.ReversesId == null && !Db.Allocation.Any(r => r.ReversesId == a.Id)).OrderBy(a => a.Id).ToListAsync(ct);

    private static void Apply(OpenItem item, AllocationKind kind, decimal amount, DateOnly? day)
    {
        switch (kind)
        {
            case AllocationKind.Payment:
                item.Paid += amount;
                item.PaidDate = day is null || day < item.PaidDate ? item.PaidDate : day;
                break;
            case AllocationKind.CashDiscount:
                item.Discount += amount;
                break;
            case AllocationKind.WriteOff:
                item.WrittenOff += amount;
                break;
            default:
                item.Offset += amount;
                break;
        }

        item.Settle();
    }
}
