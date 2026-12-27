using System.Net;
using System.Text;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Tax;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>What happens when something changed between two exports, or since the period of one: settings, accounts, addresses, forms from before.</summary>
public sealed partial class DatevExportTests
{
    private const string Revenue19 = "Revenue~taxable~19~~";

    private static readonly DatevSettingsInput Each = Numbers with { PartyMode = DatevPartyMode.Individual };

    // ------------------------------------------------------------------------------------------------------------- small business

    [DatabaseFact]
    public async Task Input_tax_goes_by_the_kept_return_of_the_period_and_not_by_the_company_of_today()
    {
        // a clock of its own: only a month that is over has a return
        await using var own = new TaxFactory();
        var tests = new DatevExportTests(own);
        var (company, admin, _) = await tests.StartAsync();
        await own.VendorsAsync(admin);
        var bill = await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Terms = "#SKONTO#TAGE=30#PROZENT=2.00#\n" });
        await own.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(bill.Id, new SupplierPaymentInput { Amount = 233.24m, CashDiscount = 4.76m, Date = new DateOnly(2026, 6, 12), Method = "transfer" }));
        own.Clock.Advance(TimeSpan.FromDays(16)); // 1 July
        await own.MasterAsync(company, m => m with { SmallBusiness = true });

        // nobody kept whether the tax was taken off: the invoice is named, and its payment because of the cash discount
        var preview = await tests.PreviewAsync(admin, JuneRange);
        var gap = Assert.Single(preview.Gaps);
        Assert.Equal((DatevGapCode.InputTaxUnclear, null, 2, bill.Number, false), (gap.Code, gap.Key, gap.Count, Assert.Single(gap.Examples), preview.CanExport));
        Assert.Null(await GoodsAsync());

        await own.MasterAsync(company, m => m with { SmallBusiness = false });
        await own.ReturnsAsync(admin, r => r.FinalizeAsync(June));
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        Assert.Empty((await tests.PreviewAsync(admin, JuneRange)).Gaps);
        Assert.Equal(new DatevTarget("3400", string.Empty), await GoodsAsync());
        using var zip = await tests.ZipAsync(admin, (await tests.ExportAsync(admin, JuneRange)).Id);
        var rows = Rows(zip);
        Assert.Contains(rows, r => (r[0], r[1], r[6], r[7], r[8]) == ("238,00", "H", "70000", "4900", "0009"));
        Assert.Contains(rows, r => (r[0], r[1], r[6], r[7]) == ("4,76", "S", "70000", "3736"));

        Task<DatevTarget?> GoodsAsync() => own.AsAsync(admin, sp => sp.GetRequiredService<IDatevAccounts>().ExpenseAsync("goods", "input", 19m, new DateOnly(2026, 6, 15)));
    }

    // ------------------------------------------------------------------------------------------------------------- the tax does not fit

    [DatabaseFact]
    public async Task A_document_whose_tax_does_not_fit_its_rate_stays_out_and_one_rounded_per_line_goes_with_a_notice()
    {
        var (_, admin, _) = await StartAsync(individual: true);
        await app.VendorsAsync(admin);
        var wrong = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5), Lines = [new("Lautsprecher", 1m, 100m)], TaxOff = -9m }, "So bekommen");
        var preview = await PreviewAsync(admin, MayRange);
        Assert.Equal(("tax", 110m, wrong.Number, false, 0), (preview.LeftOut.Single().Code, preview.LeftOut.Single().Amount, preview.LeftOut.Single().Examples.Single(), preview.CanExport, preview.Bookings));
        Assert.Empty(preview.Gaps);

        var rounded = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", Date = InMay(7), Supply = InMay(5), Lines = [.. Enumerable.Range(1, 8).Select(i => new PaperLine("Kabel " + i, 1m, 10m))], TaxOff = 0.05m }, "So bekommen");
        preview = await PreviewAsync(admin, MayRange);
        Assert.Equal([rounded.Number!], preview.Notices.Single(n => n.Code == "tax_differs").Examples);
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id))
        {
            Assert.Equal(DatevText.Reference(rounded.Number!), Assert.Single(Rows(zip))[10]);
            Assert.Contains(wrong.Number!, Text(zip, "Nicht-im-Export.csv", Encoding.UTF8), StringComparison.Ordinal);
            Assert.Single(zip.Entries, e => e.FullName.StartsWith("Belege/", StringComparison.Ordinal));
        }

        // it was not exported, so it is not noted as such
        Assert.Equal("tax", Assert.Single((await PreviewAsync(admin, MayRange)).LeftOut).Code);
    }

    [DatabaseFact]
    public async Task A_document_to_book_by_hand_is_named_when_it_came_after_the_export_of_its_month()
    {
        var (_, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var listed = await app.ApprovedAsync(admin, Wrong("A-1", 6), "So bekommen");
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id))
        {
            Assert.Contains(listed.Number!, Text(zip, "Nicht-im-Export.csv", Encoding.UTF8), StringComparison.Ordinal);
        }

        // the adviser has it on the list of May
        Assert.DoesNotContain((await PreviewAsync(admin, JuneRange)).Notices, n => n.Code is "earlier" or "earlier_by_hand");

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        var late = await app.ApprovedAsync(admin, Wrong("A-2", 28), "So bekommen");
        var notices = (await PreviewAsync(admin, JuneRange)).Notices;
        Assert.Equal([late.Number!], notices.Single(n => n.Code == "earlier_by_hand").Examples);
        Assert.DoesNotContain(notices, n => n.Code == "earlier");

        static SupplierPaper Wrong(string number, int day) => new() { Number = number, Date = InMay(day), Supply = InMay(day), Lines = [new("Lautsprecher", 1m, 100m)], TaxOff = -9m };
    }

    // ------------------------------------------------------------------------------------------------------------- what came after its month

    [DatabaseFact]
    public async Task Whatever_moves_no_money_but_has_a_booking_is_named_when_it_came_after_the_export_of_its_month()
    {
        var (_, admin, contact) = await StartAsync();
        var rest = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var later = await app.InvoiceOnAsync(admin, contact, InMay(5), 100m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 30 });
        var free = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = InMay(20), Amount = 116.62m, Method = "transfer", ContactId = contact }));
        await ExportAsync(admin, MayRange);
        Assert.Empty(await EarlierAsync());

        // a rest written off without an account can wait for ever: it is left out, not forgotten
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().WriteOffAsync(await ItemAsync(sp, rest.Id), new WriteOffInput(null, "Kulanz", InMay(31))));
        Assert.Empty(await EarlierAsync());
        await AccountAsync(admin, "WriteOff~~~~", "2400");
        await AccountAsync(admin, "WriteOff~taxable~19~~", "2406");
        Assert.Equal([rest.Number!], await EarlierAsync());

        // the rest of a payment goes to an invoice, with the cash discount
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().AllocateAsync(free.Id, new AllocateInput([new AllocationInput(await ItemAsync(sp, later.Id), 116.62m, 2.38m)], InMay(31))));
        Assert.Equal(new[] { rest.Number!, later.Number! }.Order(), (await EarlierAsync()).Order());
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id))
        {
            Assert.Equal([("119,00", "2406"), ("2,38", "8736")], Rows(zip).Select(r => (r[0], r[7])).Order());
        }

        Assert.Empty(await EarlierAsync());

        async Task<IReadOnlyList<string>> EarlierAsync() => (await PreviewAsync(admin, JuneRange)).Notices.SingleOrDefault(n => n.Code == "earlier")?.Examples ?? [];
    }

    [DatabaseFact]
    public async Task An_offset_is_no_booking_and_never_named()
    {
        var (_, admin, contact) = await StartAsync();
        var first = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await PayByAsync(admin, first.Id, 119m, InMay(10), "transfer");
        var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, first.Id), 1m)); // of June
        var second = await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        await ExportAsync(admin, new DatevRange(MayRange.From, JuneRange.To));
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().OffsetAsync(new OffsetInput(await ItemAsync(sp, credit.Id), await ItemAsync(sp, second.Id), Date: new DateOnly(2026, 6, 15))));
        var july = await PreviewAsync(admin, new DatevRange(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)));
        Assert.DoesNotContain(july.Notices, n => n.Code is "earlier" or "earlier_by_hand");
        Assert.Empty((await PreviewAsync(admin, JuneRange)).LeftOut);
    }

    [DatabaseFact]
    public async Task A_written_off_rest_goes_out_without_the_accounts_of_what_is_exported()
    {
        // the cancellation takes back a cash discount and a write-off in one record: the first is exported, the second waits
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 200m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 60 });
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().WriteOffAsync(await ItemAsync(sp, invoice.Id), new WriteOffInput(10m, "Kulanz", InMay(5))));
        await PayByAsync(admin, invoice.Id, 223.44m, InMay(20), "transfer", 4.56m);
        await app.CancelAsync(admin, invoice.Id);
        await PaymentsFactory.DispatchAsync(app);
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, JuneRange)).Id))
        {
            Assert.Contains(Rows(zip), r => (r[0], r[1], r[7]) == ("4,56", "S", "8736"));
        }

        foreach (var (key, account) in new[] { ("DiscountGranted~taxable~19~~", (string?)null), ("DiscountGranted~~~~", null), ("WriteOff~~~~", "2400"), ("WriteOff~taxable~19~~", "2406") })
        {
            await AccountAsync(admin, key, account);
        }

        Assert.Empty((await PreviewAsync(admin, JuneRange)).Gaps);
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, JuneRange)).Id))
        {
            Assert.Equal([("10,00", "S", "2406")], Rows(zip).Select(r => (r[0], r[1], r[7])));
        }
    }

    // ------------------------------------------------------------------------------------------------------------- personal accounts

    [DatabaseFact]
    public Task Payments_and_counter_documents_stay_on_the_collective_account_of_their_document() => FollowAsync(DatevPartyMode.Collective, "10000", "70000");

    [DatabaseFact]
    public Task Payments_and_counter_documents_stay_on_the_own_account_of_their_document() => FollowAsync(DatevPartyMode.Individual, "10001", "70001");

    [DatabaseFact]
    public async Task A_payment_the_bank_booked_in_a_closed_month_is_in_the_present_one_and_names_the_day_of_the_bank()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(20), 100m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
        await app.LockAsync(admin, PeriodKit.May);
        var before = await app.ReturnAsync(admin, May);
        await app.AsAsync(admin, async sp =>
        {
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice.Id))!.Item;
            return await sp.GetRequiredService<IPaymentBooking>().RecordAsync("bank", "k1", new PaymentInput
            {
                Date = Invoicing.InvoicingFactory.Today, PaidOn = InMay(28), Amount = 116.62m, Method = "transfer", Reference = new string('x', 80), Allocations = [new AllocationInput(item.Id, 116.62m, 2.38m)],
            });
        });

        // the discount lowers the tax of June, for it was booked then
        var after = await app.ReturnAsync(admin, May);
        Assert.Equal(before.Fields.Select(f => (f.Key, f.Base, f.Tax)), after.Fields.Select(f => (f.Key, f.Base, f.Tax)));
        Assert.Equal(-2m, Of(await app.ReturnAsync(admin, June), "81").Base);
        Assert.Equal(1, (await ExportAsync(admin, MayRange)).Bookings);
        using var zip = await ZipAsync(admin, (await ExportAsync(admin, JuneRange)).Id);
        var rows = Rows(zip);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("1506", r[9]));
        Assert.All(rows, r => Assert.StartsWith("Bank 28.05.2026 ", r[13], StringComparison.Ordinal));
        Assert.True((await app.LocksAsync(admin, l => l.VerifyAsync())).Passed);
    }

    private async Task FollowAsync(DatevPartyMode before, string debtor, string creditor)
    {
        var (_, admin, contact) = await StartAsync(individual: before == DatevPartyMode.Individual);
        await app.VendorsAsync(admin);
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(20), 200m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 60 });
        var taken = await app.InvoiceOnAsync(admin, contact, InMay(21), 50m);
        var bill = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(25), Supply = InMay(25), Terms = "#SKONTO#TAGE=30#PROZENT=2.00#\n" });
        await ExportAsync(admin, MayRange);

        var after = before == DatevPartyMode.Individual ? DatevPartyMode.Collective : DatevPartyMode.Individual;
        await SettingsAsync(admin, s => s.SaveAsync(Numbers with { PartyMode = after }));
        var paid = await PayByAsync(admin, invoice.Id, 233.24m, new DateOnly(2026, 6, 2), "transfer", 4.76m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(paid.Id, new ReverseInput("Zurueck")));
        await app.CancelAsync(admin, taken.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(bill.Id, new SupplierPaymentInput { Amount = 233.24m, CashDiscount = 4.76m, Date = new DateOnly(2026, 6, 12), Method = "transfer" }));
        var fresh = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 3), 10m);

        using var zip = await ZipAsync(admin, (await ExportAsync(admin, JuneRange)).Id);
        var rows = Rows(zip);
        Assert.Equal(8, rows.Count);
        var other = Assert.Single(rows, r => r[10] == DatevText.Reference(fresh.Number!));
        Assert.Equal(after == DatevPartyMode.Collective ? "10000" : "10001", other[6]);
        foreach (var row in rows.Where(r => r != other))
        {
            var isMoney = row[6] == "1200";
            Assert.Equal(row[0] is "233,24" && row[7] == creditor || row[7] == "3736" ? creditor : debtor, isMoney ? row[7] : row[6]);
        }
    }

    [DatabaseFact]
    public async Task An_offset_between_two_accounts_is_named_for_the_tax_adviser_and_not_booked()
    {
        var (_, admin, contact) = await StartAsync();
        var first = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await PayByAsync(admin, first.Id, 119m, InMay(10), "transfer");
        var ledger = await BookingsAsync(MayRange); // on 10000
        await SettingsAsync(admin, s => s.SaveAsync(Each));
        var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, first.Id), 1m));
        var second = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 3), 100m);
        var offset = await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().OffsetAsync(new OffsetInput(await ItemAsync(sp, credit.Id), await ItemAsync(sp, second.Id))));

        var line = Assert.Single((await PreviewAsync(admin, JuneRange)).LeftOut);
        Assert.Equal(("transfer", 1, 119m), (line.Code, line.Count, line.Amount));
        ledger.AddRange(await BookingsAsync(JuneRange, (119m, "10000", "10001", [credit.Number!, second.Number!])));

        // with what the list says both accounts are even, as in MatBiz; the next export does not ask for it again
        Assert.Equal((-119m, 119m), (Balance(ledger, "10000"), Balance(ledger, "10001")));
        Assert.Empty((await PreviewAsync(admin, JuneRange)).LeftOut);

        // taken back: the same the other way
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(offset.Id, new ReverseInput("Zurueck")));
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 4), 1m);
        await BookingsAsync(JuneRange, (119m, "10001", "10000", [credit.Number!, second.Number!]));

        Task<List<List<string>>> BookingsAsync(DatevRange range, params (decimal Amount, string Debit, string Credit, string[] Numbers)[] transfers) => ExportedAsync(admin, range, transfers);
    }

    [DatabaseFact]
    public async Task The_rest_of_a_payment_on_another_account_than_its_document_is_named_and_its_reversal_goes_back_where_the_money_came_in()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var ledger = await ExportedAsync(admin, MayRange); // on 10000
        await SettingsAsync(admin, s => s.SaveAsync(Each));
        var paid = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = InMay(25), Amount = 119m, Method = "transfer", ContactId = contact }));
        ledger.AddRange(await ExportedAsync(admin, MayRange)); // on 10001
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<PaymentService>().AllocateAsync(paid.Id, new AllocateInput([new AllocationInput(await ItemAsync(sp, invoice.Id), 119m)], InMay(31))));

        // it came after the export of May, so June names it too
        Assert.Equal([invoice.Number!], (await PreviewAsync(admin, JuneRange)).Notices.Single(n => n.Code == "earlier_by_hand").Examples);
        await app.InvoiceOnAsync(admin, contact, InMay(30), 1m);
        ledger.AddRange(await ExportedAsync(admin, MayRange, (119m, "10001", "10000", [invoice.Number!])));
        Assert.DoesNotContain((await PreviewAsync(admin, JuneRange)).Notices, n => n.Code == "earlier_by_hand");

        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(paid.Id, new ReverseInput("Geplatzt")));
        ledger.AddRange(await ExportedAsync(admin, JuneRange, (119m, "10000", "10001", [invoice.Number!])));
        Assert.Equal((119m, 1.19m), (Balance(ledger, "10000"), Balance(ledger, "10001"))); // both moves cancel out, whether somebody made them or not
        Assert.Contains(ledger, r => (r[0], r[1], r[6], r[7]) == ("119,00", "H", "1200", "10001"));
    }

    [DatabaseFact]
    public async Task An_offset_with_a_supplier_between_two_accounts_is_named_once()
    {
        var (_, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var bill = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await ExportedAsync(admin, MayRange); // on 70000
        await SettingsAsync(admin, s => s.SaveAsync(Each));
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Lines = [new("Bonus", 1m, 50m)] });
        var offset = await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().OffsetAsync(credit.Id, new SupplierOffsetInput(bill.Id)));
        await ExportedAsync(admin, JuneRange, (59.50m, "70000", "70001", [credit.Number!, bill.Number!]));

        await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().ReverseAsync(offset.Id, new ReverseInput("Zurueck")));
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-2" });
        await ExportedAsync(admin, JuneRange, (59.50m, "70001", "70000", [credit.Number!, bill.Number!]));
    }

    [DatabaseFact]
    public async Task A_contact_gets_its_number_only_with_a_booking()
    {
        var (_, admin, contact) = await StartAsync(individual: true);
        await app.VendorsAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var wrong = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5), Lines = [new("Lautsprecher", 1m, 100m)], TaxOff = -9m }, "So bekommen");
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id))
        {
            Assert.Equal(["10001"], Table(Text(zip, "EXTF_Debitoren-Kreditoren.csv", Windows1252())).Select(r => r[0]));
        }

        Assert.Null(await CreditorAsync());
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", Date = InMay(7), Supply = InMay(5) });
        await ExportAsync(admin, MayRange);
        Assert.Equal("70001", await CreditorAsync());

        Task<string?> CreditorAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<IDatevAccounts>().PartyAsync(wrong.ContactId, DatevRole.Creditor));
    }

    [DatabaseFact]
    public async Task A_former_collective_account_stays_one_when_the_accounts_become_longer()
    {
        var (_, admin, first) = await StartAsync();
        var second = await app.CustomerAsync(admin, c => c with { Name = "Zweiter" });
        var invoice = await app.InvoiceOnAsync(admin, first, InMay(4), 100m);
        await ExportAsync(admin, MayRange); // on 10000
        await AccountAsync(admin, "DebtorCollective~~~~", null);
        await SettingsAsync(admin, s => s.SaveAsync(Each with { AccountLength = 5, DebtorFrom = 100_000 }));
        await app.InvoiceOnAsync(admin, second, new DateOnly(2026, 6, 2), 10m);
        await PayByAsync(admin, invoice.Id, 119m, new DateOnly(2026, 6, 3), "transfer");
        using var zip = await ZipAsync(admin, (await ExportAsync(admin, JuneRange)).Id);
        Assert.Equal([("11,90", "100001", "84000"), ("119,00", "12000", "100000")], Rows(zip).Select(r => (r[0], r[6], r[7])).Order());
        Assert.Equal("100001", await PartyAsync(admin, second));
    }

    [DatabaseFact]
    public async Task A_former_collective_account_goes_to_no_customer()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await ExportAsync(admin, MayRange); // on 10000
        await AccountAsync(admin, "DebtorCollective~~~~", null);
        await SettingsAsync(admin, s => s.SaveAsync(Each with { DebtorFrom = 10_000 }));
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 2), 100m);
        await ExportAsync(admin, JuneRange);
        Assert.Equal("10001", await PartyAsync(admin, contact));
    }

    [DatabaseFact]
    public async Task The_number_of_a_customer_becomes_no_collective_account()
    {
        var (_, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        await AccountAsync(admin, "DebtorCollective~~~~", null);
        await AccountAsync(admin, "CreditorCollective~~~~", null);
        await SettingsAsync(admin, s => s.SaveAsync(Each with { DebtorFrom = 10_000, CreditorFrom = 70_000 }));
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Date = InMay(6), Supply = InMay(5) });
        await ExportAsync(admin, MayRange);
        Assert.Equal("10000", await PartyAsync(admin, contact));

        foreach (var (key, account) in new[] { ("DebtorCollective~~~~", "10000"), ("CreditorCollective~~~~", "70000") })
        {
            var refused = await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() => AccountAsync(admin, key, account));
            Assert.Equal(("account_taken", nameof(DatevAccountInput.Account)), (refused.Code, refused.Field));
        }

        // the template leaves them out, so whoever has no contact is a gap and not somebody else
        await SettingsAsync(admin, s => s.ApplyTemplateAsync(DatevChart.Skr03));
        Assert.Null((await SettingsAsync(admin, s => s.AccountAsync("DebtorCollective~~~~"))).Account);
        Assert.Null((await SettingsAsync(admin, s => s.AccountAsync("CreditorCollective~~~~"))).Account);
        await AccountAsync(admin, "DebtorCollective~~~~", "10500");
    }

    [DatabaseFact]
    public async Task An_older_document_does_not_take_the_new_address_away()
    {
        var (_, admin, contact) = await StartAsync(individual: true);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        Assert.Contains("Elbchaussee 211", await PartiesAsync(MayRange), StringComparison.Ordinal);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().UpdateAsync(contact, new ContactInput
        {
            Kind = ContactKind.Company, Name = "Caf\u00e9 Elbblick", IsCustomer = true, Street = "Alsterufer 1", PostalCode = "20354", City = "Hamburg", Country = "DE",
        }, null));
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 2), 100m);
        Assert.Contains("Alsterufer 1", await PartiesAsync(JuneRange), StringComparison.Ordinal);

        // May once more has the address of May: it stays out of the file
        Assert.Null(await PartiesAsync(MayRange with { IncludeExported = true }));

        // and so does the cancellation of an invoice from before, which has the address of that one
        var late = await app.InvoiceOnAsync(admin, contact, InMay(28), 10m);
        await app.CancelAsync(admin, late.Id);
        Assert.Null(await PartiesAsync(JuneRange));

        async Task<string?> PartiesAsync(DatevRange range)
        {
            using var zip = await ZipAsync(admin, (await ExportAsync(admin, range)).Id);
            return zip.GetEntry("EXTF_Debitoren-Kreditoren.csv") is null ? null : Text(zip, "EXTF_Debitoren-Kreditoren.csv", Windows1252());
        }
    }

    [DatabaseFact]
    public async Task A_full_range_goes_on_below_when_its_start_is_lowered()
    {
        var (_, admin, first) = await StartAsync();
        await SettingsAsync(admin, s => s.SaveAsync(Each with { DebtorFrom = 69_999 }));
        var second = await app.CustomerAsync(admin, c => c with { Name = "Zweiter" });
        await app.InvoiceOnAsync(admin, first, InMay(4), 100m);
        await ExportAsync(admin, MayRange);
        await app.InvoiceOnAsync(admin, second, InMay(5), 100m);
        Assert.Equal(DatevGapCode.RangeFull, Assert.Single((await PreviewAsync(admin, MayRange)).Gaps).Code);
        await SettingsAsync(admin, s => s.SaveAsync(Each with { DebtorFrom = 20_000 }));
        Assert.Empty((await PreviewAsync(admin, MayRange)).Gaps);
        await ExportAsync(admin, MayRange);
        Assert.Equal(("69999", "20000"), (await PartyAsync(admin, first), await PartyAsync(admin, second)));
    }

    // ------------------------------------------------------------------------------------------------------------- rights and forms

    [DatabaseFact]
    public async Task Payments_name_documents_and_need_the_right_to_read_them_too()
    {
        var (company, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await PayByAsync(admin, invoice.Id, 119m, InMay(20), "transfer");
        var export = await ExportAsync(admin, MayRange with { Sources = [DatevSource.Payments] });
        var payer = TestActors.Person(company, TaxModule.Read, TaxModule.Export, "payments.read");
        Assert.Empty(await app.AsAsync(payer, sp => sp.GetRequiredService<MatBiz.Tax.Business.DatevExportService>().SourcesAsync()));
        Assert.Equal("forbidden", await RefusedAsync(() => PreviewAsync(payer, MayRange with { Sources = [DatevSource.Payments] })));
        Assert.Equal("forbidden", await RefusedAsync(() => app.AsAsync(payer, sp => sp.GetRequiredService<MatBiz.Tax.Business.DatevExportService>().FileAsync(export.Id))));
        var both = TestActors.Person(company, TaxModule.Read, TaxModule.Export, "payments.read", "invoicing.read");
        Assert.Equal([DatevSource.Invoices, DatevSource.Payments], await app.AsAsync(both, sp => sp.GetRequiredService<MatBiz.Tax.Business.DatevExportService>().SourcesAsync()));
    }

    [DatabaseFact]
    public async Task A_form_from_before_changes_no_account()
    {
        var (_, admin, _) = await StartAsync(ready: false);
        Task SaveAsync(string? account, long? revision) => SettingsAsync(admin, s => s.SaveAccountsAsync([new DatevAccountInput(Revenue19, account, Revision: revision)]));
        async Task<long> RevisionAsync() => (await SettingsAsync(admin, s => s.AccountAsync(Revenue19))).Revision;

        // two opened the empty form: the second one does not win over the first
        Assert.Equal(0, await RevisionAsync());
        await SaveAsync("8400", 0);
        Assert.Equal("conflict", await RefusedAsync(() => SaveAsync("8401", 0)));
        var known = await RevisionAsync();

        // the template came in between; it changes the row and does not make a new one with the same number
        await SettingsAsync(admin, s => s.ApplyTemplateAsync(DatevChart.Skr03));
        Assert.Equal("conflict", await RefusedAsync(() => SaveAsync("8401", known)));

        // taken away and entered again: still another one
        known = await RevisionAsync();
        await SaveAsync(null, known);
        Assert.Null((await SettingsAsync(admin, s => s.AccountAsync(Revenue19))).Account);
        Assert.Equal("conflict", await RefusedAsync(() => SaveAsync("8401", known)));
        Assert.Equal("conflict", await RefusedAsync(() => SaveAsync("8401", 0)));
        await SaveAsync("8402", await RevisionAsync());

        // a place that never had an account has no revision to know
        Assert.Equal("conflict", await RefusedAsync(() => SettingsAsync(admin, s => s.SaveAccountsAsync([new DatevAccountInput("Fee~~~~", "2650", Revision: 3)]))));

        // the template is a form too
        var seen = (await SettingsAsync(admin, s => s.GetAsync())).AccountsRevision;
        await SaveAsync("8403", null);
        Assert.Equal("conflict", await RefusedAsync(() => SettingsAsync(admin, s => s.ApplyTemplateAsync(DatevChart.Skr04, seen))));
        Assert.Equal((DatevChart.Skr03, "8403"), ((await SettingsAsync(admin, s => s.GetAsync())).Chart, (await SettingsAsync(admin, s => s.AccountAsync(Revenue19))).Account));
    }

    [DatabaseFact]
    public async Task The_chart_comes_with_its_accounts_and_with_nothing_else()
    {
        var (_, admin, contact) = await StartAsync();
        using var client = app.ClientAs(admin);
        await SettingsAsync(admin, s => s.ApplyTemplateAsync(DatevChart.Skr04));
        await AccountAsync(admin, "Expense~~~-~", "6300");
        var page = await client.AssertPageAsync("/tax/Datev/Settings", "Einstellungen");
        Assert.Contains("Kontenrahmen: SKR04", page, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Chart\"", page, StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync("/tax/Datev/Settings", new Dictionary<string, string> { ["Consultant"] = "1002", ["Client"] = "2", ["Chart"] = "Skr03", ["Revision"] = "" + (await SettingsAsync(admin, s => s.GetAsync())).Revision, ["FiscalYearStartMonth"] = "1", ["AccountLength"] = "4" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var settings = await SettingsAsync(admin, s => s.GetAsync());
        Assert.Equal((1002, DatevChart.Skr04), (settings.Consultant, settings.Chart));
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        using (var zip = await ZipAsync(admin, (await ExportAsync(admin, MayRange)).Id))
        {
            Assert.Equal("4400", Assert.Single(Rows(zip))[7]);
            Assert.Contains(";\"04\";", Text(zip, "EXTF_Buchungsstapel_20260501_20260531.csv", Windows1252()).Split("\r\n")[0], StringComparison.Ordinal);
        }

        // an own chart starts with no account at all
        using (var none = await client.PostFormAsync("/tax/Datev/Accounts", new Dictionary<string, string> { ["revision"] = "" + (await SettingsAsync(admin, s => s.GetAsync())).AccountsRevision }, "/tax/Datev/Accounts?handler=Template&chart=None"))
        {
            Assert.Equal(HttpStatusCode.Redirect, none.StatusCode);
        }

        settings = await SettingsAsync(admin, s => s.GetAsync());
        Assert.Equal((DatevChart.None, 0), (settings.Chart, settings.Accounts));
    }

    [DatabaseFact]
    public async Task Whoever_only_manages_the_export_finds_its_accounts()
    {
        var (company, _, _) = await StartAsync();
        foreach (var (rights, href) in new (string[] Rights, string? Href)[]
        {
            ([TaxModule.Read, TaxModule.Manage], "/tax/Datev/Accounts?period="), ([TaxModule.Read, TaxModule.Export], "/tax/Datev?period="), ([TaxModule.Read], null),
        })
        {
            using var client = app.ClientAs(TestActors.Person(company, rights));
            var html = await client.AssertPageAsync("/tax");
            Assert.Equal(href is null ? 0 : 2, html.Split("href=\"" + (href ?? "/tax/Datev")).Length - 1); // the tab and the button
            if (href is not null)
            {
                await client.AssertPageAsync(href.Split('?')[0]);
            }
        }
    }

    [DatabaseFact]
    public async Task A_period_at_the_end_of_the_calendar_is_refused_and_no_failure()
    {
        var (_, admin, _) = await StartAsync();
        foreach (var year in new[] { 1999, 3000, 9999 })
        {
            Assert.Equal("range_invalid", await RefusedAsync(() => PreviewAsync(admin, new DatevRange(new DateOnly(year, 12, 1), new DateOnly(year, 12, 31)))));
        }
    }

    /// <summary>Exports <paramref name="range"/>, whose list names exactly <paramref name="transfers"/>, and gives the bookings.</summary>
    private async Task<List<List<string>>> ExportedAsync(BizActor admin, DatevRange range, params (decimal Amount, string Debit, string Credit, string[] Numbers)[] transfers)
    {
        using var zip = await ZipAsync(admin, (await ExportAsync(admin, range)).Id);
        var list = zip.GetEntry("Nicht-im-Export.csv") is null ? [] : Text(zip, "Nicht-im-Export.csv", Encoding.UTF8).Split('\n').Where(l => l.Contains("Umbuchen zwischen", StringComparison.Ordinal)).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal(transfers.Length, list.Count);
        foreach (var ((amount, debit, credit, numbers), line) in transfers.Zip(list))
        {
            Assert.EndsWith(FormattableString.Invariant($";{amount:0.00};EUR;{debit};{credit}"), line, StringComparison.Ordinal);
            Assert.All(numbers, n => Assert.Contains(n, line, StringComparison.Ordinal));
        }

        return Rows(zip);
    }

    /// <summary>What the bookings leave on a personal account: debit is more.</summary>
    private static decimal Balance(List<List<string>> rows, string account) => rows.Sum(r => r[6] == account ? Signed(r) : r[7] == account ? -Signed(r) : 0m);

    private static async Task<Guid> ItemAsync(IServiceProvider services, Guid document) => (await services.GetRequiredService<OpenItemService>().ForDocumentAsync(document))!.Item.Id;
}
