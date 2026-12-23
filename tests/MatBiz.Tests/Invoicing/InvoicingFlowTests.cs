using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Invoicing.Models;
using MatBiz.Kernel.Documents;

namespace MatBiz.Tests.Invoicing;

/// <summary>The ways of invoices and credit notes on the two declarations, and the arithmetic of what is open; without a database.</summary>
public sealed class InvoicingFlowTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [Fact]
    public void An_invoice_is_issued_once_and_cancelled_whatever_was_paid_a_credit_note_is_final()
    {
        var invoice = InvoicingModule.Invoice.Flow;
        Assert.Equal([InvoiceActions.Issue], Actions(invoice, InvoiceStates.Draft));
        foreach (var state in new[] { InvoiceStates.Issued, InvoiceStates.PartiallyPaid, InvoiceStates.Paid })
        {
            Assert.Equal([InvoiceActions.Cancel], Actions(invoice, state));
            Assert.True(invoice.Find(state, InvoiceActions.Cancel) is { RequiresReason: true, Effect: DocumentEffect.Counter, To: InvoiceStates.Cancelled });
        }

        Assert.Empty(Actions(invoice, InvoiceStates.Cancelled));

        var credit = InvoicingModule.CreditNote.Flow;
        Assert.Equal([InvoiceActions.Issue], Actions(credit, InvoiceStates.Draft));
        Assert.Empty(Actions(credit, InvoiceStates.Issued));

        // only a draft can be changed, and the open states are the ones money is still expected for
        Assert.Equal([InvoiceStates.Draft, InvoiceStates.Draft], InvoicingModule.Invoice.States.Concat(InvoicingModule.CreditNote.States).Where(s => s.Phase == DocumentPhase.Draft).Select(s => s.Key));
        Assert.Equal([InvoiceStates.Issued, InvoiceStates.PartiallyPaid], InvoiceStates.Open);
    }

    [Fact]
    public void Issuing_and_cancelling_need_the_right_to_issue()
    {
        foreach (var type in new[] { InvoicingModule.Invoice, InvoicingModule.CreditNote })
        {
            Assert.All(type.Transitions, t => Assert.Equal(InvoicingModule.Issue, type.PermissionOf(t)));
            Assert.Equal((InvoicingModule.Read, InvoicingModule.Write, InvoicingModule.Write), (type.ReadPermission, type.WritePermission, type.DeletePermission));
        }
    }

    [Theory]
    [InlineData(100, 0, 0, 0, 100, InvoiceStates.Issued)]
    [InlineData(100, -40, 0, 0, 60, InvoiceStates.Issued)] // a credit note alone is no payment
    [InlineData(100, 0, 30, 0, 70, InvoiceStates.PartiallyPaid)]
    [InlineData(100, 0, 0, 2, 98, InvoiceStates.PartiallyPaid)]
    [InlineData(100, 0, 98, 2, 0, InvoiceStates.Paid)]
    [InlineData(100, -40, 60, 0, 0, InvoiceStates.Paid)]
    [InlineData(100, -40, 100, 0, -40, InvoiceStates.Paid)] // overpaid: shown, not hidden
    [InlineData(0, 0, 0, 0, 0, InvoiceStates.Paid)]
    public void Open_is_the_amount_to_pay_less_credit_notes_payments_and_what_was_settled(decimal payable, decimal credited, decimal paid, decimal settled, decimal open, string state)
    {
        var balance = new InvoiceBalance { Currency = "EUR", Payable = payable, Credited = credited, PaidAmount = paid, Settled = settled };
        balance.Settle(Today);
        Assert.Equal((open, state), (balance.OpenAmount, InvoicingHandler.StateOf(balance)));
        Assert.Equal(open <= 0m ? Today : (DateOnly?)null, balance.PaidDate);
    }

    [Fact]
    public void The_day_nothing_was_open_any_more_stays_until_something_is_open_again()
    {
        var balance = new InvoiceBalance { Currency = "EUR", Payable = 100m, PaidAmount = 100m };
        balance.Settle(Today);
        balance.Credited = -10m;
        balance.Settle(Today.AddDays(5));
        Assert.Equal((-10m, Today), (balance.OpenAmount, balance.PaidDate));

        // the payment bounced
        balance.PaidAmount = 0m;
        balance.Settle(Today.AddDays(9));
        Assert.Equal((90m, (DateOnly?)null), (balance.OpenAmount, balance.PaidDate));
    }

    [Fact]
    public void Overdue_is_an_open_amount_after_its_day()
    {
        InvoiceBalanceDto Of(decimal open, DateOnly? due) => new(Guid.NewGuid(), "EUR", due, 100m, 0m, 100m - open, 0m, open, null, 0, 0);
        Assert.True(Of(1m, Today.AddDays(-1)).IsOverdue(Today));
        Assert.False(Of(1m, Today).IsOverdue(Today)); // the day itself is in time
        Assert.False(Of(0m, Today.AddDays(-1)).IsOverdue(Today));
        Assert.False(Of(-1m, Today.AddDays(-1)).IsOverdue(Today));
        Assert.False(Of(1m, null).IsOverdue(Today));
    }

    private static IEnumerable<string> Actions(DocumentFlow flow, string state) => flow.Allowed(state).Select(t => t.Action);
}
