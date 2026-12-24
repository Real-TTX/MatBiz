using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The amounts of a supplier invoice as events, readers and payments take them (W-04): per line, per cost category and per tax case and rate, each adding up to
/// the totals of the document to the cent. Pure.
/// </summary>
internal static class SupplierInvoiceFigures
{
    /// <summary>The amounts per tax case and rate.</summary>
    public static IReadOnlyList<TaxAmountDto> Taxes(DocumentDto document) =>
        [.. document.Totals.TaxLines.Select(t => new TaxAmountDto(t.TaxCase, t.Percent, t.Category, t.Net, t.Tax, t.Gross, t.SelfAssessedTax))];

    /// <summary>The same for the cash discount: the parts a payment lowers.</summary>
    public static IReadOnlyList<TaxPart> Parts(DocumentDto document) =>
        [.. document.Totals.TaxLines.Select(t => new TaxPart(t.TaxCase, t.Percent, t.Net, t.Tax, t.Gross))];

    /// <summary>
    /// The item lines with their share of the net amount of their tax group. Where the supplier's own total is further from its lines than rounding makes it, the
    /// lines keep what they give and the rest is a line of its own (<see cref="PurchaseInvoiceEventLine.IsDifference"/>).
    /// </summary>
    /// <param name="document">The invoice.</param>
    /// <param name="orderLines">The line of the order each line is for.</param>
    /// <param name="categories">The names of the cost categories.</param>
    public static IReadOnlyList<PurchaseInvoiceEventLine> Lines(
        DocumentDto document, IReadOnlyDictionary<Guid, Guid>? orderLines = null, IReadOnlyDictionary<string, string>? categories = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var items = InvoiceMatching.Items(document);
        var nets = new Dictionary<Guid, decimal>();
        var differences = new List<PurchaseInvoiceEventLine>();
        var kept = document.Totals.LinesTotal == 0m ? 1m : (document.Totals.LinesTotal - document.Totals.Discount) / document.Totals.LinesTotal;
        var groups = items.Select(l => (l.TaxCase, l.TaxPercent)).Concat(document.Totals.TaxLines.Select(t => ((string?)t.TaxCase, t.Percent))).Distinct();
        foreach (var (taxCase, percent) in groups)
        {
            var lines = items.Where(l => l.TaxCase == taxCase && l.TaxPercent == percent).ToList();
            var tax = document.Totals.TaxLines.FirstOrDefault(t => t.TaxCase == taxCase && t.Percent == percent);
            var net = tax?.Net ?? 0m;
            var own = lines.Sum(l => l.Amount) * kept;
            if (document.PriceMode == PriceMode.Gross && tax?.SelfAssessedTax == 0m)
            {
                own = own * 100m / (100m + percent);
            }

            own = Rounding.Commercial(own);
            var difference = net - own;
            if (lines.Count > 0 && Math.Abs(difference) <= StatedTotals.Tolerance + (0.01m * lines.Count))
            {
                difference = 0m;
            }

            var parts = DocumentMath.SpreadNet(net - difference, [.. lines.Select(l => l.Amount)], document.PriceMode, percent);
            for (var i = 0; i < lines.Count; i++)
            {
                nets[lines[i].Id] = parts[i];
            }

            if (difference != 0m)
            {
                differences.Add(new PurchaseInvoiceEventLine { LineId = Guid.Empty, TaxCase = taxCase, TaxPercent = percent, Net = difference, IsDifference = true });
            }
        }

        return
        [
            .. items.Select(l =>
            {
                var category = PurchaseReader.TextOf(l.Fields, PurchasingDocuments.CostCategory);
                return new PurchaseInvoiceEventLine
                {
                    LineId = l.Id,
                    Position = l.Position,
                    OrderLineId = orderLines is not null && orderLines.TryGetValue(l.Id, out var order) ? order : null,
                    ItemId = l.ItemId,
                    ItemNumber = l.ItemNumber,
                    Name = l.Name,
                    Quantity = l.Quantity,
                    Unit = l.Unit,
                    TaxCase = l.TaxCase,
                    TaxPercent = l.TaxPercent,
                    Net = nets[l.Id],
                    CostCategory = category,
                    CostCategoryName = category is null ? null : categories?.GetValueOrDefault(category) ?? category,
                };
            }),
            .. differences,
        ];
    }

    /// <summary>The amounts per cost category, tax case and rate; per case and rate they add up to the tax lines of the document.</summary>
    public static IReadOnlyList<PurchaseCostDto> Costs(DocumentDto document, IReadOnlyDictionary<string, string>? categories = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var lines = Lines(document, null, categories);
        var costs = new List<PurchaseCostDto>();
        foreach (var tax in document.Totals.TaxLines)
        {
            var groups = lines.Where(l => l.TaxCase == tax.TaxCase && l.TaxPercent == tax.Percent)
                .GroupBy(l => l.CostCategory, StringComparer.Ordinal)
                .Select(g => (Category: g.Key, Name: g.First().CostCategoryName, Net: g.Sum(l => l.Net)))
                .OrderBy(g => g.Category is null).ThenBy(g => g.Category, StringComparer.Ordinal)
                .ToList();
            var taxes = Spread(tax.Tax, tax.Net, [.. groups.Select(g => g.Net)], tax.Percent);
            var owed = Spread(tax.SelfAssessedTax, tax.Net, [.. groups.Select(g => g.Net)], tax.Percent);
            costs.AddRange(groups.Select((g, i) => new PurchaseCostDto(g.Category, g.Name, tax.TaxCase, tax.Percent, g.Net, taxes[i], g.Net + taxes[i], owed[i]))
                .Where(c => c.Net != 0m || c.Tax != 0m || c.SelfAssessedTax != 0m));
        }

        return costs;
    }

    /// <summary>Spreads a tax over parts of its net amount, to the cent; the largest part takes the rest.</summary>
    internal static decimal[] Spread(decimal tax, decimal net, IReadOnlyList<decimal> parts, decimal percent)
    {
        var shares = parts.Select(p => tax == 0m ? 0m : Rounding.Commercial(net == 0m ? p * percent / 100m : p * tax / net)).ToArray();
        if (shares.Length > 0)
        {
            var largest = 0;
            for (var i = 1; i < shares.Length; i++)
            {
                largest = Math.Abs(parts[i]) > Math.Abs(parts[largest]) ? i : largest;
            }

            shares[largest] += tax - shares.Sum();
        }

        return shares;
    }

    /// <summary>
    /// The event of <paramref name="document"/>, which comes from <paramref name="origins"/> (its orders, the invoice it takes back).
    /// </summary>
    public static PurchaseInvoiceEvent EventOf(
        DocumentDto document,
        IEnumerable<DocumentOrigin> origins,
        IReadOnlyList<PurchaseInvoiceEventLine> lines,
        string? state = null,
        string? reason = null,
        OrderLineRef? order = null,
        DocumentDto? counter = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var from = origins.Where(o => o.DocumentId == document.Id).ToList();
        var bought = from.FirstOrDefault(o => !o.IsCountered && o.TypeId == PurchasingDocuments.Order && (order is null || o.Id == order.OrderId));
        var original = from.FirstOrDefault(o => o.IsCountered);
        var totals = document.Totals;
        return new PurchaseInvoiceEvent
        {
            InvoiceId = document.Id,
            TypeId = document.TypeId,
            Kind = document.Kind,
            Number = document.Number,
            ExternalNumber = document.Kind == DocumentKind.Regular ? PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber) : null,
            State = state ?? document.State,
            SupplierId = document.ContactId,
            SupplierNumber = document.Contact?.Number,
            SupplierName = document.Contact?.Name,
            InvoiceDate = document.DocumentDate,
            ReceivedDate = PurchaseReader.Day(document.Fields, PurchasingDocuments.ReceivedDate),
            SupplyDate = document.SupplyDate,
            SupplyDateTo = document.SupplyDateTo,
            DueDate = document.DueDate,
            CashDiscountPercent = totals.CashDiscount?.Percent ?? 0m,
            CashDiscountUntil = totals.CashDiscount?.Until,
            Currency = document.Currency,
            PriceMode = document.PriceMode,
            Net = totals.Net,
            Tax = totals.Tax,
            Gross = totals.Gross,
            Rounding = totals.Rounding,
            Prepaid = totals.Prepaid,
            Payable = totals.Payable,
            OrderId = bought?.Id ?? order?.OrderId,
            OrderNumber = bought?.Number,
            CounterOfId = original?.Id ?? document.CounterOfId,
            CounterOfNumber = original?.Number,
            CounterOfDate = original?.DocumentDate,
            CounterId = counter?.Id,
            CounterNumber = counter?.Number,
            Reason = reason,
            OriginalFileId = FileOf(document),
            Taxes = Taxes(document),
            Lines = lines,
        };
    }

    /// <summary>The file a document of the supplier came in with; none for the document that takes one back.</summary>
    public static Guid? FileOf(DocumentDto document) =>
        document.Kind == DocumentKind.Regular && Guid.TryParse(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.OriginalFileId), out var file) ? file : null;
}
