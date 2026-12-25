using System.Text;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Reports;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Reports.Business;
using MatBiz.Tax;
using MatBiz.Tax.Data;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The VAT return over real documents (S-01): which period they belong to, what a figure is made of, what is kept for good.</summary>
[Collection(TaxCollection.Name)]
public sealed class VatReturnTests(TaxFactory app)
{
    [DatabaseFact]
    public async Task A_document_belongs_to_the_period_of_its_supply_date()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(29), 100m, dated: new DateOnly(2026, 6, 2)); // written in June, delivered in May
        await app.InvoiceOnAsync(admin, contact, InMay(20), 10m, change: d => d with { SupplyDateTo = new DateOnly(2026, 6, 3) }, dated: new DateOnly(2026, 6, 3)); // a span: its last day
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 1), 1000m, dated: InMay(30));

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((100m, 19m), Of(may, "81"));
        Assert.Equal((1010m, 191.90m), Of(await app.ReturnAsync(admin, June), "81"));

        // a quarter is the sum of its months
        var quarter = await app.ReturnAsync(admin, new TaxPeriod(2026, TaxPeriodKind.Quarter, 2));
        Assert.Equal((1110m, 210.90m), Of(quarter, "81"));
        Assert.Equal((VatReturnState.Draft, "83", 2026, true, new DateOnly(2026, 6, 10)), (may.State, may.PayableNumber, may.FormYear, may.IsOfficial, may.DueDate));
        Assert.Equal((19m, 0m, 19m), (may.OutputTax, may.InputTax, may.Payable));
    }

    [DatabaseFact]
    public async Task Cancellations_and_credit_notes_take_back_what_the_invoice_brought()
    {
        var (_, admin, contact) = await StartAsync();
        var wrong = await app.InvoiceOnAsync(admin, contact, InMay(4), 500m);
        await app.CancelAsync(admin, wrong.Id);
        var part = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, part.Id), 0.5m));

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((200m, 38m), Of(may, "81")); // the wrong one is gone, the credit note of June is none of May
        Assert.Equal(3, may.Fields.Single(f => f.Key == "81").Documents);
        Assert.Equal((-100m, -19m), Of(await app.ReturnAsync(admin, June), "81"));
    }

    [DatabaseFact]
    public async Task Cash_discount_corrects_the_period_of_the_payment()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(28), 200m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var paid = await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m, new DateOnly(2026, 6, 5));

        Assert.Equal((200m, 38m), Of(await app.ReturnAsync(admin, May), "81"));
        Assert.Equal((-4m, -0.76m), Of(await app.ReturnAsync(admin, June), "81"));
        var entry = Assert.Single((await app.ReturnsAsync(admin, r => r.DocumentsAsync(June, "81"))).Documents.Items);
        Assert.Equal((TaxEntrySource.CashDiscount, invoice.Id, invoice.Number, new DateOnly(2026, 6, 5)), (entry.Source, entry.DocumentId, entry.DocumentNumber, entry.Date));

        // the payment comes back: so does the tax
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(paid.Id, new ReverseInput("Zurueck")));
        var june = await app.ReturnAsync(admin, June);
        Assert.Equal((0m, 0m, 0m), (Of(june, "81").Base, Of(june, "81").Tax, june.Payable));
        Assert.Equal(2, (await app.ReturnsAsync(admin, r => r.DocumentsAsync(June, "81"))).Documents.Matching);
    }

    [DatabaseFact]
    public async Task What_the_company_buys_is_input_tax_and_what_it_owes_itself_stands_on_both_sides()
    {
        var (_, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var bill = await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", Terms = "#SKONTO#TAGE=14#PROZENT=2.00#\n" }); // 200.00 + 38.00
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "A-3", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Ware", 2m, 50m, Percent: 0m, Category: "K")], ExemptionReason = "Intra-EU" });

        var june = await app.ReturnAsync(admin, June);
        Assert.Equal((0m, 38m), Of(june, "66"));
        Assert.Equal(((1000m, 0m), (0m, 190m), (0m, 190m)), (Of(june, "84"), Of(june, "85"), Of(june, "67")));
        Assert.Equal(((100m, 19m), (0m, 19m)), (Of(june, "89"), Of(june, "61")));
        Assert.Equal((209m, 247m, -38m), (june.OutputTax, june.InputTax, june.Payable));
        Assert.Equal((0m, 0m), Of(await app.ReturnAsync(admin, May), "66")); // the paper is of 10 June, it arrived in June

        // cash discount the company takes lowers its input tax
        await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(bill.Id, new SupplierPaymentInput { Amount = 233.24m, CashDiscount = 4.76m, Date = Today, Method = "transfer" }));
        june = await app.ReturnAsync(admin, June);
        Assert.Equal((0m, 37.24m), Of(june, "66"));
        await AddsUpAsync(admin, June, june);
    }

    [DatabaseFact]
    public async Task The_documents_of_a_field_add_up_to_its_figure()
    {
        var (_, admin, contact) = await StartAsync();
        for (var i = 1; i <= 7; i++)
        {
            await app.InvoiceOnAsync(admin, contact, InMay(i), 0.33m + i); // each rounds its own tax
        }

        await app.InvoiceOnAsync(admin, contact, InMay(9), 50m, rate: "reduced");
        await app.InvoiceOnAsync(admin, contact, InMay(9), 70m, change: Case(TaxCaseKeys.ReverseCharge));
        var may = await app.ReturnAsync(admin, May);
        await AddsUpAsync(admin, May, may);

        // over pages, in the order of the days, each one once
        var pages = new List<VatEntryDto>();
        for (var page = 1; page <= 4; page++)
        {
            var part = (await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81", new PageQuery(page, 2)))).Documents;
            Assert.Equal((7, page), (part.Matching, part.Page));
            pages.AddRange(part.Items);
        }

        Assert.Equal(7, pages.Select(p => p.DocumentId).Distinct().Count());
        Assert.Equal(pages.Select(p => p.Date).Order(), pages.Select(p => p.Date));
        Assert.Equal(Of(may, "81"), (pages.Sum(p => p.Base), pages.Sum(p => p.Tax)));
        Assert.StartsWith("/invoicing/", pages[0].Href, StringComparison.Ordinal);
        Assert.Equal("not_found", await CodeAsync(() => app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "99"))));
    }

    [DatabaseFact]
    public async Task A_final_return_keeps_its_figures_and_a_late_document_shows_as_difference()
    {
        var (company, admin, contact) = await StartAsync();
        var first = await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        var draft = await app.ReturnAsync(admin, May);
        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May, new VatFinalizeInput(draft.Stamp)));
        Assert.Equal((VatReturnState.Final, 0, 190m, draft.Stamp), (kept.State, kept.Sequence, kept.Payable, kept.Stamp));
        Assert.Null(kept.Difference);

        // nothing changed: the same return again
        Assert.Equal(kept.ReturnId, (await app.ReturnsAsync(admin, r => r.FinalizeAsync(May))).ReturnId);

        var late = await app.InvoiceOnAsync(admin, contact, InMay(30), 100m, dated: Today);
        var now = await app.ReturnAsync(admin, May);
        Assert.Equal((1000m, 190m), Of(now, "81"));
        Assert.Equal((1, 1), (kept.Documents, now.Documents)); // what it was made of, not what there is now
        Assert.Equal((190m, 19m, 19m), (now.Payable, now.Difference!.Payable, now.Difference.OutputTax));
        Assert.Equal(("81", 100m, 19m), now.Difference.Fields.Select(f => (f.Key, f.Base, f.Tax)).Single());
        Assert.Equal(first.Id, Assert.Single((await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81"))).Documents.Items).DocumentId);
        Assert.Equal([first.Id, late.Id], (await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81", current: true))).Documents.Items.Select(d => d.DocumentId));

        // the corrected one beside the first, which stays as it was
        var corrected = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));
        Assert.Equal((1, 209m, 2), (corrected.Sequence, corrected.Payable, corrected.Documents));
        Assert.Null(corrected.Difference);
        var list = await app.ReturnsAsync(admin, r => r.ListAsync(2026));
        Assert.Equal([(1, 209m), (0, 190m)], list.Select(r => (r.Sequence, r.Payable)));
        Assert.Equal(kept.ReturnId, list[1].Id);

        // not even the program itself changes a figure of a kept return
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<TaxDbContext>();
            (await db.Return.FirstAsync(r => r.AppId == kept.ReturnId)).OutputTax = 1m;
            await db.SaveChangesAsync();
        }));

        // both told their event once
        var events = await app.AsAsync(TestActors.Admin(company), sp =>
            sp.GetRequiredService<TaxDbContext>().OutboxMessage.AsNoTracking().CountAsync(m => m.CompanyId == company && m.Type == TaxEvents.ReturnFinalized));
        Assert.Equal(2, events);
    }

    [DatabaseFact]
    public async Task Two_who_finalize_at_once_make_one_return()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);

        var kept = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.ReturnsAsync(admin, r => r.FinalizeAsync(May))));
        Assert.Single(kept.Select(k => k.ReturnId).Distinct());
        Assert.Single(await app.ReturnsAsync(admin, r => r.ListAsync(2026)));
    }

    [DatabaseFact]
    public async Task A_return_is_kept_only_when_it_can_be()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var draft = await app.DraftOnAsync(admin, contact, InMay(8), 50m);
        Task<string?> CodeOf(TaxPeriod period, VatFinalizeInput? input = null) => CodeAsync(() => app.ReturnsAsync(admin, r => r.FinalizeAsync(period, input)));

        Assert.Equal("period_not_over", await CodeOf(June));
        Assert.Equal("check_open", await CodeOf(May)); // the draft
        Assert.Equal("figures_changed", await CodeOf(May, new VatFinalizeInput("old", true)));
        var check = await app.ReturnsAsync(admin, r => r.CheckAsync(May));
        var point = check.Points.Single(p => !p.Passed);
        Assert.Equal((TaxCheckCodes.Drafts, 1, false), (point.Code, point.Count, check.Passed));
        Assert.Contains(draft.Id.ToString(), point.Items[0].Href, StringComparison.OrdinalIgnoreCase);

        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May, new VatFinalizeInput(AcceptOpen: true)));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(TestActors.Person(company, TaxModule.Read), r => r.FinalizeAsync(May))));

        // handed in: only the day and the reference can still change
        var id = kept.ReturnId!.Value;
        Assert.Equal("date_invalid", await CodeAsync(() => app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(id, new VatSubmittedInput(Today.AddDays(1))))));
        Assert.Equal("date_invalid", await CodeAsync(() => app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(id, new VatSubmittedInput(InMay(31))))));
        Assert.Equal("too_long", await CodeAsync(() => app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(id, new VatSubmittedInput(Today, new string('x', 101))))));
        await app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(id, new VatSubmittedInput(Today, " 4711 ")));
        var submitted = await app.ReturnAsync(admin, May);
        Assert.Equal((VatReturnState.Submitted, Today, "4711", 19m), (submitted.State, submitted.SubmittedDate, submitted.Reference, submitted.Payable));
        Assert.Equal("not_found", await CodeAsync(() => app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(Guid.NewGuid(), new VatSubmittedInput(Today)))));
    }

    [DatabaseFact]
    public async Task A_month_and_its_quarter_are_not_kept_both()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        await app.ReturnsAsync(admin, r => r.FinalizeAsync(new TaxPeriod(2026, TaxPeriodKind.Month, 3)));

        Assert.Equal("period_overlaps", await CodeAsync(() => app.ReturnsAsync(admin, r => r.FinalizeAsync(new TaxPeriod(2026, TaxPeriodKind.Quarter, 1)))));
        Assert.Equal(VatReturnState.Final, (await app.ReturnsAsync(admin, r => r.FinalizeAsync(new TaxPeriod(2026, TaxPeriodKind.Month, 2)))).State);
    }

    [DatabaseFact]
    public async Task What_the_figures_leave_out_is_named()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.InvoiceOnAsync(admin, contact, InMay(5), 300m, change: d => d with { Lines = [.. d.Lines!.Select(l => l with { TaxCase = TaxCaseKeys.Margin })], EInvoiceFormat = EInvoiceFormat.None });
        await app.InvoiceOnAsync(admin, contact, InMay(6), 400m, change: d => d with { Currency = "USD", EInvoiceFormat = EInvoiceFormat.None });
        var lost = await app.InvoiceOnAsync(admin, contact, InMay(7), 1000m);
        await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<OpenItemService>();
            var item = (await items.ForDocumentAsync(lost.Id))!.Item;
            return await sp.GetRequiredService<PaymentService>().WriteOffAsync(item.Id, new WriteOffInput(null, "Insolvenz", InMay(20)));
        });

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((1100m, 209m), Of(may, "81"));
        Assert.Equal(
            [(TaxNoticeCodes.UsedOff, 1), (TaxNoticeCodes.Currency, 1), (TaxNoticeCodes.WriteOff, 1), (TaxNoticeCodes.OnlyDocuments, 0)],
            may.Notices.Select(n => (n.Code, n.Count)));
        var check = await app.ReturnsAsync(admin, r => r.CheckAsync(May));
        Assert.Equal([(TaxCheckCodes.Complete, 2), (TaxCheckCodes.WriteOff, 1)], check.Points.Where(p => !p.Passed).Select(p => (p.Code, p.Count)));
        Assert.StartsWith(lost.Number!, check.Points.Single(p => p.Code == TaxCheckCodes.WriteOff).Items.Single().Text, StringComparison.Ordinal);
        Assert.DoesNotContain(may.Notices, n => n.Text.StartsWith("tax.", StringComparison.Ordinal) || n.Text.Contains('{', StringComparison.Ordinal));

        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
            Assert.Contains((await app.ReturnAsync(admin, May)).Notices, n => n.Code == TaxNoticeCodes.PaymentsOff));
        await app.WhileOffAsync(company, ModuleIds.Purchasing, async () =>
        {
            Assert.Contains((await app.ReturnAsync(admin, May)).Notices, n => n.Code == TaxNoticeCodes.PurchasingOff);
            Assert.Null((await app.StatementsAsync(admin, s => s.EInvoiceShareAsync(May))).Incoming);
        });
    }

    [DatabaseFact]
    public async Task A_write_off_that_was_taken_back_is_none()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        await app.AsAsync(admin, async sp =>
        {
            var payments = sp.GetRequiredService<PaymentService>();
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice.Id))!.Item;
            var lost = await payments.WriteOffAsync(item.Id, new WriteOffInput(null, "Insolvenz", InMay(10)));
            return await payments.ReverseAsync(lost.Id, new ReverseInput("Doch bezahlt", InMay(12)));
        });

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((1000m, 190m), Of(may, "81"));
        Assert.DoesNotContain(may.Notices, n => n.Code == TaxNoticeCodes.WriteOff);
        Assert.True((await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Passed);
    }

    [DatabaseFact]
    public async Task A_write_off_taken_back_later_is_named_as_that()
    {
        var (_, admin, contact) = await StartAsync();
        var paid = await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        var wrong = await app.InvoiceOnAsync(admin, contact, InMay(5), 500m);
        async Task<PaymentDto> LoseAsync(Guid invoice) => await app.AsAsync(admin, async sp =>
        {
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
            return await sp.GetRequiredService<PaymentService>().WriteOffAsync(item.Id, new WriteOffInput(null, "Insolvenz", InMay(28)));
        });
        async Task<(List<(string, int)> Notices, bool Passed)> SayAsync(TaxPeriod period) => (
            [.. (await app.ReturnAsync(admin, period)).Notices.Where(n => n.Code.StartsWith("write_off", StringComparison.Ordinal)).Select(n => (n.Code, n.Count))],
            (await app.ReturnsAsync(admin, r => r.CheckAsync(period))).Points.Single(p => p.Code == TaxCheckCodes.WriteOff).Passed);

        var lost = await LoseAsync(paid.Id);
        await LoseAsync(wrong.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(lost.Id, new ReverseInput("Doch bezahlt", new DateOnly(2026, 6, 10))));
        var (notices, passed) = await SayAsync(June);
        Assert.Equal([(TaxNoticeCodes.WriteOffTakenBack, 1)], notices);
        Assert.True(passed);
        Assert.Contains((await app.ReturnAsync(admin, June)).Notices, n => n.Text == "1 Ausbuchung wurde zur\u00fcckgenommen: Die Steuer hier \u00e4ndert sich dadurch nicht.");

        // with a cancelled invoice its write-off goes too
        await app.CancelAsync(admin, wrong.Id);
        await PaymentsFactory.DispatchAsync(app);
        (notices, passed) = await SayAsync(June);
        Assert.Equal([(TaxNoticeCodes.WriteOffTakenBack, 2)], notices);
        Assert.True(passed);

        // May still names both: whoever lowered the tax by hand did it there
        (notices, passed) = await SayAsync(May);
        Assert.Equal([(TaxNoticeCodes.WriteOff, 2)], notices);
        Assert.False(passed);

        // written off once more is what May says already; another one of June counts there
        await app.AsAsync(admin, async sp =>
        {
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(paid.Id))!.Item;
            return await sp.GetRequiredService<PaymentService>().WriteOffAsync(item.Id, new WriteOffInput(null, "Doch nicht", new DateOnly(2026, 6, 12)));
        });
        var third = await app.InvoiceOnAsync(admin, contact, InMay(6), 50m);
        await app.AsAsync(admin, async sp =>
        {
            var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(third.Id))!.Item;
            return await sp.GetRequiredService<PaymentService>().WriteOffAsync(item.Id, new WriteOffInput(null, "Kulanz", new DateOnly(2026, 6, 12)));
        });
        (notices, passed) = await SayAsync(June);
        Assert.Equal([(TaxNoticeCodes.WriteOff, 1), (TaxNoticeCodes.WriteOffTakenBack, 1)], notices);
        Assert.False(passed);
    }

    [DatabaseFact]
    public async Task A_kept_return_stays_with_or_without_input_tax_as_it_was()
    {
        await using var own = new TaxFactory();
        var admin = TestActors.Admin(await own.CompanyAsync("Steuer"));
        var company = admin.CompanyId!.Value;
        var contact = await own.CustomerAsync(admin);
        await own.VendorsAsync(admin);
        await own.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 4), 1000m);
        await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-1" }); // 38.00 of input tax
        own.Clock.Advance(TimeSpan.FromDays(16)); // 1 July
        var regular = await own.ReturnsAsync(admin, r => r.FinalizeAsync(June));
        Assert.Equal(152m, regular.Payable);

        // a small business from now on: nothing of June changed, on the page, below a figure, in the check and behind the lock
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        var june = await own.ReturnAsync(admin, June);
        Assert.Null(june.Difference);
        Assert.Equal((152m, regular.Stamp), (june.Payable, june.Stamp));
        Assert.Equal(38m, (await own.ReturnsAsync(admin, r => r.DocumentsAsync(June, "66", current: true))).Documents.Items.Single().Tax);
        Assert.Equal(regular.ReturnId, (await own.ReturnsAsync(admin, r => r.FinalizeAsync(June, new VatFinalizeInput(june.Stamp)))).ReturnId);

        // an invoice from before the change that is in no return yet makes a corrected one, still with the input tax
        await own.MasterAsync(company, m => m with { SmallBusiness = false });
        await own.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 20), 100m, dated: new DateOnly(2026, 7, 1));
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        june = await own.ReturnAsync(admin, June);
        Assert.Equal((19m, 0m), (june.Difference!.OutputTax, june.Difference.InputTax));
        var corrected = await own.ReturnsAsync(admin, r => r.FinalizeAsync(June, new VatFinalizeInput(june.Stamp)));
        Assert.Equal((1, 209m, 38m, 171m), (corrected.Sequence, corrected.OutputTax, corrected.InputTax, corrected.Payable));
        Assert.Null(corrected.Difference);

        // the other way: what a small business kept has no input tax afterwards either
        await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        own.Clock.Advance(TimeSpan.FromDays(31)); // 1 August
        var july = new TaxPeriod(2026, TaxPeriodKind.Month, 7);
        var small = await own.ReturnsAsync(admin, r => r.FinalizeAsync(july));
        Assert.Equal((190m, 0m, 190m), (small.OutputTax, small.InputTax, small.Payable));
        await own.MasterAsync(company, m => m with { SmallBusiness = false });
        var now = await own.ReturnAsync(admin, july);
        Assert.Null(now.Difference);
        Assert.Equal(small.Stamp, now.Stamp);
        Assert.Equal(small.ReturnId, (await own.ReturnsAsync(admin, r => r.FinalizeAsync(july, new VatFinalizeInput(now.Stamp)))).ReturnId);
    }

    [DatabaseFact]
    public async Task A_kept_return_stands_as_it_is_after_a_change_of_the_country()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 10_000m);
        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));

        await app.MasterAsync(company, m => m with { Country = "AT", VatId = null });
        var may = await app.ReturnAsync(admin, May);
        Assert.Null(may.Difference);
        Assert.DoesNotContain(may.Notices, n => n.Code == TaxNoticeCodes.NoForm);
        Assert.Equal((kept.ReturnId, true, 1900m, (10_000m, 1900m)), (may.ReturnId, may.IsOfficial, may.Payable, Of(may, "81")));
        Assert.Contains((await app.ReturnAsync(admin, June)).Notices, n => n.Code == TaxNoticeCodes.NoForm); // a draft has none
    }

    [DatabaseFact]
    public async Task The_check_leaves_a_cancelled_document_without_a_vat_id_alone()
    {
        var (_, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        SupplierPaper Paper(string number) =>
            new() { Number = number, Seller = "Atelier", SellerVat = null, SellerTax = "12", SellerCountry = "FR", Iban = null, Lines = [new("Ware", 2m, 50m, Percent: 0m, Category: "K")], ExemptionReason = "Intra-EU" };
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Contacts.Business.ContactService>().CreateAsync(
            new MatBiz.Contracts.Contacts.ContactInput { Kind = MatBiz.Contracts.Contacts.ContactKind.Company, Name = "Atelier", IsSupplier = true, Street = "Rue 1", PostalCode = "75001", City = "Paris", Country = "FR" }));
        var wrong = await app.ApprovedAsync(admin, Paper("A-1"));
        await app.ApprovedAsync(admin, Paper("A-2"));
        async Task<TaxCheckPointDto> PointAsync() => (await app.ReturnsAsync(admin, r => r.CheckAsync(June))).Points.Single(p => p.Code == TaxCheckCodes.VatIds);
        Assert.Equal((2, "2 Belege ohne g\u00fcltige USt-IdNr.: Berichtige die Belege."), ((await PointAsync()).Count, (await PointAsync()).Title));

        await app.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().CancelAsync(wrong.Id, "Falsch"));
        Assert.Equal((1, "1 Beleg ohne g\u00fcltige USt-IdNr.: Berichtige den Beleg."), ((await PointAsync()).Count, (await PointAsync()).Title));
    }

    [DatabaseFact]
    public async Task A_gap_is_read_with_the_pattern_of_the_range()
    {
        var (_, admin, contact) = await StartAsync();
        Task RangeAsync(NumberRangeInput input) => app.AsAsync(admin, async sp =>
        {
            var ranges = sp.GetRequiredService<NumberRangeService>();
            var range = (await ranges.ListAsync()).Single(r => r.Key == InvoicingDocuments.Invoice);
            return await ranges.SaveAsync(range.Key, input, range.Revision);
        });
        async Task<TaxCheckPointDto> PointAsync() => (await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Points.Single(p => p.Code == TaxCheckCodes.Numbers);

        // a counter per month right behind the month (only the pattern tells them apart), with another number of invoices in each and none in March
        await RangeAsync(new NumberRangeInput("RE-{YYYY}{MM}{NNN}"));
        foreach (var (month, count) in new[] { (1, 3), (2, 1), (4, 2), (5, 2) })
        {
            for (var i = 1; i <= count; i++)
            {
                await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, month, i), 10m);
            }
        }

        Assert.True((await PointAsync()).Passed);

        // one that is really missing, in the month itself
        await app.InvoiceOnAsync(admin, contact, InMay(20), 10m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Data.KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE kernel."Document" SET "Number" = 'RE-202605005', "NumberCounter" = 5 WHERE "Number" = 'RE-202605003' AND "CompanyId" = {admin.CompanyId}"""));
        var point = await PointAsync();
        Assert.Equal((1, "RE-202605003 \u2013 RE-202605004"), (point.Count, point.Items.Single().Text));
    }

    [DatabaseFact]
    public async Task The_number_of_queries_does_not_grow_with_the_documents()
    {
        var (_, admin, contact) = await StartAsync();
        async Task FillAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var invoice = await app.InvoiceOnAsync(admin, contact, InMay(28), 100m + i, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
                await app.PayAsync(admin, invoice.Id, invoice.Totals.CashDiscount!.Payable, invoice.Totals.Payable - invoice.Totals.CashDiscount.Payable, new DateOnly(2026, 6, 2));
            }
        }

        async Task<int[]> CountsAsync()
        {
            var counts = new List<int>();
            foreach (var period in new[] { May, June })
            {
                app.Queries.Take();
                await app.ReturnAsync(admin, period);
                counts.Add(app.Queries.Take());
                await app.ReturnsAsync(admin, r => r.DocumentsAsync(period, "81"));
                counts.Add(app.Queries.Take());
                await app.ReturnsAsync(admin, r => r.CheckAsync(period));
                counts.Add(app.Queries.Take());
            }

            return [.. counts];
        }

        await FillAsync(2);
        await CountsAsync(); // whatever is read once and remembered
        var few = await CountsAsync();
        await FillAsync(18);
        var many = await CountsAsync();
        Assert.Equal(few, many);
        Assert.Equal(20, (await app.ReturnAsync(admin, May)).Documents);
    }

    [DatabaseFact]
    public async Task The_turnover_agrees_with_the_reports()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        await app.InvoiceOnAsync(admin, contact, InMay(5), 50m, rate: "reduced");
        await app.InvoiceOnAsync(admin, contact, InMay(6), 70m, change: Case(TaxCaseKeys.ReverseCharge));
        await PaymentsFactory.DispatchAsync(app);
        Assert.Equal((1120m, (decimal?)1120m), (Turnover(await app.ReturnAsync(admin, May)), await RevenueAsync(InMay(1), InMay(31))));

        // delivered in May, written in June: the return says May, the reports say June. A credit note counts on its own day in both; over both months they agree
        await app.InvoiceOnAsync(admin, contact, InMay(30), 5m, dated: new DateOnly(2026, 6, 2));
        var part = await app.InvoiceOnAsync(admin, contact, InMay(7), 200m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, part.Id), 0.5m));
        await PaymentsFactory.DispatchAsync(app);
        var (may, june) = (Turnover(await app.ReturnAsync(admin, May)), Turnover(await app.ReturnAsync(admin, June)));
        Assert.Equal((1325m, -100m), (may, june));
        Assert.Equal((1320m, -95m), (await RevenueAsync(InMay(1), InMay(31)), await RevenueAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))));
        Assert.Equal(may + june, await RevenueAsync(InMay(1), new DateOnly(2026, 6, 30)));

        static decimal Turnover(VatReturnDto dto) => dto.Fields.Where(f => dto.Groups.Single(g => g.Key == f.Group).Side == VatFieldSide.Output).Sum(f => f.Base);

        async Task<decimal?> RevenueAsync(DateOnly from, DateOnly to) => (await app.AsAsync(admin, sp =>
            sp.GetRequiredService<ReportService>().SummaryAsync(new PeriodInput { Kind = PeriodKind.Custom, From = from, To = to }))).Figures.Single(f => f.Measure == "revenue").Value;
    }

    [DatabaseFact]
    public async Task Csv_and_sheet_say_what_the_page_says()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 38463m);
        var (name, csv) = await app.ReturnsAsync(admin, r => r.CsvAsync(May));
        var text = Encoding.UTF8.GetString(csv);
        Assert.Equal("Voranmeldung-2026-05.csv", name);
        Assert.Contains("81;Ums\u00e4tze zu 19 %;1;38463.00;7307.97", text, StringComparison.Ordinal);
        Assert.Contains("83;Zahllast;;;7307.97", text, StringComparison.Ordinal);

        var (sheet, pdf) = await app.ReturnsAsync(admin, r => r.PdfAsync(May));
        Assert.Equal("Voranmeldung-2026-05.pdf", sheet);
        using var document = PdfDocument.Open(pdf);
        var paper = string.Join('\n', document.GetPages().Select(p => p.Text));
        Assert.Contains("Umsatzsteuer-VoranmeldungMai2026", paper.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal); // a line may end before the year
        Assert.Contains("7.307,97", paper, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Another_country_sees_no_german_form()
    {
        await NoFormAsync("AT", "EUR", 200m);
        await NoFormAsync("CH", "CHF", 81m);
    }

    private async Task NoFormAsync(string country, string currency, decimal tax)
    {
        var company = await app.CompanyAsync("Ausland", country);
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Country = country, PostalCode = country == "CH" ? "8001" : "1010", City = country == "CH" ? "Zuerich" : "Wien" });
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);

        var may = await app.ReturnAsync(admin, May);
        Assert.False(may.IsOfficial);
        Assert.Equal((currency, (string?)null, (int?)null), (may.Currency, may.PayableNumber, may.FormYear));
        Assert.All(may.Fields, f => Assert.Null(f.Number));
        Assert.Equal(TaxNoticeCodes.NoForm, may.Notices[0].Code);
        Assert.Equal((1000m, tax), (may.Fields.Single().Base, may.OutputTax));
        await AddsUpAsync(admin, May, may);
        Assert.Equal("no_form", await CodeAsync(() => app.ReturnsAsync(admin, r => r.FinalizeAsync(May))));
    }

    [DatabaseFact]
    public async Task Companies_do_not_see_each_other_and_rights_hold()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));

        var (_, other, _) = await StartAsync();
        var theirs = await app.ReturnAsync(other, May);
        Assert.Equal((VatReturnState.Draft, 0m, 0), (theirs.State, theirs.Payable, theirs.Documents));
        Assert.Empty(await app.ReturnsAsync(other, r => r.ListAsync(2026)));
        Assert.Equal("not_found", await CodeAsync(() => app.ReturnsAsync(other, r => r.MarkSubmittedAsync(kept.ReturnId!.Value, new VatSubmittedInput(Today)))));

        // the figures need tax.read, a document its own right
        var reader = TestActors.Person(company, TaxModule.Read);
        Assert.Equal(190m, (await app.ReturnAsync(reader, May)).Payable);
        async Task<(bool Href, bool Number, bool Partner)> TellsAsync(BizActor actor, bool current)
        {
            var one = Assert.Single((await app.ReturnsAsync(actor, r => r.DocumentsAsync(May, "81", current: current))).Documents.Items);
            Assert.Equal((1000m, 190m, InMay(4)), (one.Base, one.Tax, one.Date));
            return (one.Href is not null, one.DocumentNumber is not null, one.Partner is not null);
        }

        foreach (var current in new[] { false, true })
        {
            Assert.Equal((false, false, false), await TellsAsync(reader, current)); // the figure, not whose invoice it is
            Assert.Equal((true, true, true), await TellsAsync(TestActors.Person(company, TaxModule.Read, "invoicing.read"), current));
            Assert.Equal((false, true, true), await TellsAsync(TestActors.Person(company, TaxModule.Read, TaxModule.Returns), current)); // the check names them as well
        }
        foreach (var actor in new[] { TestActors.Person(company), TestActors.Person(company, "invoicing.read", TaxModule.Export, TaxModule.Returns) })
        {
            Assert.Equal("forbidden", await CodeAsync(() => app.ReturnAsync(actor, May)));
            Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(actor, r => r.CsvAsync(May))));
            Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(actor, r => r.FinalizeAsync(May))));
            Assert.Equal("forbidden", await CodeAsync(() => app.StatementsAsync(actor, s => s.OssAsync(2026, 2))));
        }

        Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(reader, r => r.CsvAsync(May))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(reader, r => r.PdfAsync(May))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReturnsAsync(reader, r => r.CheckAsync(May))));
    }

    /// <summary>Every figure is the sum of the documents below it, and the sums are those of the fields.</summary>
    private async Task AddsUpAsync(BizActor actor, TaxPeriod period, VatReturnDto dto)
    {
        foreach (var field in dto.Fields)
        {
            var below = (await app.ReturnsAsync(actor, r => r.DocumentsAsync(period, field.Key, new PageQuery(1, PageQuery.MaxPageSize)))).Documents;
            Assert.Equal((field.Base, field.Tax), (below.Items.Sum(d => d.Base), below.Items.Sum(d => d.Tax)));
            Assert.Equal(field.Documents, below.Items.Select(d => d.DocumentId).Distinct().Count());
        }

        decimal Side(VatFieldSide side) => dto.Fields.Where(f => dto.Groups.Single(g => g.Key == f.Group).Side == side).Sum(f => f.Tax);
        Assert.Equal((Side(VatFieldSide.Output), Side(VatFieldSide.Input), dto.OutputTax - dto.InputTax), (dto.OutputTax, dto.InputTax, dto.Payable));
    }

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }
}
