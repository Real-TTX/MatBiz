using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Numbers;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The supplier invoices of „Klangwerk HiFi GmbH" (W-04) on the orders of <see cref="PurchasingDemo"/>: one that is paid in part and late, one that is
/// paid with cash discount, one that falls due, and two e-invoices that came in: one names an order whose goods are not there and has another price, the other is from a
/// supplier nobody has entered yet. It writes only into a company without supplier invoices.
/// </summary>
internal sealed class SupplierInvoiceDemo(
    IncomingInvoiceService invoices, PayablesService payables, IDocuments documents, IDocumentEditor editor, NumberRangeService ranges) : IDemoData
{
    /// <summary>The number of the last supplier invoice of the demo that is approved.</summary>
    public const long LastInvoice = 43;

    /// <summary>The number the supplier gave the invoice that names an order without goods.</summary>
    public const string Unexpected = "HVS-24263";

    /// <summary>The supplier that is no contact yet.</summary>
    public const string Unknown = "Stadtwerke Alsterbogen GmbH";

    /// <summary>After the orders and goods receipts (260).</summary>
    public int Order => 265;

    public string Key => "purchasing.invoices";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId(PurchasingDemo.ReceivedKey) is not { } received || context.FindAppId(PurchasingDemo.PartlyKey) is not { } partly
            || context.FindAppId(PurchasingDemo.ExpectedKey) is not { } expected || context.FindAppId("contacts." + PurchasingDemo.Neighbour) is not { } neighbour
            || (await documents.ListAsync(new DocumentQuery(PurchasingDocuments.Invoice), ct)).Total > 0)
        {
            return;
        }

        // approved in the order of their dates; numbers count per year, and the last one is always of this year
        DateOnly Ago(int days) => context.Ago(days);
        var lastDate = context.AgoThisYear(1);
        await ranges.SetNextAsync(PurchasingDocuments.Invoice, context.FirstNumber(LastInvoice, Ago(20), Ago(6), lastDate), ct);

        // work without an order, captured by hand; a part is paid, the rest is late
        var input = await editor.NewAsync(PurchasingDocuments.Invoice, ct: ct) with { DocumentDate = Ago(20) };
        input = await editor.ApplyContactAsync(PurchasingDocuments.Invoice, input, neighbour, ct: ct);
        var late = await documents.CreateAsync(PurchasingDocuments.Invoice, input with
        {
            SupplyDate = Ago(22),
            DueDate = Ago(6),
            Fields = With(input.Fields, (PurchasingDocuments.ExternalNumber, "2611-88"), (PurchasingDocuments.ReceivedDate, Iso(Ago(18)))),
            Lines =
            [
                new DocumentLineInput
                {
                    Id = Guid.CreateVersion7(), Name = "Beleuchtung im Vorf\u00fchrraum erneuert", Quantity = 4m, Unit = "Std", UnitPrice = 62m,
                    Fields = With(null, (PurchasingDocuments.CostCategory, "services")),
                },
            ],
        }, ct);
        late = await invoices.ApproveAsync(late.Id, null, late.Revision, ct);
        await payables.PayAsync(late.Id, new SupplierPaymentInput { Date = Ago(8), Amount = 150m, Method = "transfer", Reference = "2611-88" }, ct);

        // paid with cash discount, two days before its end
        var order = await OrderAsync(received, ct);
        var paid = await ImportAsync(
            new DemoPaper("HVS-24188", PurchasingDemo.Wholesaler, "Landsberger Stra\u00dfe 101", "80339", "M\u00fcnchen", "143/237/81205", "DE02120300000000202051", Ago(6), Ago(6), Ago(6).AddDays(30))
            {
                Order = order.Number, Terms = "#SKONTO#TAGE=10#PROZENT=2.00#", Lines = [.. order.Lines.Select(l => new DemoPaperLine(l.Name, l.Quantity, l.UnitPrice, "HVS-4711"))],
            },
            Ago(5), ct);
        paid = await invoices.ApproveAsync(paid.Id, null, paid.Revision, ct);
        var discount = Math.Round(paid.Totals.Payable * 0.02m, 2, MidpointRounding.AwayFromZero);
        await payables.PayAsync(paid.Id, new SupplierPaymentInput { Date = Ago(2), Amount = paid.Totals.Payable - discount, CashDiscount = discount, Method = "transfer", Reference = "HVS-24188" }, ct);

        // half of the order came, that half is billed and falls due
        order = await OrderAsync(partly, ct);
        var due = await ImportAsync(
            new DemoPaper("NA-7731", PurchasingDemo.Dealer, "Hafenstra\u00dfe 4", "28217", "Bremen", "60/118/04217", "DE89370400440532013000", lastDate, lastDate, context.Today.AddDays(5))
            {
                VatId = "DE811569863", Order = order.Number, Lines = [new DemoPaperLine(order.Lines[0].Name, 2m, order.Lines[0].UnitPrice, "NA-PS-300")],
            },
            context.Today, ct);
        await invoices.ApproveAsync(due.Id, null, due.Revision, ct);

        // what came in and waits for somebody: goods that are not there at another price, and power from a supplier nobody knows
        order = await OrderAsync(expected, ct);
        await ImportAsync(
            new DemoPaper(Unexpected, PurchasingDemo.Wholesaler, "Landsberger Stra\u00dfe 101", "80339", "M\u00fcnchen", "143/237/81205", "DE02120300000000202051", lastDate, lastDate, lastDate.AddDays(30))
            {
                Order = order.Number, Lines = [new DemoPaperLine(order.Lines[0].Name, order.Lines[0].Quantity, order.Lines[0].UnitPrice + 0.5m, "HVS-2250"), .. order.Lines.Skip(1).Select(l => new DemoPaperLine(l.Name, l.Quantity, l.UnitPrice, "HVS-6300"))],
            },
            context.Today, ct);
        await ImportAsync(
            new DemoPaper("2026-118834", Unknown, "Am Wasserwerk 3", "22299", "Hamburg", "48/760/01133", "DE75512108001245126199", Ago(2), Ago(4), Ago(2).AddDays(14))
            {
                Lines = [new DemoPaperLine("Strom Speicherstra\u00dfe 12", 1240m, 0.2985m, null, "KWH"), new DemoPaperLine("Grundpreis", 1m, 24.90m, null, "MON")],
            },
            context.Today, ct);
    }

    private async Task<DocumentDto> OrderAsync(Guid id, CancellationToken ct) => await documents.GetAsync(id, ct) ?? throw new InvalidOperationException($"The order {id} of the demo is gone.");

    /// <summary>Takes the file in as if it came by the page, on the day <paramref name="received"/>.</summary>
    private async Task<DocumentDto> ImportAsync(DemoPaper paper, DateOnly received, CancellationToken ct)
    {
        var content = paper.Xml();
        var draft = (await invoices.ImportAsync(new FileUpload(paper.Number + ".xml", content.LongLength, new MemoryStream(content, writable: false)), ct: ct)).Document;
        var input = DocumentInputs.From(draft);
        return await documents.UpdateAsync(draft.Id, input with { Fields = With(input.Fields, (PurchasingDocuments.ReceivedDate, Iso(received))) }, draft.Revision, ct);
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Dictionary<string, JsonElement> With(IReadOnlyDictionary<string, JsonElement>? fields, params (string Key, string Value)[] more)
    {
        var all = new Dictionary<string, JsonElement>(fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        foreach (var (key, value) in more)
        {
            all[key] = JsonSerializer.SerializeToElement(value);
        }

        return all;
    }

    /// <summary>A line of a <see cref="DemoPaper"/>.</summary>
    private sealed record DemoPaperLine(string Name, decimal Quantity, decimal Price, string? Sku, string Unit = "H87")
    {
        public decimal Net => Math.Round(Quantity * Price, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>The invoice of a supplier as its program would send it: an XRechnung (CII) at the standard rate, written here only for the demo.</summary>
    private sealed record DemoPaper(string Number, string Seller, string Street, string PostalCode, string City, string TaxNumber, string Iban, DateOnly Date, DateOnly Supply, DateOnly Due)
    {
        private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

        private const decimal Percent = 19m;

        public string? VatId { get; init; }

        public string? Order { get; init; }

        public string? Terms { get; init; }

        public IReadOnlyList<DemoPaperLine> Lines { get; init; } = [];

        public byte[] Xml()
        {
            var net = Lines.Sum(l => l.Net);
            var tax = Math.Round(net * Percent / 100m, 2, MidpointRounding.AwayFromZero);
            var us = DemoContext.Klangwerk;
            var document = new XDocument(
                new XDeclaration("1.0", "UTF-8", null),
                new XElement(Rsm + "CrossIndustryInvoice",
                    new XAttribute(XNamespace.Xmlns + "rsm", Rsm), new XAttribute(XNamespace.Xmlns + "ram", Ram), new XAttribute(XNamespace.Xmlns + "udt", Udt),
                    new XElement(Rsm + "ExchangedDocumentContext", Part("GuidelineSpecifiedDocumentContextParameter", Part("ID", "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0"))),
                    new XElement(Rsm + "ExchangedDocument", Part("ID", Number), Part("TypeCode", "380"), Part("IssueDateTime", Day(Date))),
                    new XElement(Rsm + "SupplyChainTradeTransaction",
                        Lines.Select((line, i) => Part("IncludedSupplyChainTradeLineItem",
                            Part("AssociatedDocumentLineDocument", Part("LineID", i + 1)),
                            Part("SpecifiedTradeProduct", line.Sku is null ? null : Part("SellerAssignedID", line.Sku), Part("Name", line.Name)),
                            Part("SpecifiedLineTradeAgreement", Part("NetPriceProductTradePrice", Part("ChargeAmount", line.Price))),
                            Part("SpecifiedLineTradeDelivery", new XElement(Ram + "BilledQuantity", new XAttribute("unitCode", line.Unit), line.Quantity)),
                            Part("SpecifiedLineTradeSettlement", Tax(), Part("SpecifiedTradeSettlementLineMonetarySummation", Part("LineTotalAmount", line.Net))))),
                        Part("ApplicableHeaderTradeAgreement",
                            Part("SellerTradeParty", Part("Name", Seller), Address(PostalCode, Street, City), Registration("FC", TaxNumber), VatId is null ? null : Registration("VA", VatId)),
                            Part("BuyerTradeParty", Part("Name", us.Name), Address(us.PostalCode, us.Street, us.City), Registration("VA", us.VatId)),
                            Order is null ? null : Part("BuyerOrderReferencedDocument", Part("IssuerAssignedID", Order))),
                        Part("ApplicableHeaderTradeDelivery", Part("ActualDeliverySupplyChainEvent", Part("OccurrenceDateTime", Day(Supply)))),
                        Part("ApplicableHeaderTradeSettlement",
                            Part("InvoiceCurrencyCode", "EUR"),
                            Part("SpecifiedTradeSettlementPaymentMeans", Part("TypeCode", "58"), Part("PayeePartyCreditorFinancialAccount", Part("IBANID", Iban))),
                            Part("ApplicableTradeTax", Part("CalculatedAmount", tax), Part("TypeCode", "VAT"), Part("BasisAmount", net), Part("CategoryCode", "S"), Part("RateApplicablePercent", Percent)),
                            Part("SpecifiedTradePaymentTerms", Terms is null ? null : Part("Description", Terms), Part("DueDateDateTime", Day(Due))),
                            Part("SpecifiedTradeSettlementHeaderMonetarySummation",
                                Part("LineTotalAmount", net), Part("TaxBasisTotalAmount", net), new XElement(Ram + "TaxTotalAmount", new XAttribute("currencyID", "EUR"), tax),
                                Part("GrandTotalAmount", net + tax), Part("DuePayableAmount", net + tax))))));
            using var stream = new MemoryStream();
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true))
            {
                document.Save(writer);
            }

            return stream.ToArray();
        }

        private static XElement Part(string name, params object?[] content) => new(Ram + name, content);

        private static XElement Day(DateOnly day) => new(Udt + "DateTimeString", new XAttribute("format", "102"), day.ToString("yyyyMMdd", CultureInfo.InvariantCulture));

        private static XElement Tax() => Part("ApplicableTradeTax", Part("TypeCode", "VAT"), Part("CategoryCode", "S"), Part("RateApplicablePercent", Percent));

        private static XElement Registration(string scheme, string id) => Part("SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", scheme), id));

        private static XElement Address(string postalCode, string street, string city) =>
            Part("PostalTradeAddress", Part("PostcodeCode", postalCode), Part("LineOne", street), Part("CityName", city), Part("CountryID", "DE"));
    }
}
