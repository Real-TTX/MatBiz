using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Sales;

namespace MatBiz.Tests.Sales;

/// <summary>The ways of quotes and orders, on the two declarations (port of generation 2's <c>SalesRulesTests</c>).</summary>
public sealed class SalesFlowTests
{
    [Fact]
    public void Quotes_and_orders_have_their_own_ways()
    {
        var quote = SalesModule.Quote.Flow;
        Assert.Equal([QuoteActions.Send], Actions(quote, QuoteStates.Draft));
        Assert.Equal([QuoteActions.Accept, QuoteActions.Reject], Actions(quote, QuoteStates.Sent));
        Assert.Empty(Actions(quote, QuoteStates.Accepted));
        Assert.Empty(Actions(quote, QuoteStates.Rejected));

        var order = SalesModule.SalesOrder.Flow;
        Assert.Equal([OrderActions.Confirm, OrderActions.Cancel], Actions(order, OrderStates.Open));
        Assert.Equal([OrderActions.Complete, OrderActions.Cancel], Actions(order, OrderStates.Confirmed));

        // what is delivered says the delivery notes: the order can only be completed then (W-02)
        Assert.All([OrderStates.PartlyDelivered, OrderStates.Delivered], s => Assert.Equal([OrderActions.Complete], Actions(order, s)));
        Assert.Empty(Actions(order, OrderStates.Completed));
        Assert.Empty(Actions(order, OrderStates.Cancelled));

        // only the first state of each can be changed; a rejection may say why, a cancellation must
        Assert.Equal([QuoteStates.Draft, OrderStates.Open], SalesModule.Quote.States.Concat(SalesModule.SalesOrder.States).Where(s => s.Phase == DocumentPhase.Draft).Select(s => s.Key));
        Assert.True(quote.Find(QuoteStates.Sent, QuoteActions.Reject) is { RequiresReason: false, OffersReason: true });

        // a delivery note is issued and taken back, nothing else (W-02)
        var delivery = SalesModule.Delivery.Flow;
        Assert.Equal([DeliveryActions.Issue], Actions(delivery, DeliveryStates.Draft));
        Assert.Equal([DeliveryActions.Cancel], Actions(delivery, DeliveryStates.Issued));
        Assert.Empty(Actions(delivery, DeliveryStates.Cancelled));
        Assert.True(delivery.Find(DeliveryStates.Issued, DeliveryActions.Cancel) is { RequiresReason: true, Effect: DocumentEffect.Cancel });
        Assert.All([OrderStates.Open, OrderStates.Confirmed], s => Assert.True(order.Find(s, OrderActions.Cancel) is { RequiresReason: true, Effect: DocumentEffect.Cancel }));
    }

    [Fact]
    public void Each_step_needs_the_right_of_its_type()
    {
        string RightOf(Kernel.Documents.DocumentTypeDefinition type, string state, string action) => type.PermissionOf(type.Flow.Find(state, action)!);
        Assert.Equal(SalesModule.QuotesIssue, RightOf(SalesModule.Quote, QuoteStates.Draft, QuoteActions.Send));
        Assert.Equal(SalesModule.QuotesWrite, RightOf(SalesModule.Quote, QuoteStates.Sent, QuoteActions.Accept));
        Assert.Equal(SalesModule.QuotesWrite, RightOf(SalesModule.Quote, QuoteStates.Sent, QuoteActions.Reject));
        Assert.Equal(SalesModule.OrdersIssue, RightOf(SalesModule.SalesOrder, OrderStates.Open, OrderActions.Confirm));
        Assert.Equal(SalesModule.OrdersWrite, RightOf(SalesModule.SalesOrder, OrderStates.Confirmed, OrderActions.Complete));
        Assert.Equal(SalesModule.OrdersWrite, RightOf(SalesModule.SalesOrder, OrderStates.Confirmed, OrderActions.Cancel));
        Assert.Equal((SalesModule.QuotesWrite, SalesModule.OrdersWrite), (SalesModule.Quote.DeletePermission, SalesModule.SalesOrder.DeletePermission));
    }

    private static IEnumerable<string> Actions(DocumentFlow flow, string state) => flow.Allowed(state).Select(t => t.Action);
}
