using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>Progress and final invoices (E-07): every quantity is billed exactly once, whatever happens to the documents in between.</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteBillingTests(SiteFactory app)
{
    private static SiteInput Retained(SiteInput input) => input with { RetentionPercent = 5m, RetentionDueDate = new DateOnly(2031, 6, 15) };

    [DatabaseFact]
    public async Task A_second_progress_invoice_bills_only_what_is_new()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 5), "40");
        var first = await app.IssueProgressAsync(admin, site);
        Assert.Equal(("1. Abschlagsrechnung, " + site.Number + " Haus am Deich", 800m), (first.Subject, first.Totals.Net));

        // the days are those of the work, not the day of the button
        Assert.Equal((new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 5)), (first.SupplyDate!.Value, first.SupplyDateTo!.Value));
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.ProgressAsync(admin, site)));

        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 12), "35", "2");
        var preview = await app.PreviewAsync(admin, site);
        Assert.Equal([("Innenputz", 35m, 700m), ("Tueren", 2m, 300m)], preview.Lines.Select(l => (l.Name, l.Quantity, l.Amount)));
        Assert.Equal((1000m, 190m, 1190m), (preview.Net, preview.Tax, preview.Gross));
        Assert.Equal([first.Number], preview.Earlier.Select(e => e.Number));

        // a look makes nothing
        Assert.Equal(1, await app.InvoiceCountAsync(admin));
        Assert.Equal(0, await app.DbAsync(admin, db => Task.FromResult(db.SiteInvoice.Count(i => i.Status == SiteInvoiceStatus.Draft))));

        var draft = await app.ProgressAsync(admin, site);
        var document = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.Equal((false, 2, 1000m), (draft.Existing, draft.Invoice.Sequence, document.Totals.Net));
        Assert.Equal((new DateOnly(2026, 6, 6), new DateOnly(2026, 6, 12)), (document.SupplyDate!.Value, document.SupplyDateTo!.Value));
        Assert.Equal(preview.Statement, document.ClosingText);
        Assert.Contains("abz\u00fcglich 1. Abschlagsrechnung " + first.Number, document.ClosingText, StringComparison.Ordinal);
        Assert.Equal([(40m, 35m, 25m), (0m, 2m, 2m)], (await app.OpenAsync(admin, order)).Select(q => (q.Taken, q.Drafted, q.Open)));

        await app.IssueAsync(admin, draft.Invoice);
        Assert.Equal([(75m, 0m, 25m), (2m, 0m, 2m)], (await app.OpenAsync(admin, order)).Select(q => (q.Taken, q.Drafted, q.Open)));
        var now = await app.NowAsync(admin, site);
        Assert.Equal((1800m, 2600m, SiteStep.Measure), (now.BilledNet!.Value, now.OrderNet!.Value, now.NextStep));
    }

    [DatabaseFact]
    public async Task The_final_invoice_bills_the_rest_and_lists_every_earlier_invoice_and_the_retention()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, Retained, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 3), "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 5), "20", "2");
        var second = await app.IssueProgressAsync(admin, site);

        // more plaster than was ordered, and work no order has
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 10), "52,5", "2");
        await app.ExtraAsync(admin, site, new DateOnly(2026, 6, 10), "Schutt entsorgt", "3", 50m);
        await app.AcceptAsync(admin, site, new DateOnly(2026, 6, 12));
        var preview = await app.PreviewAsync(admin, site, SiteInvoiceKind.Final);
        Assert.Equal(
            [(SiteBillingSource.Order, 40m), (SiteBillingSource.Order, 2m), (SiteBillingSource.Excess, 12.5m), (SiteBillingSource.Extra, 3m)],
            preview.Lines.Select(l => (l.Source, l.Quantity)));

        var final = await app.IssueFinalAsync(admin, site);

        // 800 + 300 + 250 + 150 = 1500 net; 5 % of 1785.00 is kept back
        Assert.Equal((1500m, 285m, 1785m), (final.Totals.Net, final.Totals.Tax, final.Totals.Gross));
        Assert.Equal(new DateOnly(2026, 6, 12), final.SupplyDateTo);
        var paper = await app.PaperAsync(admin, final.Id);
        foreach (var words in new[]
                 {
                     "Aufstellung " + site.Number, first.Number!, second.Number!, "abz\u00fcglich 1. Abschlagsrechnung", "abz\u00fcglich 2. Abschlagsrechnung", "Sicherheitseinbehalt 5 %", "89,25",
                     "15.06.2031", "Jetzt zu zahlen", "1.695,75", "Mehrmenge laut Aufma\u00df", "Schutt entsorgt",
                 })
        {
            Assert.Contains(words.Replace(" ", string.Empty, StringComparison.Ordinal), paper.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\u00a0", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }

        // everything billed once: 100 x 20 + 4 x 150 + 12.5 x 20 + 3 x 50
        var invoices = await app.InvoicesAsync(admin, site);
        Assert.Equal((3000m, 178.50m), (invoices.Sum(i => i.Net), invoices.Sum(i => i.Retention)));
        Assert.All(await app.OpenAsync(admin, order), q => Assert.Equal(0m, q.Open));
        Assert.Equal(SiteStep.Close, (await app.NowAsync(admin, site)).NextStep);
        Assert.All((await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines, l => Assert.Equal(l.Done, l.Billed));

        // it is the last one, and nothing is measured any more
        Assert.Equal("site_settled", await CodeAsync(() => app.FinalAsync(admin, site)));
        Assert.Equal("site_settled", await CodeAsync(() => app.SheetAsync(admin, site)));
        Assert.Equal("site_settled", await CodeAsync(() => app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Running))));
    }

    [DatabaseFact]
    public async Task A_cash_discount_the_customer_took_leaves_the_earlier_invoice_as_it_was_billed()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 3), "40");
        var first = await app.IssueProgressAsync(admin, site);

        // 952.00 less 2 %: 932.96 came in, 19.04 were settled without money
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(first.Id, new BalanceInput(932.96m, 1, Settled: 19.04m)));
        Assert.Equal(0m, (await app.BalanceAsync(admin, first.Id)).Open);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 10), "60");
        await app.AcceptAsync(admin, site, new DateOnly(2026, 6, 12));
        var preview = await app.PreviewAsync(admin, site, SiteInvoiceKind.Final);
        Assert.Equal((1200m, 1428m), (preview.Net, preview.Gross));
        Assert.Equal((800m, 152m, 952m), (preview.Earlier[0].Net, preview.Earlier[0].Tax, preview.Earlier[0].Gross));
    }

    [DatabaseFact]
    public async Task A_final_invoice_needs_the_acceptance()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { RetentionPercent = 5m });
        await app.MeasureAsync(admin, site, order, Today, "10");
        Assert.Equal("not_accepted", await CodeAsync(() => app.FinalAsync(admin, site)));
        site = await app.AcceptAsync(admin, site, Today);

        // money kept back needs the day it is due
        Assert.Equal("retention_due", await CodeAsync(() => app.FinalAsync(admin, site)));
        await app.SitesAsync(admin, s => s.SaveAsync(Retained(SiteFactory.InputOf(site)), site.Id));

        // extra work without a price is said, never billed for nothing
        var sheet = await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "3", null);
        Assert.Equal("price_missing", await CodeAsync(() => app.FinalAsync(admin, site)));
        await app.SheetsAsync(admin, s => s.SetPriceAsync(sheet.Id, sheet.Lines[0].Id, 50m));
        Assert.Equal(350m, (await app.FinalAsync(admin, site)).Invoice.Net);
    }

    [DatabaseFact]
    public async Task A_cancelled_progress_invoice_counts_no_more()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.CancelAsync(admin, first.Id);

        // before the news arrived the next look sees it already
        var preview = await app.PreviewAsync(admin, site);
        Assert.Equal((40m, 0), (Assert.Single(preview.Lines).Quantity, preview.Earlier.Count));
        await app.DispatchAsync();
        await app.DispatchAsync();
        Assert.Equal([(SiteInvoiceStatus.Cancelled, 0m)], (await app.InvoicesAsync(admin, site)).Select(i => (i.Status, i.Net)));
        Assert.Equal((0m, SiteStep.BillProgress), ((await app.NowAsync(admin, site)).BilledNet!.Value, (await app.NowAsync(admin, site)).NextStep));

        var again = await app.IssueProgressAsync(admin, site);
        Assert.DoesNotContain(first.Number!, again.ClosingText, StringComparison.Ordinal);
        Assert.Equal((800m, 0m), (again.Totals.Net, (await app.OpenAsync(admin, order))[0].Drafted));
    }

    [DatabaseFact]
    public async Task A_credit_note_over_a_part_opens_that_part_and_the_statement_says_the_rest()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.IssueAsync(admin, await app.CreditAsync(admin, first, 10m));
        await app.DispatchAsync();
        Assert.Equal(600m, Assert.Single(await app.InvoicesAsync(admin, site)).Net);
        var next = await app.PreviewAsync(admin, site);
        Assert.Equal((10m, 600m), (Assert.Single(next.Lines).Quantity, Assert.Single(next.Earlier).Net));
        Assert.Contains("714,00", next.Statement, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Less_measured_than_billed_is_an_error_that_names_the_line()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, Today, "-5");
        var ex = await Assert.ThrowsAsync<BizException>(() => app.PreviewAsync(admin, site));
        Assert.Equal(("below_billed", "Innenputz"), (ex.Code, ex.Args[0]));
    }

    [DatabaseFact]
    public async Task Two_people_at_once_make_one_draft()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var made = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.ProgressAsync(admin, site)));
        Assert.Single(made.Select(m => m.Invoice.DocumentId).Distinct());
        Assert.Single(made, m => !m.Existing);
        Assert.Equal((1, 40m), (await app.InvoiceCountAsync(admin), (await app.OpenAsync(admin, order))[0].Drafted));
    }

    [DatabaseFact]
    public async Task Somebody_who_bills_the_order_beside_the_site_at_the_same_time_takes_nothing_twice()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        for (var round = 0; round < 4; round++)
        {
            var (site, order) = await app.SiteAsync(admin, null);
            await app.MeasureAsync(admin, site, order, Today, "40");
            var beside = app.PartAsync(admin, order, 30m);
            var here = CodeAsync(() => app.ProgressAsync(admin, site));
            await beside;
            Assert.Null(await here);

            // 30 beside and 10 here, or 40 here and 30 beside: never more than was ordered, and the site never bills over 40
            var own = (await app.InvoicesAsync(admin, site)).Single(i => i.Kind is not null);
            var quantity = (await app.GetAsync(admin, own.DocumentId)).Lines.Sum(l => l.Quantity);
            Assert.True(quantity is 10m or 40m, $"The site billed {quantity}.");
            Assert.Equal(30m + quantity, (await app.OpenAsync(admin, order))[0].Drafted);
        }
    }

    [DatabaseFact]
    public async Task An_invoice_of_the_order_made_without_the_site_counts_too()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var beside = await app.IssueAsync(admin, await app.PartAsync(admin, order, 25m));
        await app.MeasureAsync(admin, site, order, Today, "40");
        var preview = await app.PreviewAsync(admin, site);
        Assert.Equal(15m, Assert.Single(preview.Lines).Quantity);
        Assert.Equal((beside.Number, null), (Assert.Single(preview.Earlier).Number, preview.Earlier[0].Kind));
    }

    [DatabaseFact]
    public async Task A_deleted_draft_and_a_line_taken_off_a_draft_are_billed_with_the_next_one()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 9), "40", "2");
        var gone = await app.ProgressAsync(admin, site);
        await app.DeleteDraftAsync(admin, gone.Invoice.DocumentId);
        var draft = await app.ProgressAsync(admin, site);
        Assert.Equal((false, 1, 1100m), (draft.Existing, draft.Invoice.Sequence, draft.Invoice.Net));
        await app.DispatchAsync();

        // the doors go off, 10 of the plaster too; the statement has to follow before it is issued
        await app.EditAsync(admin, draft.Invoice.DocumentId, i => i with { Lines = [i.Lines[0] with { Quantity = 30m }] });
        Assert.Equal("document_problems", await CodeAsync(async () => await app.IssueAsync(admin, await app.GetAsync(admin, draft.Invoice.DocumentId))));
        var refreshed = await app.ProgressAsync(admin, site);
        Assert.Equal((true, 600m), (refreshed.Existing, refreshed.Invoice.Net));
        await app.IssueAsync(admin, refreshed.Invoice);
        Assert.Equal(SiteStep.BillProgress, (await app.NowAsync(admin, site)).NextStep);

        var rest = await app.ProgressAsync(admin, site);
        var document = await app.GetAsync(admin, rest.Invoice.DocumentId);
        Assert.Equal([(10m, "Innenputz"), (2m, "Tueren")], document.Lines.Select(l => (l.Quantity, l.Name)));
        Assert.Equal(new DateOnly(2026, 6, 9), document.SupplyDateTo ?? document.SupplyDate);
    }

    [DatabaseFact]
    public async Task What_a_person_wrote_around_the_statement_stays_and_a_statement_somebody_changed_is_not_issued()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var draft = await app.ProgressAsync(admin, site);
        await app.EditAsync(admin, draft.Invoice.DocumentId, i => i with { ClosingText = "Vielen Dank.\n\n" + i.ClosingText!.Replace("952", "1", StringComparison.Ordinal) + "\n\nBis bald." });
        Assert.Equal("document_problems", await CodeAsync(async () => await app.IssueAsync(admin, await app.GetAsync(admin, draft.Invoice.DocumentId))));
        await app.ProgressAsync(admin, site);
        var closing = (await app.GetAsync(admin, draft.Invoice.DocumentId)).ClosingText!;
        Assert.StartsWith("Vielen Dank.\n\nAufstellung", closing, StringComparison.Ordinal);
        Assert.EndsWith("\n\nBis bald.", closing, StringComparison.Ordinal);
        Assert.Contains("952,00", closing, StringComparison.Ordinal);
        await app.IssueAsync(admin, (await app.InvoicesAsync(admin, site))[0]);
    }

    [DatabaseFact]
    public async Task A_copy_of_a_cancelled_invoice_does_not_bill_the_work_a_second_time_unseen()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.CancelAsync(admin, first.Id);
        await app.DispatchAsync();
        var copied = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().CopyAsync(first.Id));
        var copy = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, copied));

        // it names the site, and no order knows of it
        Assert.Equal("invoice_exists", await CodeAsync(() => app.ProgressAsync(admin, site)));
        Assert.Contains(copy.Problems, m => m.Code == "site_untied");
        var issued = await app.IssueAsync(admin, copy);
        var ex = await Assert.ThrowsAsync<BizException>(() => app.ProgressAsync(admin, site));
        Assert.Equal(("invoice_exists", issued.Number), (ex.Code, ex.Args[0]));
        Assert.False((await app.ProgressAsync(admin, site, again: true)).Existing);
    }

    [DatabaseFact]
    public async Task A_rate_that_changed_in_between_leaves_the_earlier_invoice_as_it_was_billed()
    {
        var (_, admin) = await app.SiteCompanyAsync();

        // meals are 19 % until the end of 2025 and 7 % after it
        app.GoTo(new DateOnly(2026, 1, 20));
        var order = await app.OrderAsync(admin, null, Line("Verpflegung", 100m, 20m, rate: TaxRateClasses.RestaurantFood));
        var site = await app.SiteOfAsync(admin, order, i => i with { StartDate = new DateOnly(2025, 12, 1) });
        await app.MeasureAsync(admin, site, order, new DateOnly(2025, 12, 18), "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 1, 15), "60");
        await app.AcceptAsync(admin, site, new DateOnly(2026, 1, 18));
        var final = await app.IssueFinalAsync(admin, site);
        Assert.Equal((152m, 84m), (first.Totals.Tax, final.Totals.Tax));
        Assert.Contains("800,00 \u20ac netto und 152,00 \u20ac Umsatzsteuer 19 %", final.ClosingText!.Replace('\u00a0', ' '), StringComparison.Ordinal);
        Assert.Contains("1.200,00 \u20ac netto und 84,00 \u20ac Umsatzsteuer 7 %", final.ClosingText!.Replace('\u00a0', ' '), StringComparison.Ordinal);
        app.GoTo(Today);
    }

    [DatabaseFact]
    public async Task One_state_in_percent_bills_every_line_and_the_final_invoice_the_rest()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        var half = new SiteBillingInput { Basis = BillingBasis.Percent, Percent = 50m, Day = new DateOnly(2026, 6, 10) };
        Assert.Equal("day", await CodeAsync(() => app.BillingAsync(admin, b => b.DraftAsync(site.Id, half with { Day = null }))));
        Assert.Equal("percent", await CodeAsync(() => app.BillingAsync(admin, b => b.DraftAsync(site.Id, half with { Percent = null }))));
        var first = await app.BillingAsync(admin, b => b.DraftAsync(site.Id, half));
        Assert.Equal(1300m, first.Invoice.Net);
        Assert.Equal(new DateOnly(2026, 6, 10), (await app.IssueAsync(admin, first.Invoice)).SupplyDateTo);
        await app.AcceptAsync(admin, site, Today);
        var final = await app.BillingAsync(admin, b => b.DraftAsync(site.Id, new SiteBillingInput { Kind = SiteInvoiceKind.Final, Basis = BillingBasis.Percent }));
        Assert.Equal(1300m, final.Invoice.Net);
    }

    [DatabaseFact]
    public async Task A_line_nobody_measured_is_named_and_not_billed_and_missing_on_the_final_invoice_is_said()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, Today, "40");
        Assert.Equal(["Tueren"], (await app.PreviewAsync(admin, site)).Unmeasured);
        await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "3", 50m);
        Assert.True((await app.PreviewAsync(admin, site)).WaitsForFinal);
        await app.AcceptAsync(admin, site, Today);
        var final = await app.FinalAsync(admin, site);
        await app.EditAsync(admin, final.Invoice.DocumentId, i => i with { Lines = [i.Lines[0]] });
        await app.FinalAsync(admin, site);
        Assert.Contains((await app.GetAsync(admin, final.Invoice.DocumentId)).Problems, m => m is { Code: "site_lines_missing", Blocking: false });
    }

    [DatabaseFact]
    public async Task When_something_fails_in_the_middle_nothing_is_left()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, Retained);
        await app.MeasureAsync(admin, site, order, Today, "40");

        // the customer was locked meanwhile: neither a draft nor a row nor a mark
        Assert.Equal(ContactRemoval.Locked, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(order.ContactId!.Value)));
        Assert.Equal("contact_locked", await CodeAsync(() => app.ProgressAsync(admin, site)));
        Assert.Equal((0, 0m), (await app.InvoiceCountAsync(admin), (await app.OpenAsync(admin, order))[0].Drafted));
        Assert.Equal((0, 1), await app.DbAsync(admin, db => Task.FromResult((db.SiteInvoice.Count(), db.Measurement.Count(m => m.InvoiceId == null)))));
    }

    [DatabaseFact]
    public async Task What_happened_while_the_module_was_off_is_made_up_for_and_the_data_stay()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var draft = await app.ProgressAsync(admin, site);
        await app.SwitchAsync(company, false);
        var issued = await app.IssueAsync(admin, await app.GetAsync(admin, draft.Invoice.DocumentId));
        await app.DispatchAsync();
        await app.CancelAsync(admin, issued.Id);
        await app.DispatchAsync();
        await app.SwitchAsync(company, true);
        Assert.Equal(1, await app.DbAsync(admin, db => Task.FromResult(db.SiteInvoice.Count(i => i.Status == SiteInvoiceStatus.Cancelled))));
        var now = await app.NowAsync(admin, site);
        Assert.Equal((SiteStep.BillProgress, "Haus am Deich", 1), (now.NextStep, now.Name, now.OrderCount));
    }
}
