using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing.Business;
using MatBiz.Reports.Business;
using MatBiz.Reports.Models;

namespace MatBiz.Tests.Reports;

/// <summary>The single values of a document add up to its net amount, to the cent, whatever its lines, discount, prices and tax: over many generated documents, without a database.</summary>
public sealed class FactNetTests
{
    private const int Count = 3000;

    private static readonly DateOnly Day = new(2026, 6, 15);

    [Fact]
    public void The_values_of_an_invoice_add_up_to_its_net_amount()
    {
        var random = new Random(20260615);
        var (discounted, gross, zero) = (0, 0, 0);
        for (var i = 0; i < Count; i++)
        {
            var credit = i % 5 == 0;
            var document = Document(random, credit ? InvoicingDocuments.CreditNote : InvoicingDocuments.Invoice, credit ? DocumentKind.Cancellation : DocumentKind.Regular);
            var step = RevenueSource.Of(InvoiceEvents.Of(document, []), cancelled: i % 7 == 0);

            Assert.Equal(document.Totals.Net, step.Facts.Sum(f => f.Amount));
            Assert.Equal(document.Id, step.DocumentId);
            Assert.Equal(step.Facts.Count, step.Facts.Select(f => f.Part).Distinct().Count());
            Assert.All(step.Facts, f => Assert.Equal((FactKind.Revenue, Day, "EUR", document.Id), (f.Kind, f.FactDate, f.Currency, f.DocumentAppId)));

            // per tax case and rate too, the ground of the view by tax case
            foreach (var tax in document.Totals.TaxLines)
            {
                Assert.Equal(tax.Net, step.Facts.Where(f => f.TaxCase == tax.TaxCase && f.TaxPercent == tax.Percent).Sum(f => f.Amount));
            }

            // an invoice counts once, a credit note never; every value of one says whether it still stands
            Assert.Equal(credit ? 0 : 1, step.Facts.Sum(f => f.Documents));
            Assert.All(step.Facts, f => Assert.Equal(!credit && i % 7 != 0, f.Stands));
            discounted += document.Totals.Discount != 0m ? 1 : 0;
            gross += document.PriceMode == PriceMode.Gross ? 1 : 0;
            zero += document.Totals.TaxLines.Any(t => t.Percent == 0m) ? 1 : 0;
        }

        // the documents were what they should be: many with a discount, with prices including tax, with a fee without tax
        Assert.True(discounted > Count / 4 && gross > Count / 4 && zero > Count / 4, $"{discounted} {gross} {zero}");
    }

    [Fact]
    public void The_values_of_an_order_add_up_to_its_net_amount_and_a_cancelled_one_to_zero()
    {
        var random = new Random(7);
        for (var i = 0; i < Count; i++)
        {
            var order = Document(random, SalesDocuments.Order, DocumentKind.Regular);
            var made = OrderSource.Of(order, Day, Fact.Made);
            var back = OrderSource.Of(order, Day.AddDays(3), Fact.TakenBack);
            Assert.Equal(order.Totals.Net, made.Sum(f => f.Amount));
            Assert.Equal(0m, made.Concat(back).Sum(f => f.Amount));
            Assert.Equal(0m, made.Concat(back).Sum(f => f.Quantity));
        }
    }

    [Fact]
    public void What_no_line_has_stands_in_a_part_of_its_own()
    {
        var invoice = new InvoiceEvent
        {
            AppId = Guid.NewGuid(), TypeId = InvoicingDocuments.Invoice, Kind = DocumentKind.Regular, State = "open", InvoiceDate = Day, Currency = "EUR", Net = 100.01m,
            Lines = [new InvoiceEventLine { LineAppId = Guid.NewGuid(), Position = 1, Name = "Kabel", Quantity = 1m, Net = 100m }],
        };
        var facts = RevenueSource.Of(invoice, false).Facts;
        Assert.Equal([(0, 0.01m, (short)1), (1, 100m, (short)0)], facts.Select(f => (f.Part, f.Amount, f.Documents)));

        // an invoice without a line still counts as one
        var empty = Assert.Single(RevenueSource.Of(invoice with { Net = 0m, Lines = [] }, false).Facts);
        Assert.Equal((0, 0m, (short)1), (empty.Part, empty.Amount, empty.Documents));

        // a name longer than its column is cut, not refused
        var line = invoice.Lines[0] with { Name = new string('x', 1000), ItemNumber = new string('9', 500) };
        var cut = RevenueSource.Of(invoice with { ContactName = new string('y', 1000), Net = 100m, Lines = [line] }, false).Facts.Single();
        Assert.Equal((300, 100, 300), (cut.ItemName!.Length, cut.ItemNumber!.Length, cut.ContactName!.Length));

        // and never through the middle of an emoji: the database refuses half a character
        var smile = RevenueSource.Of(invoice with { Net = 100m, Lines = [line with { Name = new string('x', 299) + "\U0001F600 und mehr", ItemNumber = new string('9', 98) + "\U0001F600 und mehr" }] }, false).Facts.Single();
        Assert.Equal((new string('x', 299), new string('9', 98) + "\U0001F600"), (smile.ItemName, smile.ItemNumber));
    }

    /// <summary>A document with one to twelve lines in up to four tax cases, half of them with a discount, a third with prices including tax.</summary>
    private static DocumentDto Document(Random random, string type, DocumentKind kind)
    {
        (string Case, decimal Percent, TaxCategory Category)[] cases = [("taxable", 19m, TaxCategory.S), ("taxable", 7m, TaxCategory.S), ("exempt", 0m, TaxCategory.E), ("outside-scope", 0m, TaxCategory.O)];
        var mode = random.Next(3) == 0 ? PriceMode.Gross : PriceMode.Net;
        var sign = kind == DocumentKind.Cancellation ? -1m : 1m;
        var lines = new List<DocumentLineDto>();
        var amounts = new List<DocumentAmount>();
        for (var i = random.Next(1, 13); i > 0; i--)
        {
            var tax = cases[random.Next(cases.Length)];
            var quantity = sign * (random.Next(4) == 0 ? random.Next(1, 9999) / 1000m : random.Next(1, 40));
            var price = random.Next(1, 200000) / (random.Next(2) == 0 ? 100m : 10000m);

            // a line below zero: what was paid down already, or a fee given back
            price = random.Next(8) == 0 ? -price / 10m : price;
            var discount = random.Next(3) == 0 ? random.Next(1, 5000) / 100m : 0m;
            var amount = DocumentMath.LineAmount(quantity, price, discount);
            lines.Add(new DocumentLineDto
            {
                Id = Guid.NewGuid(), Position = lines.Count + 1, Kind = DocumentLineKind.Item, Name = "Position " + lines.Count, Quantity = quantity, UnitPrice = price, DiscountPercent = discount,
                TaxCase = tax.Case, TaxPercent = tax.Percent, Amount = amount,
            });
            amounts.Add(new DocumentAmount(new TaxDecision(tax.Case, null, tax.Percent, tax.Category, null, null, false), amount));
        }

        var rebate = random.Next(4) switch
        {
            0 => DocumentDiscount.OfPercent(random.Next(1, 3000) / 100m),
            1 when kind == DocumentKind.Regular && amounts.Sum(a => a.Amount) > 1m => DocumentDiscount.OfAmount(Math.Round(amounts.Sum(a => a.Amount) * random.Next(1, 30) / 100m, 2)),
            _ => DocumentDiscount.None,
        };
        var totals = DocumentMath.Totals(amounts, mode, rebate);
        return new DocumentDto
        {
            Id = Guid.NewGuid(), TypeId = type, State = "open", Kind = kind, Number = "RE-1", DocumentDate = Day, Currency = "EUR", PriceMode = mode, Lines = lines,
            Totals = new DocumentTotalsDto(
                totals.LinesTotal, totals.Discount, totals.Net, totals.Tax, totals.Gross,
                [.. totals.TaxLines.Select(t => new DocumentTaxLineDto(t.CaseKey, t.Percent, t.Category, t.Net, t.Tax, t.Gross, t.SelfAssessedTax, t.CaseKey))], null) { Payable = totals.Gross },
        };
    }
}
