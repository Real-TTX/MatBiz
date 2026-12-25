using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The export for DATEV (S-02): no file with a gap, every record once, bookings that add up to their documents, a ZIP a tax adviser can read.</summary>
[Collection(TaxCollection.Name)]
public sealed class DatevExportTests(TaxFactory app)
{
    private static readonly DatevRange MayRange = new(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

    private static readonly DatevRange JuneRange = new(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

    private static readonly DatevSettingsInput Numbers = new() { Consultant = 1001, Client = 1 };

    // ------------------------------------------------------------------------------------------------------------- what is missing

    [DatabaseFact]
    public async Task The_preview_names_every_gap_and_an_export_with_gaps_is_refused()
    {
        var (_, admin, contact) = await StartAsync(ready: false);
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await PayByAsync(admin, invoice.Id, 119m, InMay(20), "card");

        var preview = await PreviewAsync(admin, MayRange);
        Assert.Equal(
            [DatevGapCode.ConsultantMissing, DatevGapCode.ClientMissing, DatevGapCode.AccountMissing, DatevGapCode.AccountMissing, DatevGapCode.AccountMissing],
            preview.Gaps.Select(g => g.Code));
        Assert.Equal(["Revenue~taxable~19~~", "Money~~~~card", "DebtorCollective~~~~"], preview.Gaps.Select(g => g.Key).OfType<string>());
        Assert.Equal((1, invoice.Number), (preview.Gaps[2].Count, Assert.Single(preview.Gaps[2].Examples)));
        Assert.False(preview.CanExport);
        Assert.Equal("gaps", await RefusedAsync(() => ExportAsync(admin, MayRange)));
        Assert.Empty((await ExportsAsync(admin)).Items);

        // the numbers and the template fill all but the account no template can know
        await SettingsAsync(admin, async s =>
        {
            await s.SaveAsync(Numbers);
            await s.ApplyTemplateAsync(DatevChart.Skr03);
        });
        var left = Assert.Single((await PreviewAsync(admin, MayRange)).Gaps);
        Assert.Equal((DatevGapCode.AccountMissing, "Money~~~~card"), (left.Code, left.Key));
        await AccountAsync(admin, left.Key!, "1360");
        preview = await PreviewAsync(admin, MayRange);
        Assert.True(preview.CanExport);
        Assert.Contains(preview.Notices, n => n.Code == "accounts_to_check");
        Assert.Equal(2, (await ExportAsync(admin, MayRange)).Bookings);
    }

    [DatabaseFact]
    public async Task A_document_in_a_foreign_currency_is_named_and_not_noted_as_exported()
    {
        var (company, admin, contact) = await StartAsync();
        var foreign = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m, change: d => d with { Currency = "USD", EInvoiceFormat = EInvoiceFormat.None });
        await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        var preview = await PreviewAsync(admin, MayRange);
        var out1 = Assert.Single(preview.LeftOut);
        Assert.Equal(("currency", 1, foreign.Number), (out1.Code, out1.Count, Assert.Single(out1.Examples)));
        Assert.Null(out1.Amount);
        var export = await ExportAsync(admin, MayRange);
        Assert.Equal((1, 1), (export.Records, export.Bookings));
        using (var zip = await ZipAsync(admin, export.Id))
        {
            Assert.Contains(foreign.Number!, Text(zip, "Nicht-im-Export.csv", Encoding.UTF8), StringComparison.Ordinal);
        }

        // it was not exported, so it is not noted as such
        Assert.Single((await PreviewAsync(admin, MayRange)).LeftOut);
        Assert.True(company > 0);
    }

    [DatabaseFact]
    public async Task A_small_business_needs_one_revenue_account_and_books_the_tax_of_its_suppliers_as_cost()
    {
        var (company, admin, contact) = await StartAsync(ready: false);
        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        await SettingsAsync(admin, async s =>
        {
            await s.SaveAsync(Numbers);
            await s.ApplyTemplateAsync(DatevChart.Skr03);
        });
        await app.VendorsAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        var gap = Assert.Single((await PreviewAsync(admin, MayRange)).Gaps);
        await AccountAsync(admin, gap.Key!, "4900");

        var export = await ExportAsync(admin, MayRange);
        using var zip = await ZipAsync(admin, export.Id);
        var rows = Rows(zip);
        Assert.Contains(rows, r => (r[0], r[7], r[8]) == ("100,00", "8192", string.Empty));
        Assert.Contains(rows, r => (r[0], r[7], r[8]) == ("238,00", "4900", string.Empty));
    }

    [DatabaseFact]
    public async Task Whoever_changed_to_a_small_business_sees_the_invoices_from_before()
    {
        var (company, admin, contact) = await StartAsync();
        var before = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        Assert.DoesNotContain((await PreviewAsync(admin, MayRange)).Notices, n => n.Code == "small_business");

        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        var notice = Assert.Single((await PreviewAsync(admin, MayRange)).Notices, n => n.Code == "small_business");
        Assert.Equal((1, before.Number), (notice.Count, Assert.Single(notice.Examples)));
    }

    // ------------------------------------------------------------------------------------------------------------- once

    [DatabaseFact]
    public async Task A_record_is_exported_once_unless_asked_again()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var first = await ExportAsync(admin, MayRange);
        Assert.Equal((1, 1, DatevSource.Invoices), (first.Records, first.Bookings, first.Sources[0]));

        var preview = await PreviewAsync(admin, MayRange);
        Assert.Equal((0, 1, false), (preview.Bookings, preview.Exported, preview.CanExport));
        Assert.Equal("nothing_to_export", await RefusedAsync(() => ExportAsync(admin, MayRange)));

        // what came later goes alone
        var late = await app.InvoiceOnAsync(admin, contact, InMay(30), 50m);
        Assert.Equal(1, (await ExportAsync(admin, MayRange)).Records);
        var again = await ExportAsync(admin, MayRange with { IncludeExported = true });
        Assert.Equal(2, again.Records);
        Assert.Equal(3, (await ExportsAsync(admin)).Total);
        Assert.Equal(again.Id, (await ExportsAsync(admin)).Items[0].Id);

        // one that came after the export of its month is named in the next one
        var forgotten = await app.InvoiceOnAsync(admin, contact, InMay(31), 10m);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 2), 10m);
        var notice = (await PreviewAsync(admin, JuneRange)).Notices.Single(n => n.Code == "earlier");
        Assert.Equal((1, forgotten.Number), (notice.Count, Assert.Single(notice.Examples)));
        Assert.NotEqual(late.Number, forgotten.Number);
    }

    [DatabaseFact]
    public async Task Two_who_export_at_once_do_not_take_the_same()
    {
        var (_, admin, contact) = await StartAsync(individual: true);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            try
            {
                return (await ExportAsync(admin, MayRange)).Records;
            }
            catch (BizException ex) when (ex.Code == "nothing_to_export")
            {
                return 0;
            }
        }));
        Assert.Equal([0, 0, 1], results.Order());
        Assert.Equal(1, (await ExportsAsync(admin)).Total);
    }

    [DatabaseFact]
    public async Task A_debtor_number_is_given_once_and_never_changes()
    {
        var (_, admin, first) = await StartAsync(individual: true);
        var second = await app.CustomerAsync(admin, c => c with { Name = "Zweiter; \"Laden\"" });
        await app.InvoiceOnAsync(admin, first, InMay(4), 100m);
        await PreviewAsync(admin, MayRange);
        Assert.Equal(0, (await SettingsAsync(admin, s => s.GetAsync())).Parties); // a preview gives none
        await ExportAsync(admin, MayRange);
        Assert.Equal("10001", await PartyAsync(admin, first));
        Assert.Null(await PartyAsync(admin, second));

        await app.InvoiceOnAsync(admin, second, new DateOnly(2026, 6, 1), 100m);
        await app.InvoiceOnAsync(admin, first, new DateOnly(2026, 6, 2), 100m);
        var export = await ExportAsync(admin, JuneRange);
        Assert.Equal(("10001", "10002"), (await PartyAsync(admin, first), await PartyAsync(admin, second)));
        using (var zip = await ZipAsync(admin, export.Id))
        {
            Assert.Equal(["10001", "10002"], Rows(zip).Select(r => r[6]).Order());
            var parties = Table(Text(zip, "EXTF_Debitoren-Kreditoren.csv", Windows1252()));
            Assert.Equal(["10001", "10002"], parties.Select(r => r[0]));
            Assert.Contains("Zweiter, \"Laden\"", parties[1]);
        }

        // an account of another length would be another account: the length stays
        Assert.Equal("length_fixed", await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAsync(Numbers with { PartyMode = DatevPartyMode.Individual, AccountLength = 5 }))));
        await SettingsAsync(admin, s => s.SaveAsync(Numbers with { PartyMode = DatevPartyMode.Individual, DebtorFrom = 20_000 }));
        Assert.Equal("10001", await PartyAsync(admin, first));
    }

    // ------------------------------------------------------------------------------------------------------------- the file

    [DatabaseFact]
    public async Task The_zip_holds_the_batch_the_parties_and_one_file_per_document()
    {
        var (_, admin, contact) = await StartAsync(individual: true, change: c => c with { Name = "M\u00fcller & S\u00f6hne; \"Klang\" \u4e2d" });
        await app.VendorsAsync(admin);
        var one = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var two = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.CancelAsync(admin, two.Id); // today: in June
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });

        var export = await ExportAsync(admin, MayRange);
        Assert.Equal(("DATEV_20260501_20260531.zip", 3), (export.FileName, export.Records));
        await using var file = (await app.AsAsync(admin, sp => sp.GetRequiredService<DatevExportService>().FileAsync(export.Id))).Content;
        using var bytes = new MemoryStream();
        await file.CopyToAsync(bytes);
        Assert.Equal((export.Size, export.Sha256), (bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray()))));
        using var zip = new ZipArchive(bytes);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Equal(["EXTF_Buchungsstapel_20260501_20260531.csv", "EXTF_Debitoren-Kreditoren.csv"], names.Take(2));
        Assert.Equal(3, names.Where(n => n.StartsWith("Belege/", StringComparison.Ordinal)).Select(Path.GetFileNameWithoutExtension).Distinct().Count());
        Assert.Contains("Belege/" + DatevText.Reference(one.Number!).Replace('/', '-') + ".pdf", names);

        // windows-1252 without a mark, CR LF and nothing else, 125 columns, the header names the batch
        var batch = Text(zip, names[0], Windows1252());
        Assert.StartsWith("\"EXTF\";700;21;", batch, StringComparison.Ordinal);
        Assert.Equal(batch.Count(c => c == '\n'), batch.Split("\r\n").Length - 1);
        var rows = Rows(zip);
        Assert.All(rows, r => Assert.Equal(125, r.Count));
        Assert.Contains(rows, r => (r[0], r[1], r[6], r[7], r[9], r[10]) == ("119,00", "S", "10001", "8400", "0405", DatevText.Reference(one.Number!)));
        Assert.Contains(rows, r => (r[0], r[1], r[6], r[7], r[8], r[9]) == ("238,00", "H", "70001", "4900", "0009", "0605"));
        Assert.Contains(rows, r => r[13].StartsWith("M\u00fcller & S\u00f6hne, \"Klang\"", StringComparison.Ordinal));

        // the cancellation is of June, booked the other way with the number it takes back
        var june = await ExportAsync(admin, JuneRange);
        using var later = await ZipAsync(admin, june.Id);
        var back = Assert.Single(Rows(later));
        Assert.Equal(("238,00", "H", "8400", DatevText.Reference(two.Number!)), (back[0], back[1], back[7], back[11]));
    }

    [DatabaseFact]
    public async Task A_document_without_its_file_is_named_before_the_export_and_in_the_zip()
    {
        var (_, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        var kept = await app.InvoiceOnAsync(admin, contact, InMay(3), 100m);
        var sale = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var paper = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });

        // written by hand: there never was a file
        var input = await app.InputAsync(admin, PurchasingDocuments.Invoice, paper.ContactId!.Value, InvoicingFactory.Line("Druckerpapier", 1m, 100m));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(PurchasingDocuments.Invoice, input with
        {
            DocumentDate = InMay(7), SupplyDate = InMay(7), SupplyDateTo = null, Fields = new Dictionary<string, JsonElement> { [PurchasingDocuments.ExternalNumber] = JsonSerializer.SerializeToElement("B-17") },
        }));
        var byHand = await app.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().ApproveAsync(draft.Id));
        Assert.Equal([byHand.Number!], Missing(await PreviewAsync(admin, MayRange)));

        // and two whose files are gone: the bytes of one, the stored PDF of the other
        await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            foreach (var key in await db.Set<StoredFile>().Where(f => f.FileName == "rechnung.xml").Select(f => f.StorageKey).ToListAsync())
            {
                await sp.GetRequiredService<IFileStore>().DeleteAsync(key);
            }

            await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == sale.Id && a.Kind == DocumentArtifactKind.Pdf).ExecuteDeleteAsync();
        });
        string[] gone = [paper.Number!, byHand.Number!, sale.Number!];
        var preview = await PreviewAsync(admin, MayRange);
        Assert.True(preview.CanExport);
        Assert.Equal(gone.Order(), Missing(preview).Order());

        using var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id);
        Assert.Equal("Belege/" + DatevText.Reference(kept.Number!).Replace('/', '-'), Assert.Single(zip.Entries.Where(e => e.FullName.StartsWith("Belege/", StringComparison.Ordinal)).Select(e => e.FullName[..e.FullName.LastIndexOf('.')]).Distinct()));
        Assert.Equal(4, Rows(zip).Select(r => r[10]).Distinct().Count());
        var list = Text(zip, "Nicht-im-Export.csv", Encoding.UTF8);
        Assert.All(gone, number => Assert.Contains(number, list, StringComparison.Ordinal));
        Assert.DoesNotContain(kept.Number!, list, StringComparison.Ordinal);

        static IReadOnlyList<string> Missing(DatevPreviewDto preview) => Assert.Single(preview.Notices, n => n.Code == "paper").Examples;
    }

    [DatabaseFact]
    public async Task The_sum_of_the_revenue_bookings_equals_the_issued_invoices_of_the_period()
    {
        var (_, admin, contact) = await StartAsync();
        for (var i = 1; i <= 6; i++)
        {
            await app.InvoiceOnAsync(admin, contact, InMay(i), 0.33m + i);
        }

        await app.InvoiceOnAsync(admin, contact, InMay(8), 50.05m, rate: "reduced");
        await app.InvoiceOnAsync(admin, contact, InMay(8), 70m, change: Case(TaxCaseKeys.ReverseCharge));
        await app.InvoiceOnAsync(admin, await app.FrenchAsync(admin), InMay(9), 100m, change: Case(TaxCaseKeys.IntraEuSupply));
        await app.InvoiceOnAsync(admin, contact, InMay(9), 200m, dated: new DateOnly(2026, 6, 1)); // its tax counts in May, its booking is of June
        var part = await app.InvoiceOnAsync(admin, contact, InMay(10), 200m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, part.Id), 0.5m)); // of June

        foreach (var range in new[] { MayRange, JuneRange })
        {
            var issued = (await app.AsAsync(admin, sp => sp.GetRequiredService<IInvoiceReader>().IssuedAsync(range.From, range.To))).Sum(i => i.Invoice.Payable);
            var preview = await PreviewAsync(admin, range);
            Assert.Equal(issued, preview.Sources.Single(s => s.Source == DatevSource.Invoices).Total);
            var export = await ExportAsync(admin, range);
            using var zip = await ZipAsync(admin, export.Id);
            var rows = Rows(zip);
            Assert.Equal(issued, rows.Where(r => r[7].StartsWith('8')).Sum(Signed));
            if (range == MayRange)
            {
                // the VAT id of the customer stands beside the delivery into the EU
                Assert.Contains(rows, r => r[7] == "8125" && r.Contains("FR40303265045"));
            }
            else
            {
                Assert.Contains(preview.Notices, n => n.Code == "tax_day");
            }
        }
    }

    [DatabaseFact]
    public async Task Payments_with_cash_discount_reversals_and_suppliers_are_booked_on_the_money_accounts()
    {
        var (_, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 200m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 30 });
        var paid = await PayByAsync(admin, invoice.Id, 233.24m, InMay(20), "transfer", 4.76m);
        var bill = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Terms = "#SKONTO#TAGE=14#PROZENT=2.00#\n" });
        await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(bill.Id, new SupplierPaymentInput { Amount = 233.24m, CashDiscount = 4.76m, Date = new DateOnly(2026, 6, 12), Method = "transfer" }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(paid.Id, new ReverseInput("Zurueck")));

        var may = await ExportAsync(admin, MayRange);
        using (var zip = await ZipAsync(admin, may.Id))
        {
            var rows = Rows(zip);
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("233,24", "S", "1200", "10000"));
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("4,76", "H", "10000", "8736"));
        }

        var june = await ExportAsync(admin, JuneRange);
        using (var zip = await ZipAsync(admin, june.Id))
        {
            var rows = Rows(zip);
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("233,24", "H", "1200", "10000")); // it came back
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("4,76", "S", "10000", "8736"));
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("233,24", "H", "1200", "70000"));
            Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("4,76", "S", "70000", "3736"));
        }
    }

    [DatabaseFact]
    public async Task A_fee_without_an_account_waits_for_it_and_its_payment_goes_out_once()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var paid = await app.AsAsync(admin, async sp =>
        {
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice.Id))!.Item;
            return await sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = InMay(20), Amount = 124m, Method = "transfer", ContactId = contact, Allocations = [new AllocationInput(item.Id, 119m)] });
        });
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().BookFeeAsync(paid.Id, new FeeInput(5m)));
        var both = new DatevRange(MayRange.From, JuneRange.To);

        Assert.Equal(("fee", 5m), Assert.Single((await PreviewAsync(admin, both)).LeftOut.Select(l => (l.Code, l.Amount!.Value))));
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, both)).Id))
        {
            Assert.Equal(["119,00", "119,00", "5,00"], Rows(zip).Select(r => r[0]).Order()); // the invoice, its money, and the five euros nobody owed
        }

        // now it has one: only the fee is left
        Assert.Equal(0, (await PreviewAsync(admin, both)).Bookings);
        await AccountAsync(admin, "Fee~~~~", "2650");
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, both)).Id))
        {
            var fee = Assert.Single(Rows(zip));
            Assert.Equal(("5,00", "S", "10000", "2650"), (fee[0], fee[1], fee[6], fee[7]));
        }

        Assert.Empty((await PreviewAsync(admin, both)).LeftOut);
    }

    // ------------------------------------------------------------------------------------------------------------- settings, rights, API

    [DatabaseFact]
    public async Task Accounts_are_checked_and_follow_the_length()
    {
        var (_, admin, _) = await StartAsync();
        const string revenue = "Revenue~taxable~19~~";
        foreach (var (key, account, automatic, taxKey, code) in new (string, string, bool, string?, string)[]
        {
            ("Revenue~nothing~19~~", "8400", false, null, "place_unknown"),
            ("Expense~~~spaceships~", "4900", false, null, "place_unknown"),
            (revenue, "84000", false, null, "account_invalid"),
            (revenue, "84AB", false, null, "account_invalid"),
            (revenue, "8400", true, "3", "key_and_automatic"),
            (revenue, "8400", false, "abc", "key_invalid"),
            ("Expense~~~goods~", "3400", true, null, "rate_missing"),
        })
        {
            Assert.Equal((key, code), (key, await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAccountsAsync([new DatevAccountInput(key, account, automatic, taxKey)])))));
        }

        // in the order of the value list
        Assert.Equal(
            ["transfer", "cash", "card", "direct-debit", "online"],
            (await SettingsAsync(admin, s => s.AccountsAsync())).Where(a => a.Purpose == DatevPurpose.Money && a.PaymentMethod!.Length > 0).Select(a => a.PaymentMethod));
        var known = await SettingsAsync(admin, s => s.AccountAsync(revenue));
        Assert.Equal(("8400", true, false), (known.Account, known.Automatic, known.Confirmed));
        Assert.StartsWith("https://", (await SettingsAsync(admin, s => s.AccountAsync("Revenue~export~~~"))).Source, StringComparison.Ordinal);
        await AccountAsync(admin, revenue, "8402");
        Assert.Equal("conflict", await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAccountsAsync([new DatevAccountInput(revenue, "8401", Revision: known.Revision)]))));

        await SettingsAsync(admin, s => s.SaveAsync(Numbers with { AccountLength = 6 }));
        var accounts = await SettingsAsync(admin, s => s.AccountsAsync());
        Assert.Equal(("840200", "1000000"), (accounts.Single(a => a.Key == revenue).Account, accounts.Single(a => a.Purpose == DatevPurpose.DebtorCollective).Account));
        await AccountAsync(admin, revenue, "840201");
        Assert.Equal("length_too_short", await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAsync(Numbers))));
        await AccountAsync(admin, revenue, null);
        Assert.Null((await SettingsAsync(admin, s => s.AccountAsync(revenue))).Account);

        foreach (var (input, code) in new[]
        {
            (Numbers with { Consultant = 1000 }, "consultant_invalid"), (Numbers with { Client = 100_000 }, "client_invalid"), (Numbers with { FiscalYearStartMonth = 13 }, "month_invalid"),
            (Numbers with { AccountLength = 9 }, "length_invalid"), (Numbers with { AccountLength = 6, DebtorFrom = 70_000 }, "number_out_of_range"),
        })
        {
            Assert.Equal(code, await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAsync(input))));
        }
    }

    [DatabaseFact]
    public async Task Other_modules_ask_for_the_accounts_of_their_company()
    {
        var (_, admin, _) = await StartAsync();
        await app.AsAsync(admin, async sp =>
        {
            var accounts = sp.GetRequiredService<IDatevAccounts>();
            Assert.True(accounts.Available);
            Assert.Equal(DatevChart.Skr03, await accounts.ChartAsync());
            Assert.Equal(new DatevTarget("8400", string.Empty), await accounts.RevenueAsync("taxable", 19m));
            Assert.Equal(new DatevTarget("3400", string.Empty), await accounts.ExpenseAsync("goods", "input", 19m));
            Assert.Equal(("1000", "10000"), (await accounts.MoneyAsync("cash"), await accounts.PartyAsync(null, DatevRole.Debtor)));
            Assert.Null(await accounts.MoneyAsync("card"));
        });
        var other = TestActors.Admin(await app.CompanyAsync("Fremd"));
        Assert.Null(await app.AsAsync(other, sp => sp.GetRequiredService<IDatevAccounts>().RevenueAsync("taxable", 19m)));
    }

    [DatabaseFact]
    public async Task A_source_needs_the_right_to_read_it_and_a_company_sees_its_own()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var export = await ExportAsync(admin, MayRange);

        // without the invoices neither their bookings nor a file that has them
        var payer = TestActors.Person(company, TaxModule.Read, TaxModule.Export, "payments.read");
        var preview = await PreviewAsync(payer, MayRange with { IncludeExported = true });
        Assert.DoesNotContain(preview.Sources, s => s.Source == DatevSource.Invoices);
        Assert.Equal("forbidden", await RefusedAsync(() => PreviewAsync(payer, MayRange with { Sources = [DatevSource.Invoices] })));
        Assert.Equal("forbidden", await RefusedAsync(() => app.AsAsync(payer, sp => sp.GetRequiredService<DatevExportService>().FileAsync(export.Id))));
        Assert.Equal("forbidden", await RefusedAsync(() => SettingsAsync(payer, s => s.SaveAsync(Numbers))));
        Assert.Equal("forbidden", await RefusedAsync(() => SettingsAsync(TestActors.Person(company, TaxModule.Read), s => s.GetAsync())));

        var stranger = TestActors.Admin(await app.CompanyAsync("Fremd"));
        Assert.Empty((await ExportsAsync(stranger)).Items);
        Assert.Null((await SettingsAsync(stranger, s => s.GetAsync())).Consultant);
        Assert.Equal("not_found", await RefusedAsync(() => app.AsAsync(stranger, sp => sp.GetRequiredService<DatevExportService>().FileAsync(export.Id))));
        Assert.Equal("range_invalid", await RefusedAsync(() => PreviewAsync(admin, new DatevRange(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1)))));
    }

    [DatabaseFact]
    public async Task The_api_sets_up_previews_exports_and_gives_the_file()
    {
        var (company, admin, contact) = await StartAsync(ready: false);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        using var client = app.ClientAs(admin);
        using (var put = await client.PutAsJsonAsync(TaxApi + "datev/settings", Numbers, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var accounts = await client.PostJsonAsync<DatevTemplateInput, List<DatevAccountDto>>(TaxApi + "datev/accounts/template", new DatevTemplateInput(DatevChart.Skr04));
        Assert.Equal("4400", accounts.Single(a => a.Key == "Revenue~taxable~19~~").Account);
        using (var put = await client.PutAsJsonAsync(TaxApi + "datev/accounts", new[] { new DatevAccountInput("Revenue~taxable~19~~", "4401", true) }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        const string preview = "datev/preview?from=2026-05-01&to=2026-05-31";
        Assert.True((await client.GetJsonAsync<DatevPreviewDto>(TaxApi + preview + "&sources=Invoices")).CanExport);
        var export = await client.PostJsonAsync<DatevRange, DatevExportDto>(TaxApi + "datev/exports", MayRange);
        Assert.Equal(export.Id, Assert.Single((await client.GetJsonAsync<PageResult<DatevExportDto>>(TaxApi + "datev/exports")).Items).Id);
        using (var file = await client.GetAsync(new Uri(TaxApi + "datev/exports/" + export.Id + "/file", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.OK, "application/zip"), (file.StatusCode, file.Content.Headers.ContentType!.MediaType));
            Assert.Equal(export.Size, (await file.Content.ReadAsByteArrayAsync()).LongLength);
        }

        using (var twice = await client.PostJsonAsync(TaxApi + "datev/exports", MayRange))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, twice.StatusCode);
        }

        // without the right to export
        using var reader = app.ClientAs(TestActors.Person(company, TaxModule.Read, "invoicing.read"));
        foreach (var path in new[] { "datev/settings", "datev/accounts", preview, "datev/exports", "datev/exports/" + export.Id + "/file" })
        {
            using var answer = await reader.GetAsync(new Uri(TaxApi + path, UriKind.Relative));
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, answer.StatusCode));
        }

        using var post = await reader.PostJsonAsync(TaxApi + "datev/exports", MayRange);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
    }

    [DatabaseFact]
    public async Task The_pages_lead_from_a_gap_to_its_account_and_to_the_file()
    {
        var (company, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await PayByAsync(admin, invoice.Id, 119m, InMay(20), "card");
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync("/tax/Datev", "DATEV-Export");
        Assert.Contains("data-gap-key=\"Money~~~~card\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"datev-export\"", html, StringComparison.Ordinal);

        const string form = "/tax/Datev/Account?key=Money~~~~card&period=2026-05";
        await client.AssertPageAsync(form);
        using (var wrong = await client.PostFormAsync(form, new Dictionary<string, string> { ["Account"] = "13", ["next"] = "false" }))
        {
            Assert.Contains("Gib ein Konto mit 4 Ziffern an.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync(form, new Dictionary<string, string> { ["Account"] = "1360", ["next"] = "false" }))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/tax/Datev?period=2026-05"), (saved.StatusCode, saved.Headers.Location?.OriginalString));
        }

        // "save and next" goes to the next one nobody has filled or confirmed
        using (var next = await client.PostFormAsync("/tax/Datev/Account?key=Revenue~taxable~19~~", new Dictionary<string, string> { ["Account"] = "8400", ["Automatic"] = "true", ["next"] = "true" }))
        {
            Assert.Equal("/tax/Datev/Account?key=" + Uri.EscapeDataString("Revenue~taxable~7~~"), next.Headers.Location?.OriginalString);
        }

        Assert.Contains("data-slot=\"Revenue~taxable~19~~\" data-account=\"8400\" data-confirmed=\"true\"", await client.AssertPageAsync("/tax/Datev/Accounts", "Konten"), StringComparison.Ordinal);
        await client.AssertPageAsync("/tax/Datev/Settings", "Einstellungen");
        Assert.Contains("id=\"datev-export\"", await client.TextAsync("/tax/Datev?period=2026-05"), StringComparison.Ordinal);
        using (var done = await client.PostFormAsync("/tax/Datev?period=2026-05", new Dictionary<string, string>(), "/tax/Datev?handler=Export&period=2026-05"))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        html = await client.TextAsync("/tax/Datev?period=2026-05");
        Assert.Contains("data-exported=\"2\"", html, StringComparison.Ordinal);
        var export = Assert.Single((await ExportsAsync(admin)).Items);
        using (var file = await client.GetAsync(new Uri("/tax/Datev?handler=File&id=" + export.Id, UriKind.Relative)))
        {
            Assert.Equal("application/zip", file.Content.Headers.ContentType!.MediaType);
        }

        // who only exports changes no account
        using var clerk = app.ClientAs(TestActors.Person(company, TaxModule.Read, TaxModule.Export, "invoicing.read"));
        html = await clerk.AssertPageAsync("/tax/Datev/Accounts");
        Assert.DoesNotContain("data-template=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/tax/Datev/Account?key", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_demo_data_sets_the_export_up_once()
    {
        var admin = TestActors.Admin(await app.CompanyAsync("Demo"));
        for (var i = 0; i < 2; i++)
        {
            await app.AsAsync(admin, sp => sp.GetServices<IDemoData>().Single(d => d.Key == "datev").SeedAsync(new DemoContext(new DateOnly(2026, 6, 15)) { CompanyId = admin.CompanyId!.Value }, CancellationToken.None));
        }

        var settings = await SettingsAsync(admin, s => s.GetAsync());
        Assert.Equal((1001, 1), (settings.Consultant, settings.Client));
        Assert.Equal("1360", (await SettingsAsync(admin, s => s.AccountAsync("Money~~~~card"))).Account);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync(bool ready = true, bool individual = false, Func<MatBiz.Contracts.Contacts.ContactInput, MatBiz.Contracts.Contacts.ContactInput>? change = null)
    {
        var company = await app.CompanyAsync("Datev");
        var admin = TestActors.Admin(company);
        if (ready)
        {
            await SettingsAsync(admin, async s =>
            {
                await s.SaveAsync(Numbers with { PartyMode = individual ? DatevPartyMode.Individual : DatevPartyMode.Collective });
                await s.ApplyTemplateAsync(DatevChart.Skr03);
                await s.SaveAccountsAsync([new DatevAccountInput("Expense~~~-~", "4900")]);
            });
        }

        return (company, admin, await app.CustomerAsync(admin, change));
    }

    private Task<T> SettingsAsync<T>(BizActor actor, Func<DatevSettingsService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<DatevSettingsService>()));

    private Task SettingsAsync(BizActor actor, Func<DatevSettingsService, Task> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<DatevSettingsService>()));

    private Task AccountAsync(BizActor actor, string key, string? account) => SettingsAsync(actor, s => s.SaveAccountsAsync([new DatevAccountInput(key, account)]));

    private Task<DatevPreviewDto> PreviewAsync(BizActor actor, DatevRange range) => app.AsAsync(actor, sp => sp.GetRequiredService<DatevExportService>().PreviewAsync(range));

    private Task<DatevExportDto> ExportAsync(BizActor actor, DatevRange range) => app.AsAsync(actor, sp => sp.GetRequiredService<DatevExportService>().CreateAsync(range));

    private Task<PageResult<DatevExportDto>> ExportsAsync(BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<DatevExportService>().ListAsync(new PageQuery()));

    private Task<string?> PartyAsync(BizActor actor, Guid contact) => app.AsAsync(actor, sp => sp.GetRequiredService<IDatevAccounts>().PartyAsync(contact, DatevRole.Debtor));

    private Task<PaymentDto> PayByAsync(BizActor actor, Guid invoice, decimal amount, DateOnly day, string method, decimal discount = 0m) => app.AsAsync(actor, async sp =>
    {
        var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
        return await sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = day, Amount = amount, Method = method, Allocations = [new AllocationInput(item.Id, amount, discount)] });
    });

    private async Task<ZipArchive> ZipAsync(BizActor actor, Guid export)
    {
        await using var content = (await app.AsAsync(actor, sp => sp.GetRequiredService<DatevExportService>().FileAsync(export))).Content;
        var copy = new MemoryStream();
        await content.CopyToAsync(copy);
        return new ZipArchive(copy);
    }

    private static async Task<string> RefusedAsync(Func<Task> action) => (await Assert.ThrowsAnyAsync<BizException>(action)).Code;

    private static Encoding Windows1252() => CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static string Text(ZipArchive zip, string name, Encoding encoding)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open(), encoding, detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd().TrimStart('\uFEFF');
    }

    /// <summary>The bookings of every batch.</summary>
    private static List<List<string>> Rows(ZipArchive zip) =>
        [.. zip.Entries.Where(e => e.FullName.StartsWith("EXTF_Buchungsstapel", StringComparison.Ordinal)).SelectMany(e => Table(Text(zip, e.FullName, Windows1252())))];

    /// <summary>The rows below the header and the headings, read as the format quotes them.</summary>
    private static List<List<string>> Table(string text) => [.. text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(line =>
    {
        List<string> cells = [];
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (line[i] == ';' && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(line[i]);
            }
        }

        cells.Add(cell.ToString());
        return cells;
    })];

    /// <summary>The amount as the customer owes it: debit is more.</summary>
    private static decimal Signed(List<string> row) => decimal.Parse(row[0].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * (row[1] == "S" ? 1 : -1);
}
