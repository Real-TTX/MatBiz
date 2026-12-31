using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Settings;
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
        var munich = await ContactAsync(company, new ContactInput { Name = "Studio M\u00fcnchen GmbH", IsCustomer = true, IsBusiness = true, Street = "Ring 1", PostalCode = "80331", City = "M\u00fcnchen", Country = "DE", VatId = "DE318204663" });
        var supply = await BillAsync(company, munich, ("Verst\u00e4rker", 1m, 900m, TaxRateClasses.Standard));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, supply.TaxCase);

        // the line has no item: whether it is goods is asked, and nothing else
        Assert.Equal(["tax_supply_unclear"], supply.Problems.Select(p => p.Code));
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
        Assert.Equal("MWST", print.TaxName);
        Assert.All(print.Totals.TaxLines, t => Assert.Null(t.Label));
        Assert.Contains("beiliegenden Zahlteil", print.Terms, StringComparison.Ordinal);
        var stationery = await StoredStationeryAsync(company, issued.Id);
        Assert.Contains(stationery.FooterColumns.SelectMany(c => c), l => l == "MWST-Nr. CHE-123.456.789 MWST");
        Assert.DoesNotContain(stationery.FooterColumns.SelectMany(c => c), l => l.Contains("USt-IdNr.", StringComparison.Ordinal));

        // the QR-IBAN takes payments with the reference only: the footer does not name it as an account (the company has no other one)
        Assert.DoesNotContain(stationery.FooterColumns.SelectMany(c => c), l => l.Contains("CH44", StringComparison.Ordinal));
        await KeepPicturesAsync(company, issued.Id, "x04-zurich-invoice");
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

        // the reference of the payment part goes with the QR-IBAN (BT-83), the means is a transfer outside SEPA (30): francs are no SEPA
        var root = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(xml.Content));
        Assert.Equal((await StoredPrintAsync(company, zugferd.Id)).SwissQrBill!.Reference, Assert.Single(root.Descendants(), e => e.Name.LocalName == "PaymentReference").Value);
        Assert.Equal("30", root.Descendants().Single(e => e.Name.LocalName == "SpecifiedTradeSettlementPaymentMeans").Elements().Single(e => e.Name.LocalName == "TypeCode").Value);

        // a customer in Germany: an export, with the Swiss note; no EU case exists in Switzerland
        var berlin = await ContactAsync(company, new ContactInput { Name = "Klangraum Berlin GmbH", IsCustomer = true, IsBusiness = true, Street = "Allee 1", PostalCode = "10115", City = "Berlin", Country = "DE", VatId = "DE318204663" });
        var export = await BillAsync(company, berlin, ("Lautsprecher", 1m, 1999.99m, TaxRateClasses.Standard));
        Assert.Equal(TaxCaseKeys.Export, export.TaxCase);
        Assert.Equal((0m, 1999.99m, 2000.00m), (export.Totals.Tax, export.Totals.Gross, export.Totals.Payable));
        Assert.Equal(TaxTexts.NoteChExport, Assert.Single(export.Notes).Key);

        // as a ZUGFeRD: the Swiss note as the reason, no code of the EU (VATEX-EU-G means an export out of the EU)
        var exportXml = await XmlAsync(company, await app.IssueAsync(company, await BillAsync(company, berlin, EInvoiceFormat.Zugferd, ("Lautsprecher", 1m, 1999.99m, TaxRateClasses.Standard))));
        var exportTax = exportXml.Descendants().First(e => e.Name.LocalName == "ApplicableTradeTax" && e.Parent?.Name.LocalName == "ApplicableHeaderTradeSettlement");
        Assert.Equal(TaxTexts.Get(TaxTexts.NoteChExport), exportTax.Elements().Single(e => e.Name.LocalName == "ExemptionReason").Value);
        Assert.DoesNotContain(exportTax.Elements(), e => e.Name.LocalName == "ExemptionReasonCode");

        // a customer in Liechtenstein is inland: 8.1 % MWST, no export
        var vaduz = await ContactAsync(company, new ContactInput { Name = "Atelier Vaduz", IsCustomer = true, IsBusiness = true, Street = "St\u00e4dtle 1", PostalCode = "9490", City = "Vaduz", Country = "LI" });
        var inland = await BillAsync(company, vaduz, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
        Assert.Equal((TaxCaseKeys.Taxable, 8.10m), (inland.TaxCase, inland.Totals.Tax));

        // the cases a contact may name are the Swiss ones
        var cases = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ContactService>().TaxCasesAsync(null));
        Assert.DoesNotContain(cases, c => c.Key == TaxCaseKeys.IntraEuSupply);
        Assert.Contains(cases, c => c is { Key: TaxCaseKeys.SmallBusiness, Name: "Nicht MWST-pflichtig (Art. 10 MWSTG)" });
    }

    [DatabaseFact]
    public async Task A_contact_without_a_country_is_in_the_country_of_the_company()
    {
        var zurich = await CompanyAsync("Inland", Swiss(), "CH44 3199 9123 0008 8901 2");
        var hotel = await ContactAsync(zurich, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, PostalCode = "6006", City = "Luzern" });
        var bill = await BillAsync(zurich, hotel, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
        Assert.Equal(("CH", TaxCaseKeys.Taxable, 8.10m), (bill.Contact!.Country, bill.TaxCase, bill.Totals.Tax));

        var vienna = await CompanyAsync("Inland", Austrian(), "AT611904300234573201");
        var graz = await ContactAsync(vienna, new ContactInput { Name = "Feinkost Huber", IsCustomer = true, IsBusiness = true, PostalCode = "8010", City = "Graz", VatId = "ATU87654321" });
        var domestic = await BillAsync(vienna, graz, ("Kabel", 1m, 100m, TaxRateClasses.Standard));
        Assert.Equal(("AT", TaxCaseKeys.Taxable, 20.00m), (domestic.Contact!.Country, domestic.TaxCase, domestic.Totals.Tax));
        Assert.Equal("AT", await app.AsAsync(TestActors.Admin(vienna), sp => sp.GetRequiredService<ContactService>().DefaultCountryAsync()));
    }

    [DatabaseFact]
    public async Task Austria_asks_for_the_vat_ids_without_blocking()
    {
        var vienna = await CompanyAsync("Uid", Austrian(), "AT611904300234573201");
        var huber = await ContactAsync(vienna, new ContactInput { Name = "Feinkost Huber GmbH", IsCustomer = true, IsBusiness = true, Street = "Herrengasse 3", PostalCode = "8010", City = "Graz", Country = "AT", VatId = "ATU87654321" });

        // 10,000.00 net at 20 % = 12,000.00: the paper names the UID of the customer; 8,000.00 does not need it
        var big = await app.IssueAsync(vienna, await BillAsync(vienna, huber, ("Anlage", 1m, 10_000m, TaxRateClasses.Standard)));
        Assert.Contains((await StoredPrintAsync(vienna, big.Id)).Facts, f => (f.Label, f.Value) == ("Ihre UID-Nr.", "ATU87654321"));
        var small = await app.IssueAsync(vienna, await BillAsync(vienna, huber, ("Kabel", 1m, 8_000m, TaxRateClasses.Standard)));
        Assert.DoesNotContain((await StoredPrintAsync(vienna, small.Id)).Facts, f => f.Value == "ATU87654321");
        var footer = (await StoredStationeryAsync(vienna, big.Id)).FooterColumns.SelectMany(c => c).ToList();
        Assert.Contains("UID-Nr. ATU12345678", footer);
        await KeepPicturesAsync(vienna, big.Id, "x04-vienna-invoice");

        // without the UID of the customer above the limit: a notice, the issue still goes
        var plain = await ContactAsync(vienna, new ContactInput { Name = "Wirt am Eck GmbH", IsCustomer = true, IsBusiness = true, Street = "Graben 1", PostalCode = "1010", City = "Wien", Country = "AT" });
        var draft = await BillAsync(vienna, plain, ("Anlage", 1m, 10_000m, TaxRateClasses.Standard));
        var notice = Assert.Single(draft.Problems);
        Assert.Equal(("tax_buyer_vat_id_amount", false), (notice.Code, notice.Blocking));
        Assert.Contains("10.000 EUR", notice.Text, StringComparison.Ordinal);
        Assert.Equal(DocumentPhase.Issued, (await app.IssueAsync(vienna, draft)).Phase);

        // a company without its own UID: a notice at the document and at the page of its tax data
        var noUid = await CompanyAsync("OhneUid", Austrian() with { VatId = null, TaxNumber = "12 345/6789" }, "AT611904300234573201");
        var other = await ContactAsync(noUid, new ContactInput { Name = "Wirt am Eck GmbH", IsCustomer = true, IsBusiness = true, Street = "Graben 1", PostalCode = "1010", City = "Wien", Country = "AT" });
        var withoutUid = await BillAsync(noUid, other, ("Kabel", 1m, 100m, TaxRateClasses.Standard));
        Assert.Contains(withoutUid.Problems, p => p is { Code: TaxProblems.SellerVatIdMissing, Blocking: false });
    }

    [DatabaseFact]
    public async Task The_swiss_payment_part_follows_the_account_and_the_data()
    {
        var holder = await CompanyAsync("Inhaber", Swiss(), "CH44 3199 9123 0008 8901 2", holder: "Mara Klang");
        var hotel = await ContactAsync(holder, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });

        // the holder of the account is the creditor
        var issued = await app.IssueAsync(holder, await BillAsync(holder, hotel, ("Beratung", 1m, 100m, TaxRateClasses.Standard)));
        Assert.Equal("Mara Klang", (await StoredPrintAsync(holder, issued.Id)).SwissQrBill!.Creditor.Name);

        // nothing to pay: no payment part
        var free = await app.IssueAsync(holder, await DraftAsync(holder, Input("Hotel Seeblick", "6006", "Luzern", "CH", "CH") with { DiscountPercent = 100m }));
        Assert.Null((await StoredPrintAsync(holder, free.Id)).SwissQrBill);
        Assert.Equal(1, (await PreviewAsync(holder, free.Id)).PageCount);

        // a billing address without postal code: the payment part with the blank field for the debtor
        var open = await app.IssueAsync(holder, await DraftAsync(holder, Input("Hotel Seeblick", null, "Luzern", "CH", "CH")));
        var withoutDebtor = (await StoredPrintAsync(holder, open.Id)).SwissQrBill!;
        Assert.Null(withoutDebtor.Debtor);
        Assert.Equal(2, (await PreviewAsync(holder, open.Id)).PageCount);

        // a billing address without country takes the country of the contact
        var abroad = await app.IssueAsync(holder, await DraftAsync(holder, Input("Klangraum Berlin GmbH", "10115", "Berlin", null, "DE")));
        Assert.Equal("DE", (await StoredPrintAsync(holder, abroad.Id)).SwissQrBill!.Debtor!.Country);

        // a QR-IBAN with euros: no payment part, and a notice says why
        var euro = await CompanyAsync("Euro", Swiss() with { Currency = "EUR" }, "CH44 3199 9123 0008 8901 2");
        var draft = await DraftAsync(euro, Input("Hotel Seeblick", "6006", "Luzern", "CH", "CH"));
        Assert.Equal("EUR", draft.Currency);
        Assert.Contains(draft.Problems, p => p is { Code: "qr_bill_qr_iban_chf", Blocking: false });
        Assert.Null((await StoredPrintAsync(euro, (await app.IssueAsync(euro, draft)).Id)).SwissQrBill);
    }

    [DatabaseFact]
    public async Task A_swiss_company_without_vat_liability_issues_a_zugferd()
    {
        var small = await CompanyAsync("Klein", Swiss() with { SmallBusiness = true, VatId = null, TaxNumber = "123" }, "CH44 3199 9123 0008 8901 2");
        var hotel = await ContactAsync(small, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });

        var issued = await app.IssueAsync(small, await BillAsync(small, hotel, EInvoiceFormat.Zugferd, ("Beratung", 1m, 100m, TaxRateClasses.Standard)));

        var tax = (await XmlAsync(small, issued)).Descendants().First(e => e.Name.LocalName == "ApplicableTradeTax" && e.Parent?.Name.LocalName == "ApplicableHeaderTradeSettlement");
        Assert.Equal("E", tax.Elements().Single(e => e.Name.LocalName == "CategoryCode").Value);
        Assert.Equal("Nicht MWST-pflichtig (Art. 10 MWSTG)", tax.Elements().Single(e => e.Name.LocalName == "ExemptionReason").Value);
    }

    [DatabaseFact]
    public async Task A_wrong_vat_id_names_the_forms_of_the_three_countries()
    {
        var vienna = await CompanyAsync("Form", Austrian(), "AT611904300234573201");
        var refused = await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() => app.AsAsync(TestActors.Admin(vienna), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            return await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { VatId = "AT12345678" }, current.Revision);
        }));

        Assert.Equal("VatId", refused.Field);
        foreach (var language in new[] { "de", "en" })
        {
            Assert.Contains("ATU12345678", MatBiz.Kernel.Texts.Text.In(language, refused.TextKey), StringComparison.Ordinal);
            Assert.Contains("CHE-123.456.789 MWST", MatBiz.Kernel.Texts.Text.In(language, refused.TextKey), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task A_new_country_brings_its_currency_and_keeps_what_was_chosen()
    {
        var company = await app.CompanyAsync("Umzug");
        async Task<CompanyDto> SaveAsync(Func<CompanyDto, CompanyInput> change) => await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            return await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, change(current), current.Revision);
        });

        Assert.Equal("CHF", (await SaveAsync(c => c.ToInput() with { Country = "CH" })).Currency);
        Assert.Equal("EUR", (await SaveAsync(c => c.ToInput() with { Currency = "EUR" })).Currency);
        Assert.Equal(("AT", "EUR"), await SaveAsync(c => c.ToInput() with { Country = "AT" }) is var at ? (at.Country, at.Currency) : default);
        Assert.Equal("USD", (await SaveAsync(c => c.ToInput() with { Currency = "USD" })).Currency);
        Assert.Equal("USD", (await SaveAsync(c => c.ToInput() with { Country = "CH" })).Currency);
    }

    [DatabaseFact]
    public async Task A_stored_case_or_class_of_another_country_blocks_nothing()
    {
        var company = await app.CompanyAsync("Wechsel");
        var contact = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ContactService>().CreateAsync(
            new ContactInput { Name = "Studio Wien", IsCustomer = true, IsBusiness = true, City = "Wien", Country = "AT", VatId = "ATU87654321", TaxCase = TaxCaseKeys.IntraEuSupply }));
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { Country = "CH" }, current.Revision);
            await sp.GetRequiredService<SettingsService>().SaveAsync("items", MatBiz.Contracts.Settings.SettingScope.Company,
                new MatBiz.Contracts.Settings.SettingsInput(new Dictionary<string, string?> { ["items.defaultRateClass"] = "zero" }));
        });

        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            // the contact keeps its stored case and can be saved; a new contact with that case is refused
            var contacts = sp.GetRequiredService<ContactService>();
            var stored = (await contacts.GetAsync(contact.Id))!;
            var saved = await contacts.UpdateAsync(contact.Id, ToInput(stored) with { Phone = "+41 44 555 01 99" }, stored.Revision);
            Assert.Equal((TaxCaseKeys.IntraEuSupply, "+41 44 555 01 99"), (saved.TaxCase, saved.Phone));
            Assert.Contains(await contacts.TaxCasesAsync(TaxCaseKeys.IntraEuSupply), c => c.Key == TaxCaseKeys.IntraEuSupply && c.Name != c.Key);
            var refused = await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() => contacts.CreateAsync(new ContactInput { Name = "Neu", IsCustomer = true, City = "Bern", TaxCase = TaxCaseKeys.IntraEuSupply }));
            Assert.Equal(("invalid", "TaxCase"), (refused.Code, refused.Field));

            // the class of new items falls back to the standard rate, and the classes carry the names of the country
            var items = sp.GetRequiredService<MatBiz.Items.Business.ItemService>();
            Assert.Equal(TaxRateClasses.Standard, (await items.CreateAsync(new MatBiz.Contracts.Items.ItemInput { Name = "Kabel" })).RateClass);
            Assert.Equal("Sondersatz Beherbergung", await items.RateClassNameAsync(TaxRateClasses.Accommodation));
        });
    }

    [DatabaseFact]
    public async Task A_country_the_installation_kept_does_not_make_contacts_german()
    {
        // as next wrote it: the page of the installation saved the old default DE with any other setting
        var zurich = await CompanyAsync("Global", Swiss(), "CH44 3199 9123 0008 8901 2");
        await app.AsAsync(TestActors.Admin(zurich), sp => sp.GetRequiredService<SettingsService>().SaveAsync("contacts", MatBiz.Contracts.Settings.SettingScope.Global,
            new MatBiz.Contracts.Settings.SettingsInput(new Dictionary<string, string?> { ["contacts.defaultCountry"] = "DE" })));

        var hotel = await ContactAsync(zurich, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern" });
        var bill = await BillAsync(zurich, hotel, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
        Assert.Equal(("CH", TaxCaseKeys.Taxable, 8.10m), (bill.Contact!.Country, bill.TaxCase, bill.Totals.Tax));

        var vienna = await CompanyAsync("Global", Austrian(), "AT611904300234573201");
        var graz = await ContactAsync(vienna, new ContactInput { Name = "Feinkost Huber", IsCustomer = true, IsBusiness = true, Street = "Herrengasse 3", PostalCode = "8010", City = "Graz" });
        Assert.Equal(("AT", TaxCaseKeys.Taxable), (await BillAsync(vienna, graz, ("Kabel", 1m, 100m, TaxRateClasses.Standard))) is var at ? (at.Contact!.Country, at.TaxCase) : default);

        // a value the company stored itself still counts, for contacts and addresses alike
        await app.AsAsync(TestActors.Admin(zurich), sp => sp.GetRequiredService<SettingsService>().SaveAsync("contacts", MatBiz.Contracts.Settings.SettingScope.Company,
            new MatBiz.Contracts.Settings.SettingsInput(new Dictionary<string, string?> { ["contacts.defaultCountry"] = "LI" })));
        Assert.Equal("LI", await app.AsAsync(TestActors.Admin(zurich), sp => sp.GetRequiredService<ContactService>().DefaultCountryAsync()));
    }

    [DatabaseFact]
    public async Task A_postal_code_that_does_not_fit_the_country_of_the_contact_gives_a_notice()
    {
        // a contact entered while the company was still German, then the company moves to Switzerland
        var company = await app.CompanyAsync("Umzug Kontakt");
        var luzern = await ContactAsync(company, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern" });
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { Country = "CH" }, current.Revision);
        });

        var bill = await BillAsync(company, luzern, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
        Assert.Equal("DE", bill.Contact!.Country);
        Assert.Contains(bill.Problems, p => p is { Code: "address_postal_code_country", Field: "Contact.Country", Blocking: false });

        // a fitting one gives none
        var bern = await ContactAsync(company, new ContactInput { Name = "Atelier Bern", IsCustomer = true, IsBusiness = true, Street = "Gasse 1", PostalCode = "3011", City = "Bern", Country = "CH" });
        Assert.DoesNotContain((await BillAsync(company, bern, ("Beratung", 1m, 100m, TaxRateClasses.Standard))).Problems, p => p.Code == "address_postal_code_country");
    }

    [DatabaseFact]
    public async Task A_cancellation_goes_through_although_a_later_rule_judges_its_case()
    {
        // Germany: an intra-EU supply issued to a German VAT ID with the country AT, as next let it through
        var hamburg = await CompanyAsync("Storno DE", new CompanyInput { Name = "Klangwerk Nord GmbH", Street = "Kai 1", PostalCode = "20457", City = "Hamburg", Country = "DE", VatId = "DE318204663" }, "DE89 3704 0044 0532 0130 00");
        var wien = await ContactAsync(hamburg, new ContactInput { Name = "Studio Wien", IsCustomer = true, IsBusiness = true, Street = "Ring 1", PostalCode = "1010", City = "Wien", Country = "AT", VatId = "ATU87654321" });
        var supply = await app.IssueAsync(hamburg, await BillAsync(hamburg, wien, ("Verst\u00e4rker", 1m, 900m, TaxRateClasses.Standard)));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, supply.TaxCase);
        await RewriteContactAsync(hamburg, supply.Id, "ATU87654321", "DE987654321");
        await CancelAsync(hamburg, supply);

        // Switzerland: an export issued to Liechtenstein, which is inland since X-04
        var zurich = await CompanyAsync("Storno CH", Swiss(), "CH44 3199 9123 0008 8901 2");
        var berlin = await ContactAsync(zurich, new ContactInput { Name = "Klangraum Berlin GmbH", IsCustomer = true, IsBusiness = true, Street = "Allee 1", PostalCode = "10115", City = "Berlin", Country = "DE" });
        var export = await app.IssueAsync(zurich, await BillAsync(zurich, berlin, ("Lautsprecher", 1m, 500m, TaxRateClasses.Standard)));
        Assert.Equal(TaxCaseKeys.Export, export.TaxCase);
        await RewriteContactAsync(zurich, export.Id, "\"DE\"", "\"LI\"");
        await CancelAsync(zurich, export);
    }

    [DatabaseFact]
    public async Task A_company_in_a_country_without_rules_treats_its_own_country_as_domestic()
    {
        var vaduz = await CompanyAsync("Vaduz", new CompanyInput { Name = "Alpenrose Anstalt", Street = "St\u00e4dtle 1", PostalCode = "9490", City = "Vaduz", Country = "LI" }, "LI21 0881 0000 2324 013A A");
        var paris = await CompanyAsync("Paris", new CompanyInput { Name = "Atelier Lumi\u00e8re SARL", Street = "Rue 1", PostalCode = "75001", City = "Paris", Country = "FR", VatId = "FR12345678901" }, "FR76 3000 6000 0112 3456 7890 189");

        var schaan = await ContactAsync(vaduz, new ContactInput { Name = "Werkstatt Schaan", IsCustomer = true, IsBusiness = true, Street = "Weg 2", PostalCode = "9494", City = "Schaan" });
        var lyon = await ContactAsync(paris, new ContactInput { Name = "Studio Lyon SARL", IsCustomer = true, IsBusiness = true, Street = "Rue 2", PostalCode = "69001", City = "Lyon", VatId = "FR98765432109" });
        foreach (var (company, contact, country) in new[] { (vaduz, schaan, "LI"), (paris, lyon, "FR") })
        {
            var bill = await BillAsync(company, contact, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
            Assert.Equal((country, TaxCaseKeys.Taxable), (bill.Contact!.Country, bill.TaxCase));
            Assert.NotEqual(0m, bill.Totals.Tax);
            Assert.Contains(bill.Problems, p => p is { Code: "tax_no_profile", Blocking: false });
        }

        Assert.Contains("noch keine Steuerregeln", System.Net.WebUtility.HtmlDecode(await app.ClientAs(TestActors.Admin(paris)).AssertPageAsync("/Company/Tax")), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_its_payment_part_a_swiss_document_names_the_same_account_on_paper_and_in_the_xml()
    {
        // a QR-IBAN with euros: no payment part, and no other account: neither paper nor XML names the QR-IBAN, the sentence names no account
        var euro = await CompanyAsync("Konto", Swiss() with { Currency = "EUR" }, "CH44 3199 9123 0008 8901 2");
        var hotel = await ContactAsync(euro, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });
        var draft = await BillAsync(euro, hotel, EInvoiceFormat.Zugferd, ("Beratung", 1m, 100m, TaxRateClasses.Standard));
        Assert.Contains(draft.Problems, p => p is { Code: "payment_account_missing", Blocking: false });
        var alone = await app.IssueAsync(euro, draft);
        var xml = (await XmlAsync(euro, alone)).ToString();
        Assert.DoesNotContain("CH4431999123000889012", xml, StringComparison.Ordinal);
        var print = await StoredPrintAsync(euro, alone.Id);
        Assert.Null(print.SwissQrBill);
        Assert.DoesNotContain("unten angegebene Konto", print.Terms, StringComparison.Ordinal);
        Assert.DoesNotContain((await StoredStationeryAsync(euro, alone.Id)).FooterColumns.SelectMany(c => c), l => l.Contains("CH44", StringComparison.Ordinal));

        // with a second account that is no QR-IBAN: footer and XML both name that one
        await app.AsAsync(TestActors.Admin(euro), sp => sp.GetRequiredService<CompanyService>().SaveBankAccountAsync(
            new BankAccountInput(null, "Konto 2", "Kantonalbank", "CH93 0076 2011 6238 5295 7", null, null, IsDefault: false), revision: null));
        var second = await app.IssueAsync(euro, await BillAsync(euro, hotel, EInvoiceFormat.Zugferd, ("Beratung", 1m, 100m, TaxRateClasses.Standard)));
        var root = await XmlAsync(euro, second);
        Assert.Equal("CH9300762011623852957", Assert.Single(root.Descendants(), e => e.Name.LocalName == "IBANID").Value);
        Assert.DoesNotContain(root.Descendants(), e => e.Name.LocalName == "PaymentReference");
        Assert.Contains((await StoredStationeryAsync(euro, second.Id)).FooterColumns.SelectMany(c => c), l => l.Contains("CH93 0076 2011 6238 5295 7", StringComparison.Ordinal));
        Assert.Contains("unten angegebene Konto", (await StoredPrintAsync(euro, second.Id)).Terms, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_german_company_with_a_swiss_qr_iban_keeps_it_on_paper()
    {
        var company = await app.CompanyAsync("QR DE");
        await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<CompanyService>().SaveBankAccountAsync(
            new BankAccountInput(null, "Konto", "Bank", "CH44 3199 9123 0008 8901 2", null, null, IsDefault: true), revision: null));

        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 100m)));
        Assert.Contains((await StoredStationeryAsync(company, issued.Id)).FooterColumns.SelectMany(c => c), l => l.Contains("CH44 3199", StringComparison.Ordinal));
        Assert.Contains("unten angegebene Konto", (await StoredPrintAsync(company, issued.Id)).Terms, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_tax_page_and_the_paper_ask_for_the_vat_number_of_the_country()
    {
        // Austria without any number: the page asks for the UID, not for one of the two
        var vienna = await CompanyAsync("Ohne", Austrian() with { VatId = null }, "AT611904300234573201");
        var page = System.Net.WebUtility.HtmlDecode(await app.ClientAs(TestActors.Admin(vienna)).AssertPageAsync("/Company/Tax"));
        Assert.Contains("Trag die UID- bzw. MWST-Nummer ein.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("eine der beiden", page, StringComparison.Ordinal);

        // Switzerland: a number stored without its suffix is printed with MWST for a company that charges it, on the bill and on the sample
        var zurich = await CompanyAsync("Suffix", Swiss() with { VatId = "CHE-123.456.789" }, "CH44 3199 9123 0008 8901 2");
        var hotel = await ContactAsync(zurich, new ContactInput { Name = "Hotel Seeblick", IsCustomer = true, IsBusiness = true, Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });
        var issued = await app.IssueAsync(zurich, await BillAsync(zurich, hotel, ("Beratung", 1m, 100m, TaxRateClasses.Standard)));
        Assert.Contains("MWST-Nr. CHE-123.456.789 MWST", (await StoredStationeryAsync(zurich, issued.Id)).FooterColumns.SelectMany(c => c));
        var (sample, letterhead) = await app.AsAsync(TestActors.Admin(zurich), async sp =>
            sp.GetRequiredService<StationeryService>().Sample(await sp.GetRequiredService<ICompanyReader>().CurrentAsync(), StationeryValues.None, null));
        Assert.Equal("MWST", sample.TaxName);
        Assert.Contains("MWST-Nr. CHE-123.456.789 MWST", letterhead.FooterColumns.SelectMany(c => c));
    }

    [DatabaseFact]
    public async Task A_new_currency_is_said_after_saving_and_a_draft_keeps_its_own()
    {
        var company = await app.CompanyAsync("Waehrung");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 1000m));
        Assert.Equal("EUR", draft.Currency);

        var id = await app.AsAsync(TestActors.Admin(company), async sp => (await sp.GetRequiredService<ICompanyReader>().CurrentAsync()).Id);
        var admin = app.ClientAs(TestActors.Administrator());
        var edit = $"/Settings/Companies/Edit?id={id}";
        await admin.AssertPageAsync(edit);
        var current = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());
        using (var saved = await admin.PostFormAsync(edit, new Dictionary<string, string>
               {
                   ["Id"] = id.ToString(),
                   ["Name"] = current.Name,
                   ["Slug"] = current.Slug ?? string.Empty,
                   ["City"] = "Z\u00fcrich",
                   ["Country"] = "CH",
                   ["Revision"] = current.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
               }))
        {
            Assert.Equal(System.Net.HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Contains("die W\u00e4hrung ist jetzt CHF", System.Net.WebUtility.HtmlDecode(await admin.TextAsync("/Settings/Companies")), StringComparison.Ordinal);

        // the draft saved again without a currency stays in euros
        var again = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input((1m, 1000m)), draft.Revision));
        Assert.Equal("EUR", again.Currency);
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

    private static CompanyInput Swiss() => new()
    {
        Name = "Seeklang AG",
        Street = "Bahnhofstrasse 10",
        PostalCode = "8001",
        City = "Z\u00fcrich",
        Country = "CH",
        VatId = "CHE-123.456.789 MWST",
    };

    private static CompanyInput Austrian() => new()
    {
        Name = "Alpenklang Handels GmbH",
        Street = "Mariahilfer Stra\u00dfe 88",
        PostalCode = "1070",
        City = "Wien",
        Country = "AT",
        VatId = "ATU12345678",
    };

    /// <summary>An input of a <c>test.bill</c> of one line of 100.00 to a business, the billing address as given.</summary>
    private static DocumentInput Input(string name, string? postalCode, string city, string? addressCountry, string contactCountry) => new()
    {
        DocumentDate = Day,
        SupplyDate = Day,
        Contact = new DocumentPartyDto { Name = name, Country = contactCountry, IsBusiness = true },
        BillingAddress = new DocumentAddressDto { Name = name, Street = "Gasse 1", PostalCode = postalCode, City = city, Country = addressCountry },
        Lines = [new DocumentLineInput { Name = "Beratung", Quantity = 1m, UnitPrice = 100m, RateClass = TaxRateClasses.Standard, Unit = "Std" }],
    };

    private Task<DocumentDto> DraftAsync(long company, DocumentInput input) =>
        app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocuments>().CreateAsync(TestDocumentsModule.Bill, input));

    private static ContactInput ToInput(ContactDto c) => new()
    {
        Name = c.Name, IsCustomer = c.IsCustomer, IsSupplier = c.IsSupplier, IsBusiness = c.IsBusiness, Street = c.Street, PostalCode = c.PostalCode,
        City = c.City, Country = c.Country, VatId = c.VatId, TaxCase = c.TaxCase, Phone = c.Phone, Kind = c.Kind, Status = c.Status,
    };

    private async Task<System.Xml.Linq.XDocument> XmlAsync(long company, DocumentDto issued) =>
        System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(
            (await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocumentOutput>().XmlAsync(issued.Id))).Content));

    /// <summary>The pages of an issued document as PNG for a person to look at, into <c>MATBIZ_PAPER_OUT</c> when it is set.</summary>
    private async Task KeepPicturesAsync(long company, Guid document, string name)
    {
        if (Environment.GetEnvironmentVariable("MATBIZ_PAPER_OUT") is not { Length: > 0 } folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        var first = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocumentOutput>().PreviewAsync(document, 1, 150));
        for (var page = 1; page <= first.PageCount; page++)
        {
            var image = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IDocumentOutput>().PreviewAsync(document, page, 150));
            await File.WriteAllBytesAsync(Path.Combine(folder, $"{name}-page{page}.png"), image.Content);
        }
    }

    /// <summary>Changes the snapshot of the contact of an issued document behind the core, as an older version of MatBiz stored it.</summary>
    private Task RewriteContactAsync(long company, Guid document, string from, string to) =>
        app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var documents = sp.GetRequiredService<KernelDbContext>().Set<MatBiz.Kernel.Documents.Document>();
            var stored = (await documents.AsNoTracking().SingleAsync(d => d.AppId == document)).Contact!;
            var changed = stored.Replace(from, to, StringComparison.Ordinal);
            Assert.NotEqual(stored, changed);
            return await documents.Where(d => d.AppId == document).ExecuteUpdateAsync(u => u.SetProperty(d => d.Contact, changed));
        });

    /// <summary>Takes <paramref name="original"/> back in full: the cancellation is issued and the original is cancelled.</summary>
    private async Task CancelAsync(long company, DocumentDto original)
    {
        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.DoesNotContain(counter.Problems, p => p.Blocking);
        Assert.Equal(DocumentPhase.Issued, (await app.IssueAsync(company, counter)).Phase);
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);
    }

    /// <summary>The letterhead stored at the issue.</summary>
    private Task<PrintStationery> StoredStationeryAsync(long company, Guid document) =>
        app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var artifact = await sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().AsNoTracking()
                .SingleAsync(a => a.DocumentAppId == document && a.Kind == DocumentArtifactKind.PrintModel);
            return JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json)!.Stationery;
        });

    /// <summary>A company of its own with <paramref name="master"/> as its master data (the currency left to the country) and one bank account.</summary>
    private async Task<long> CompanyAsync(string name, CompanyInput master, string iban, string? holder = null)
    {
        var company = await app.CompanyAsync(name);
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            var saved = await companies.SaveAsync(current.Id, master with { Name = master.Name + " " + name + Guid.NewGuid().ToString("N")[..4] }, current.Revision);
            if (master.Currency is { } currency && saved.Currency != currency)
            {
                // the new country brought its currency; a currency of its own is chosen in a second step, as on the page
                await companies.SaveAsync(saved.Id, saved.ToInput() with { Currency = currency }, saved.Revision);
            }

            await companies.SaveBankAccountAsync(new BankAccountInput(null, "Konto", "Bank", iban, null, holder, IsDefault: true), revision: null);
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
