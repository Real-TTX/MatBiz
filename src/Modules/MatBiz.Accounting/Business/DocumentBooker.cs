using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Modules;

namespace MatBiz.Accounting.Business;

/// <summary>
/// Books what other modules tell of. The event says which record; what is booked is read from its module, so one that comes twice, late or in another order books the same, once. The invoices a payment
/// pays are booked with it when their own event is still on its way.
/// </summary>
internal sealed class DocumentBooker(AccountingScope scope, LedgerSources sources, Booker booker) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (await scope.BooksAsync(ct) is not { AutoPost: true })
        {
            return;
        }

        switch (envelope.Type)
        {
            case InvoicingEvents.InvoiceIssued or InvoicingEvents.CreditNoteIssued:
                var invoice = envelope.DataAs<InvoiceEvent>().AppId;
                await BookAsync(await sources.InvoicesAsync([invoice], ct), LedgerSources.InvoiceKey(invoice));
                break;
            case PaymentsEvents.PaymentRecorded or PaymentsEvents.PaymentReversed:
                var payment = envelope.DataAs<ReceivedPaymentDto>();
                var paid = payment.Allocations.Select(a => a.DocumentAppId).Distinct().ToList();
                string[] keys = [LedgerSources.PaymentKey(payment.Id), LedgerSources.WriteOffKey(payment.Id), LedgerSources.FeeKey(payment.Id)];
                await BookAsync(
                    [.. paid.Count == 0 ? [] : await sources.InvoicesAsync(paid, ct), .. (await sources.PaymentsAsync(payment.Date, payment.Date, ct)).Where(s => keys.Contains(s.Key))], keys[0]);
                break;
            case PurchasingEvents.InvoiceApproved:
                var received = envelope.DataAs<PurchaseInvoiceEvent>();
                await BookAsync([.. (await sources.PurchasesAsync(received.InvoiceDate, received.InvoiceDate, ct)).Where(s => s.ReferenceId == received.InvoiceId)], LedgerSources.PurchaseKey(received.InvoiceId));
                break;
            case PurchasingEvents.PaymentRecorded:
                var recorded = envelope.DataAs<SupplierPaymentBookedEvent>();
                await SupplierAsync(recorded.Id, recorded.Date);
                break;
            case PurchasingEvents.PaymentReversed:
                var reversed = envelope.DataAs<SupplierPaymentEvent>();
                await SupplierAsync(reversed.Id, reversed.Date);
                break;
            case PosEvents.ShiftClosed:
                var shift = envelope.DataAs<PosShiftEvent>().Id;
                await BookAsync(await sources.ShiftAsync(shift, ct), LedgerSources.ShiftKey(shift));
                break;
        }

        async Task SupplierAsync(Guid id, DateOnly day)
        {
            var key = LedgerSources.SupplierPaymentKey(id);
            await BookAsync([.. (await sources.SupplierPaymentsAsync(day, day, ct)).Where(s => s.Key == key)], key);
        }

        Task BookAsync(IReadOnlyList<LedgerSource> records, string about) => booker.BookAsync(records, Asked.ByNobody, envelope, about, ct);
    }
}

/// <summary>Books what no event told of, once a day: one that was lost, and what a module had while it or the books were off.</summary>
internal sealed class LedgerSweep(Booker booker) : IModuleJob
{
    /// <summary>How often.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);

    public Task RunAsync(CancellationToken ct) => booker.SweepAsync(ct);
}
