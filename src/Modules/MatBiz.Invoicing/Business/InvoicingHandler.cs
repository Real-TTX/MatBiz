using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Data;
using MatBiz.Invoicing.Models;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// What follows from the transitions of invoices and credit notes, in the transaction of the core: what is open of the invoice
/// (<see cref="InvoiceBalance"/>), its state and the events. The credit notes of an invoice are counted here and nowhere else; the payments come
/// through <see cref="InvoiceService.ApplyBalanceAsync"/>.
/// </summary>
internal sealed class InvoicingHandler(IServiceProvider services, IDocuments documents, ICompanyClock clock) : IDocumentTypeHandler
{
    public async Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var document = context.Document;
        var origins = await documents.OriginsAsync([document.Id], ct);
        if (context.Type.Id == InvoicingDocuments.CreditNote)
        {
            if (context.Transition.Effect == DocumentEffect.Issue)
            {
                context.Publish(InvoicingEvents.CreditNoteIssued, InvoiceEvents.Of(document, origins, reason: context.Reason));
            }

            return;
        }

        if (context.Transition.Effect == DocumentEffect.Issue)
        {
            await using var db = await services.JoinAsync<InvoicingDbContext>(context.Connection, context.Transaction, ct);
            var balance = new InvoiceBalance
            {
                InvoiceAppId = document.Id,
                Currency = document.Currency,
                DueDate = document.DueDate,
                Payable = document.Totals.Payable,
            };
            balance.Settle(await clock.TodayAsync(ct));
            db.Add(balance);
            await db.SaveChangesAsync(ct);
            var issued = InvoiceEvents.Of(document, origins);
            context.Publish(InvoicingEvents.InvoiceIssued, issued);

            // an invoice of nothing owes nothing: it is paid the moment it is issued
            if (StateOf(balance) == InvoiceStates.Paid)
            {
                context.MoveTo(InvoiceStates.Paid);
                context.Publish(InvoicingEvents.InvoicePaid, issued with { State = InvoiceStates.Paid });
            }
        }
        else if (document.Phase == DocumentPhase.Cancelled)
        {
            // everything was taken back: nothing is owed, whatever the cash rounding of single credit notes left over; what was paid is to be given back
            await using var db = await services.JoinAsync<InvoicingDbContext>(context.Connection, context.Transaction, ct);
            var balance = await db.InvoiceBalance.SingleAsync(b => b.InvoiceAppId == document.Id, ct);
            balance.Credited = -balance.Payable;
            balance.Settle(await clock.TodayAsync(ct));
            await db.SaveChangesAsync(ct);
            context.Publish(InvoicingEvents.InvoiceCancelled, InvoiceEvents.Of(document, origins, context.Counter, context.Reason));
        }
    }

    /// <summary>
    /// A credit note over a part was issued: the invoice owes that much less. All of them together never raise what it asks for: a deduction goes back
    /// after the goods it belongs to, not before (the issue is refused, the draft stays and no number is used).
    /// </summary>
    /// <exception cref="BizException"><c>credit_note_positive</c>.</exception>
    public async Task OnPartCounteredAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id != InvoicingDocuments.Invoice || context.Counter is not { } counter)
        {
            return;
        }

        var document = context.Document;
        await using var db = await services.JoinAsync<InvoicingDbContext>(context.Connection, context.Transaction, ct);
        var balance = await db.InvoiceBalance.SingleAsync(b => b.InvoiceAppId == document.Id, ct);
        balance.Credited += counter.Totals.Payable;
        if (balance.Credited > 0m)
        {
            throw new BizException("credit_note_positive", "invoicing.Error.CreditNotePositive");
        }

        balance.Settle(await clock.TodayAsync(ct));
        await db.SaveChangesAsync(ct);
        context.Touch();
        var state = StateOf(balance);
        if (state == document.State)
        {
            return;
        }

        context.MoveTo(state);
        if (state == InvoiceStates.Paid)
        {
            context.Publish(InvoicingEvents.InvoicePaid, InvoiceEvents.Of(document with { State = state }, await documents.OriginsAsync([document.Id], ct)));
        }
    }

    /// <summary>
    /// The state of an issued invoice with <paramref name="balance"/>: paid when nothing is open, partially paid when something was paid or settled,
    /// else issued. A credit note alone changes nothing as long as something is open.
    /// </summary>
    internal static string StateOf(InvoiceBalance balance) =>
        balance.OpenAmount <= 0m ? InvoiceStates.Paid
        : balance.PaidAmount + balance.Settled > 0m ? InvoiceStates.PartiallyPaid
        : InvoiceStates.Issued;
}
