using System.Text;
using System.Xml.Linq;
using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Rendering.Tests;

/// <summary>E-invoices to write and read back: complete for XRechnung, with values as the kernel computes them.</summary>
internal static class EInvoiceSamples
{
    public static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    public static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    public static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    public static EInvoiceParty Seller() => new()
    {
        Name = "Klangwerk HiFi GmbH",
        Address = new EInvoiceAddress("Hauptstrasse 1", null, "68159", "Mannheim", "DE"),
        VatId = "DE123456789",
        TaxNumber = "37/123/45678",
        ContactName = "Mara Klang",
        Phone = "+49 621 123456",
        Email = "mara@klangwerk.example",
        ElectronicAddress = "rechnung@klangwerk.example",
    };

    public static EInvoiceParty Buyer() => new()
    {
        Name = "Stadt Musterhausen",
        Id = "K-0001",
        Address = new EInvoiceAddress("Rathausplatz 1", null, "12345", "Musterhausen", "DE"),
        ContactName = "Kai Kunde",
        ElectronicAddress = "rechnungseingang@musterhausen.example",
    };

    public static EInvoiceLine Line(int position, string name, decimal quantity, decimal price, decimal net, EInvoiceCategory category = EInvoiceCategory.S, decimal percent = 19m, string? unit = "Stk") => new()
    {
        Id = position.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ItemNumber = "A-" + position,
        Name = name,
        Quantity = quantity,
        Unit = unit,
        NetUnitPrice = price,
        Net = net,
        Category = category,
        Percent = percent,
    };

    /// <summary>Two positions at 19 %, 1 300,00 net, 247,00 tax.</summary>
    public static EInvoiceData Standard() => new()
    {
        Number = "RE-2026-0042",
        IssueDate = new DateOnly(2026, 12, 22),
        SupplyDate = new DateOnly(2026, 12, 20),
        DueDate = new DateOnly(2027, 1, 5),
        BuyerReference = "04011000-12345-03",
        OrderReference = "B-77",
        Seller = Seller(),
        Buyer = Buyer(),
        Lines = [Line(1, "Verst\u00e4rker", 2, 500m, 1000m), Line(2, "Einmessen", 3, 100m, 300m, unit: "Std")],
        Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 1300m, 247m)],
        Totals = new EInvoiceTotals(1300m, 0m, 1300m, 247m, 1547m, 1547m),
        PaymentTerms = new EInvoicePaymentTerms("Zahlbar bis 05.01.2027"),
        BankAccounts = [new EInvoiceBankAccount("DE89 3704 0044 0532 0130 00", "COBADEFFXXX", "Commerzbank", "Klangwerk HiFi GmbH")],
    };

    /// <summary>No element without content (PEPPOL-EN16931-R008): every kept file is checked for it.</summary>
    public static void NoEmptyElements(XDocument document) =>
        Assert.DoesNotContain(document.Descendants(), e => !e.HasElements && !e.HasAttributes && string.IsNullOrWhiteSpace(e.Value));

    /// <summary>The XML as a document.</summary>
    public static XDocument Read(byte[] xml) => XDocument.Parse(Encoding.UTF8.GetString(xml));

    /// <summary>
    /// Keeps an e-invoice for the validator of the KoSIT: into the folder of <c>MATBIZ_EINVOICE_OUT</c> when it is set (the CI sends every file
    /// there through the validator, XRechnung and EN 16931 CII alike, and fails on a rejected one).
    /// </summary>
    public static void Keep(string name, byte[] xml)
    {
        NoEmptyElements(Read(xml));
        if (Environment.GetEnvironmentVariable("MATBIZ_EINVOICE_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".xml"), xml);
        }
    }

    /// <summary>Keeps a ZUGFeRD PDF beside them (<c>pdf/</c> under <c>MATBIZ_EINVOICE_OUT</c>), for a check of PDF/A-3 with veraPDF.</summary>
    public static void KeepPdf(string name, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("MATBIZ_EINVOICE_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(Path.Combine(folder, "pdf"));
            File.WriteAllBytes(Path.Combine(folder, "pdf", name + ".pdf"), pdf);
        }
    }
}
