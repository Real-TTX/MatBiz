using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Events;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// What the payments say about an invoice (<c>payments.item.changed</c>, V-10) becomes its balance and its state. The event is the state, not the change,
/// and carries a number that rises: twice or in another order changes nothing (<see cref="InvoiceService.ApplyBalanceAsync"/>).
/// </summary>
internal sealed class BalanceHandler(InvoiceService invoices) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var item = envelope.DataAs<OpenItemEvent>();
        await invoices.ApplyBalanceAsync(item.DocumentAppId, new BalanceInput(item.Paid, item.Sequence, item.PaidDate, item.DunningLevel, item.Settled), ct);
    }
}
