using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Rendering;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>
/// X-04 from end to end on the server: a company in Vienna and one in Zurich set up their master data and bank account, make a contact, write
/// an invoice to it, issue it and print it; a German company beside them stays as it was. (The payment itself comes with V-10: it takes
/// <see cref="DocumentTotalsDto.Payable"/>.)
/// </summary>
[Collection(DocumentsCollection.Name)]
public sealed class CountryDocumentTests(DocumentsFactory app)
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    [DatabaseFact]
    public async Task A_company_in_vienna_invoices_with_the_austrian_rates_and_notes()
    {
        var company = await CompanyAsync("Wien", new CompanyInput
        {
            Name = "Alpenklang Handels GmbH",
            Street = "Mariahilfer Stra\u00dfe 88",
            PostalCode = "1070",
            City = "Wien",
            Country = "AT",
            VatId = "ATU12345678",
        }, "AT611904300234573201");

        var master = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());
        Assert.Equal(("AT", "EUR", "ATU12345678"), (master.Country, master.Currency, master.VatId));

        // a shop in Graz: 20 % and the new 4.9 % on basic foods
        var shop = await ContactAsync(company, new ContactInput { Name = "Feinkost Huber", IsCustomer = true, IsBusiness = true, Street = "Herrengasse 3", PostalCode = "8010", City = "Graz", Country = "AT", VatId = "ATU87654321" });
        var draft = await BillAsync(company, shop, ("Lautsprecherkabel", 1m, 100m, TaxRateClasses.Standard), ("Bergk\u00e4se", 10m, 2.50m, TaxRateClasses.BasicFood));

        Assert.Equal(("EUR", TaxCaseKeys.Taxable), (draft.Currency, draft.TaxCase));
        Assert.Empty(draft.Problems);
        Assert.Equal([20m, 4.9m], draft.Totals.TaxLines.Select(t => t.Percent));
        Assert.Equal((20.00m, 1.23m, 146.23m, 0m, 146.23m), (draft.Totals.TaxLines[0].Tax, draft.Totals.TaxLines[1].Tax, draft.Totals.Gross, draft.Totals.Rounding, draft.Totals.Payable));

        var issued = await app.IssueAsync(company, draft);
        var print = await StoredPrintAsync(company, issued.Id);
        Assert.Null(print.SwissQrBill);
        Assert.Equal(1, (await PreviewAsync(company, issued.Id)).PageCount);
        Assert.All(print.Totals.TaxLines, t => Assert.Null(t.Label));

        // a business in Munich with a VAT ID: the engine suggests the intra-Community supply, with the Austrian note
        var munich = await ContactAsync(company, new ContactInput { Name = "Studio M\u00fcnchen GmbH", IsCustomer = true, IsBusiness = true, Street = "Ring 1", PostalCode = "80331", City = "M\u00fcnchen", Country = "DE", VatId = "DE318204667" });
        var supply = await BillAsync(company, munich, ("Verst\u00e4rker", 1m, 900m, TaxRateClasses.Standard));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, supply.TaxCase);
        Assert.Empty(supply.Problems);
        Assert.Equal((0m, 900m), (supply.Totals.Tax, supply.Totals.Payable));
        Assert.Equal(TaxTexts.NoteAtIntraEuSupply, Assert.Single(supply.Notes).Key);
    }

    [DatabaseFact]
    public async Task A_company_in_zurich_invoices_in_francs_rounded_to_five_centimes_with_a_qr_bill()
    {
        var company = await CompanyAsync("Zuerich", new CompanyInput
        {
            Name = "Seeklang AG",
            Street = "Bahnhofstrasse 10",
            PostalCode = "8001",
            City = "Z\u00fcrich",
            Country = "CH",
            VatId = "CHE-123.456.789 MWST",
        }, "CH44 3199 9123 0008 8901 2");

        var master = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());
        Assert.Equal(("CH", "CHF", "CHE123456789MWST"), (master.Country, master.Currency, master.VatId));

        var hotel = await ContactAsync(company, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });
        var draft = await BillAsync(company, hotel, ("Beratung", 1m, 100.33m, TaxRateClasses.Standard), ("Zimmer", 2m, 120m, TaxRateClasses.Accommodation));

        // 100.33 at 8.1 % = 8.13, 240.00 at 3.8 % = 9.12; 357.58 to pay as 357.60
        Assert.Equal(("CHF", TaxCaseKeys.Taxable), (draft.Currency, draft.TaxCase));
        Assert.Empty(draft.Problems);
        Assert.Equal([8.1m, 3.8m], draft.Totals.TaxLines.Select(t => t.Percent));
        Assert.Equal((17.25m, 357.58m, 0.02m, 357.60m), (draft.Totals.Tax, draft.Totals.Gross, draft.Totals.Rounding, draft.Totals.Payable));

        // a draft has no payment part: nobody shall pay a draft
        Assert.Equal(1, (await PreviewAsync(company, draft.Id)).PageCount);

        var issued = await app.IssueAsync(company, draft);
        Assert.Equal(357.60m, issued.Totals.Payable);
        var print = await StoredPrintAsync(company, issued.Id);
        Assert.Equal(0.02m, print.Totals.Rounding);
        Assert.All(print.Totals.TaxLines, t => Assert.Equal("MWST", t.Label));
        var bill = print.SwissQrBill!;
        Assert.NotNull(bill);
        Assert.Equal(("CH4431999123000889012", 357.60m, "CHF"), (bill.Account.Replace(" ", string.Empty, StringComparison.Ordinal), bill.Amount, bill.Currency));
        Assert.StartsWith("Seeklang AG", bill.Creditor.Name, StringComparison.Ordinal);
        Assert.Equal(("8001", "Z\u00fcrich", "CH"), (bill.Creditor.PostalCode, bill.Creditor.Town, bill.Creditor.Country));
        Assert.Equal(("Hotel Seeblick", "Luzern"), (bill.Debtor!.Name, bill.Debtor.Town));
        Assert.Equal(SwissQrBills.QrReference(issued.Number!), bill.Reference);
        Assert.Empty(SwissQrBills.Check(bill));
        Assert.StartsWith("SPC\n0200\n1\nCH4431999123000889012\nS\nSeeklang AG Zuerich", SwissQrBills.QrText(bill).Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(2, (await PreviewAsync(company, issued.Id)).PageCount);

        // the same bill as a ZUGFeRD: its XML carries the rounding (BT-114) and the amount to pay of the paper and the QR-bill (BT-115)
        var zugferd = await app.IssueAsync(company, await BillAsync(company, hotel, EInvoiceFormat.Zugferd, ("Beratung", 1m, 100.33m, TaxRateClasses.Standard), ("Zimmer", 2m, 120m, TaxRateClasses.Accommodation)));
        var xml = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocumentOutput>().XmlAsync(zugferd.Id));
        var summary = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(xml.Content)).Descendants()
            .Single(e => e.Name.LocalName == "SpecifiedTradeSettlementHeaderMonetarySummation").Elements().ToDictionary(e => e.Name.LocalName, e => e.Value);
        Assert.Equal(("357.58", "0.02", "357.60"), (summary["GrandTotalAmount"], summary["RoundingAmount"], summary["DuePayableAmount"]));

        // a customer in Germany: an export, with the Swiss note; no EU case exists in Switzerland
        var berlin = await ContactAsync(company, new ContactInput { Name = "Klangraum Berlin GmbH", IsCustomer = true, IsBusiness = true, Street = "Allee 1", PostalCode = "10115", City = "Berlin", Country = "DE", VatId = "DE318204667" });
        var export = await BillAsync(company, berlin, ("Lautsprecher", 1m, 1999.99m, TaxRateClasses.Standard));
        Assert.Equal(TaxCaseKeys.Export, export.TaxCase);
        Assert.Equal((0m, 1999.99m, 2000.00m), (export.Totals.Tax, export.Totals.Gross, export.Totals.Payable));
        Assert.Equal(TaxTexts.NoteChExport, Assert.Single(export.Notes).Key);

        // the cases a contact may name are the Swiss ones
        var cases = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ContactService>().TaxCasesAsync(null));
        Assert.DoesNotContain(cases, c => c.Key == TaxCaseKeys.IntraEuSupply);
        Assert.Contains(cases, c => c is { Key: TaxCaseKeys.SmallBusiness, Name: "Nicht MWST-pflichtig (Art. 10 MWSTG)" });
    }

    [DatabaseFact]
    public async Task The_german_company_beside_them_stays_as_it_was()
    {
        var company = await app.CompanyAsync("Hamburg");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 100.33m));

        Assert.Equal(("EUR", TaxCaseKeys.Taxable), (draft.Currency, draft.TaxCase));
        Assert.Equal((19.06m, 119.39m, 0m, 119.39m), (draft.Totals.Tax, draft.Totals.Gross, draft.Totals.Rounding, draft.Totals.Payable));

        var issued = await app.IssueAsync(company, draft);
        var print = await StoredPrintAsync(company, issued.Id);
        Assert.Null(print.SwissQrBill);
        Assert.Equal(0m, print.Totals.Rounding);
        Assert.Null(Assert.Single(print.Totals.TaxLines).Label);
        Assert.Equal(1, (await PreviewAsync(company, issued.Id)).PageCount);
    }

    /// <summary>A company of its own with <paramref name="master"/> as its master data (the currency left to the country) and one bank account.</summary>
    private async Task<long> CompanyAsync(string name, CompanyInput master, string iban)
    {
        var company = await app.CompanyAsync(name);
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await companies.SaveAsync(current.Id, master with { Name = master.Name + " " + name + Guid.NewGuid().ToString("N")[..4] }, current.Revision);
            await companies.SaveBankAccountAsync(new BankAccountInput(null, "Konto", "Bank", iban, null, null, IsDefault: true), revision: null);
        });
        return company;
    }

    private Task<Guid> ContactAsync(long company, ContactInput input) =>
        app.AsAsync(TestActors.Admin(company), async sp => (await sp.GetRequiredService<ContactService>().CreateAsync(input)).Id);

    /// <summary>A draft of a <c>test.bill</c> to <paramref name="contact"/> (its values from the contact's snapshot), supplied on <see cref="Day"/>.</summary>
    private Task<DocumentDto> BillAsync(long company, Guid contact, params (string Name, decimal Quantity, decimal Price, string RateClass)[] lines) =>
        BillAsync(company, contact, EInvoiceFormat.None, lines);

    private Task<DocumentDto> BillAsync(long company, Guid contact, EInvoiceFormat format, params (string Name, decimal Quantity, decimal Price, string RateClass)[] lines) =>
        app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var snapshot = await sp.GetRequiredService<IContactReader>().SnapshotAsync(contact) ?? throw new InvalidOperationException("The contact is gone.");
            var billing = snapshot.Billing;
            return await sp.GetRequiredService<IDocuments>().CreateAsync(TestDocumentsModule.Bill, new DocumentInput
            {
                DocumentDate = Day,
                SupplyDate = Day,
                ContactId = contact,
                EInvoiceFormat = format,
                Contact = new DocumentPartyDto { Number = snapshot.Number, Name = snapshot.Name, Country = billing.Country, IsBusiness = snapshot.IsBusiness, VatId = snapshot.VatId },
                BillingAddress = new DocumentAddressDto { Name = snapshot.Name, Street = billing.Street, PostalCode = billing.PostalCode, City = billing.City, Country = billing.Country },
                Lines = [.. lines.Select(l => new DocumentLineInput { Name = l.Name, Quantity = l.Quantity, UnitPrice = l.Price, RateClass = l.RateClass, Unit = "Stk" })],
            });
        });

    private Task<DocumentPreview> PreviewAsync(long company, Guid document) =>
        app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocumentOutput>().PreviewAsync(document, 1, 72));

    /// <summary>The print model stored at the issue.</summary>
    private Task<PrintDocument> StoredPrintAsync(long company, Guid document) =>
        app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var artifact = await sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().AsNoTracking()
                .SingleAsync(a => a.DocumentAppId == document && a.Kind == DocumentArtifactKind.PrintModel);
            return JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json)!.Document;
        });
}
