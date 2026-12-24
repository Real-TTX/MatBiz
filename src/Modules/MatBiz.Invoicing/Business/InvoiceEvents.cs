using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Models;
using MatBiz.Kernel.Documents;

namespace MatBiz.Invoicing.Business;

/// <summary>An invoice or a credit note as its events and <see cref="IInvoiceReader"/> say it.</summary>
internal static class InvoiceEvents
{
    /// <summary>
    /// The event of <paramref name="document"/>, which comes from <paramref name="origins"/> (its order, the invoice it takes back); with a cancellation
    /// the credit note <paramref name="counter"/> and the <paramref name="reason"/>.
    /// </summary>
    public static InvoiceEvent Of(DocumentDto document, IEnumerable<DocumentOrigin> origins, DocumentDto? counter = null, string? reason = null)
    {
        var from = origins.Where(o => o.DocumentId == document.Id).ToList();
        var order = from.FirstOrDefault(o => !o.IsCountered && o.TypeId == SalesDocuments.Order);
        var original = from.FirstOrDefault(o => o.IsCountered);
        var totals = document.Totals;
        return new InvoiceEvent
        {
            AppId = document.Id,
            TypeId = document.TypeId,
            Kind = document.Kind,
            Number = document.Number,
            State = document.State,
            ContactAppId = document.ContactId,
            ContactNumber = document.Contact?.Number,
            ContactName = document.Contact?.Name,
            InvoiceDate = document.DocumentDate,
            SupplyDate = document.SupplyDate,
            SupplyDateTo = document.SupplyDateTo,
            DueDate = document.DueDate,
            CashDiscountPercent = totals.CashDiscount?.Percent ?? 0m,
            CashDiscountUntil = totals.CashDiscount?.Until,
            CashDiscountAmount = totals.CashDiscount?.Amount ?? 0m,
            Currency = document.Currency,
            PriceMode = document.PriceMode,
            Net = totals.Net,
            Tax = totals.Tax,
            Gross = totals.Gross,
            Rounding = totals.Rounding,
            Payable = totals.Payable,
            OrderAppId = order?.Id,
            OrderNumber = order?.Number,
            CounterOfAppId = original?.Id ?? document.CounterOfId,
            CounterOfNumber = original?.Number,
            CounterOfDate = original?.DocumentDate,
            CounterAppId = counter?.Id,
            CounterNumber = counter?.Number,
            Reason = reason,
            Taxes = [.. totals.TaxLines.Select(t => new TaxAmountDto(t.TaxCase, t.Percent, t.Category, t.Net, t.Tax, t.Gross, t.SelfAssessedTax))],
            Lines = Lines(document),
        };
    }

    /// <summary>The balance as other modules and the pages see it.</summary>
    public static InvoiceBalanceDto Dto(InvoiceBalance b) =>
        new(b.InvoiceAppId, b.Currency, b.DueDate, b.Payable, b.Credited, b.PaidAmount, b.Settled, b.OpenAmount, b.PaidDate, b.DunningLevel, b.Sequence);

    /// <summary>The item lines, each with its share of the net amount of its tax group.</summary>
    private static List<InvoiceEventLine> Lines(DocumentDto document)
    {
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var nets = new Dictionary<Guid, decimal>();
        foreach (var group in items.GroupBy(l => (l.TaxCase, l.TaxPercent)))
        {
            var lines = group.ToList();
            var net = document.Totals.TaxLines.Where(t => t.TaxCase == group.Key.TaxCase && t.Percent == group.Key.TaxPercent).Sum(t => t.Net);
            var parts = DocumentMath.SpreadNet(net, [.. lines.Select(l => l.Amount)], document.PriceMode, group.Key.TaxPercent);
            for (var i = 0; i < lines.Count; i++)
            {
                nets[lines[i].Id] = parts[i];
            }
        }

        return
        [
            .. items.Select(l => new InvoiceEventLine
            {
                LineAppId = l.Id,
                SourceLineAppId = l.SourceLineId,
                Position = l.Position,
                ItemAppId = l.ItemId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Quantity = l.Quantity,
                Unit = l.Unit,
                TaxCase = l.TaxCase,
                TaxPercent = l.TaxPercent,
                Net = nets[l.Id],
            }),
        ];
    }
}
