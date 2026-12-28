using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Tax;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Site;
using MatBiz.Tax.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>What the review of E-07 found at the invoices of a site: discount, e-invoice, basis, prices of extra work, small business, a month that is closed.</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteReviewBillingTests(SiteFactory app)
{
    private static readonly SiteBillingInput Final = new() { Kind = SiteInvoiceKind.Final };

    [DatabaseFact]
    public async Task A_fixed_discount_is_granted_once_and_one_in_percent_goes_on()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var fix = await SettledAsync(i => i with { DiscountAmount = 100m, DiscountLabel = "Treuerabatt" });
        Assert.Equal((900m, 500m, null, null), (fix.First.Totals.Net, fix.Last.Totals.Net, fix.Last.DiscountAmount, fix.Last.DiscountLabel));
        Assert.Contains("1.666,00", fix.Last.ClosingText, StringComparison.Ordinal);

        var percent = await SettledAsync(i => i with { DiscountPercent = 10m, DiscountLabel = "Treuerabatt" });
        Assert.Equal((900m, 450m, 10m, "Treuerabatt"), (percent.First.Totals.Net, percent.Last.Totals.Net, percent.Last.DiscountPercent, percent.Last.DiscountLabel));

        // everything of the order is billed, only extra work is left for the final invoice
        async Task<(DocumentDto First, DocumentDto Last)> SettledAsync(Func<DocumentInput, DocumentInput> discount)
        {
            var order = await app.OrderAsync(admin, discount, Line("Innenputz", 100m, 10m));
            var site = await app.SiteOfAsync(admin, order);
            await app.MeasureAsync(admin, site, order, Today, "100");
            var first = await app.IssueProgressAsync(admin, site);
            await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "10", 50m);
            await app.AcceptAsync(admin, site, Today);
            return (first, await app.IssueFinalAsync(admin, site));
        }
    }

    [DatabaseFact]
    public async Task A_final_invoice_with_only_extra_work_has_the_e_invoice_of_its_buyer()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Stadt Hamburg", BuyerReference = "04011000-12345-03", Email = "rechnung@hamburg.example" });
        var draft = await app.DocsAsync(admin, async d => await d.CreateAsync(SalesDocuments.Order, await app.InputAsync(admin, SalesDocuments.Order, contact, Line("Innenputz", 100m, 10m))));
        var order = await app.ActAsync(admin, draft, OrderActions.Confirm);
        var site = await app.SiteOfAsync(admin, order);
        await app.MeasureAsync(admin, site, order, Today, "100");
        var first = await app.IssueProgressAsync(admin, site);
        await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "10", 50m);
        await app.AcceptAsync(admin, site, Today);
        var last = await app.IssueFinalAsync(admin, site);
        Assert.Equal((EInvoiceFormat.XRechnung, EInvoiceFormat.XRechnung), (first.EInvoiceFormat, last.EInvoiceFormat));
    }

    [DatabaseFact]
    public async Task By_percent_the_final_invoice_bills_what_was_measured_and_names_what_nobody_said()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        await app.ConfigureAsync(company, (SiteModule.BasisKey, nameof(BillingBasis.Percent)));
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m), Line("Fliesen", 10m, 10m));
        await app.MeasureAsync(admin, site, order, Today, "80");
        await StateAsync(admin, site, order.Lines[1].Id, 50m);
        await app.AcceptAsync(admin, site, Today);

        // 80 of 100 as measured, half of the doors as somebody said, the tiles whole because nobody said anything
        var preview = await app.PreviewAsync(admin, site, SiteInvoiceKind.Final);
        Assert.Equal((BillingBasis.Percent, 2000m), (preview.Basis, preview.Net));
        Assert.Equal([80m, 2m, 10m], preview.Lines.Select(l => l.Quantity));
        Assert.Equal(["Fliesen"], preview.Assumed);
        var draft = await app.FinalAsync(admin, site);
        Assert.DoesNotContain((await app.GetAsync(admin, draft.Invoice.DocumentId)).Problems, p => p.Code == "site_lines_missing");
        await app.IssueAsync(admin, draft.Invoice);
    }

    [DatabaseFact]
    public async Task The_final_invoice_goes_by_what_the_invoice_before_went_by()
    {
        var (company, admin) = await app.SiteCompanyAsync();

        // the setting says measured, this site was billed at 50 %
        var (percent, _) = await app.SiteAsync(admin, null);
        var half = await app.BillingAsync(admin, b => b.DraftAsync(percent.Id, new SiteBillingInput { Basis = BillingBasis.Percent, Percent = 50m, Day = new DateOnly(2026, 6, 10) }));

        // the document alone says that it is issued: the news of it has not reached the site yet
        await app.IssueAsync(admin, await app.GetAsync(admin, half.Invoice.DocumentId));
        Assert.Equal((BillingBasis.Percent, SiteStep.BillProgress), (await app.BillingAsync(admin, b => b.BasisAsync(percent.Id)), (await app.NowAsync(admin, percent)).NextStep));
        await app.DispatchAsync();
        await app.AcceptAsync(admin, percent, Today);
        Assert.Equal(BillingBasis.Percent, await app.BillingAsync(admin, b => b.BasisAsync(percent.Id)));
        var rest = await app.PreviewAsync(admin, percent, SiteInvoiceKind.Final);
        Assert.Equal((1000m, "Innenputz"), (rest.Net, Assert.Single(rest.Assumed)));

        // the page has the choice, says what it goes by, and names what it takes for done
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync($"/site/Invoice?id={percent.Id}&kind=Final");
        Assert.Contains("name=\"basis\"", page, StringComparison.Ordinal);
        Assert.Contains("data-assumed", page, StringComparison.Ordinal);
        Assert.Contains("1.000,00", page, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"percent\"", page, StringComparison.Ordinal);

        // the other way round: measured and billed so, the setting changed since; 20 m2 nobody did are not billed
        var (measured, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, measured, order, Today, "80");
        await app.IssueProgressAsync(admin, measured);
        await app.ConfigureAsync(company, (SiteModule.BasisKey, nameof(BillingBasis.Percent)));
        await app.AcceptAsync(admin, measured, Today);
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.FinalAsync(admin, measured)));
        Assert.Contains("nothing_to_bill", await client.TextAsync($"/site/Invoice?id={measured.Id}&kind=Final"), StringComparison.Ordinal);

        // a site without an invoice goes by the setting
        var (fresh, _) = await app.SiteAsync(admin, null);
        Assert.Equal(BillingBasis.Percent, await app.BillingAsync(admin, b => b.BasisAsync(fresh.Id)));
    }

    [DatabaseFact]
    public async Task The_price_of_extra_work_stays_net_when_another_order_takes_the_place_of_a_cancelled_one()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var extra = await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "10", 50m);
        await app.ActAsync(admin, await app.GetAsync(admin, order.Id), OrderActions.Cancel, "Neu verhandelt");
        var gross = await OtherAsync(PriceMode.Gross);
        var ex = await Assert.ThrowsAsync<BizException>(() => app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, gross.Id)));
        Assert.Equal(("order_differs", "site.Error.OrderDiffers.Extras"), (ex.Code, ex.TextKey));

        // without the price nothing can turn from net to gross
        await app.SheetsAsync(admin, s => s.SetPriceAsync(extra.Id, extra.Lines[0].Id, null));
        Assert.Equal(2, (await app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, gross.Id))).OrderCount);

        async Task<DocumentDto> OtherAsync(PriceMode mode)
        {
            var input = await app.InputAsync(admin, SalesDocuments.Order, order.ContactId!.Value, Line("Innenputz", 100m, 23.80m));
            return await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input with { PriceMode = mode })), OrderActions.Confirm);
        }
    }

    [DatabaseFact]
    public async Task A_small_business_leaves_no_tax_to_a_builder()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        await app.AsAsync(admin, async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { SmallBusiness = true }, current.Revision);
        });
        var (site, order) = await app.SiteAsync(admin, i => i with { ReverseCharge = true });
        Assert.Equal(TaxCaseKeys.SmallBusiness, order.TaxCase);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var invoice = await app.IssueProgressAsync(admin, site);
        Assert.Equal((TaxCaseKeys.SmallBusiness, 800m, 0m), (invoice.TaxCase, invoice.Totals.Gross, invoice.Totals.Tax));
    }

    [DatabaseFact]
    public async Task What_goes_beyond_the_order_is_no_step_and_says_where_it_goes()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 2), "100");
        Assert.Equal(SiteStep.BillProgress, (await app.NowAsync(admin, site)).NextStep);
        await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 3), "5");
        Assert.Equal(SiteStep.Measure, (await app.NowAsync(admin, site)).NextStep);
        var ex = await Assert.ThrowsAsync<BizException>(() => app.ProgressAsync(admin, site));
        Assert.Equal(("nothing_to_bill", "site.Preview.Waits"), (ex.Code, ex.TextKey));

        // an invoice made beside the site has what was measured already
        var (other, beside) = await app.SiteAsync(admin, null);
        await app.IssueAsync(admin, await app.PartAsync(admin, beside, 40m));
        await app.MeasureAsync(admin, other, beside, Today, "40");
        Assert.Equal(SiteStep.Measure, (await app.NowAsync(admin, other)).NextStep);

        // less measured than billed is something to look at
        await app.MeasureAsync(admin, other, beside, Today, "-10");
        Assert.Equal(SiteStep.BillProgress, (await app.NowAsync(admin, other)).NextStep);
    }

    [DatabaseFact]
    public async Task A_draft_is_brought_up_to_date_without_asking_for_a_percent_and_none_is_made()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, Today, "40", "2");
        var draft = await app.ProgressAsync(admin, site);
        await app.ConfigureAsync(company, (SiteModule.BasisKey, nameof(BillingBasis.Percent)));
        await app.EditAsync(admin, draft.Invoice.DocumentId, i => i with { ClosingText = "Vielen Dank.\n\n" + i.ClosingText, Lines = [i.Lines[0] with { Quantity = 30m }] });
        Assert.Equal((draft.Invoice.DocumentId, 600m), await RefreshAsync());
        var document = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.StartsWith("Vielen Dank.\n\nAufstellung", document.ClosingText, StringComparison.Ordinal);
        Assert.Equal([30m], document.Lines.Select(l => l.Quantity));
        await app.IssueAsync(admin, draft.Invoice);

        // issued meanwhile: the button makes no second invoice, although the doors are open
        Assert.Equal("draft_gone", await CodeAsync(RefreshAsync));
        Assert.Equal(1, await app.InvoiceCountAsync(admin));

        async Task<(Guid, decimal)> RefreshAsync() => await app.BillingAsync(admin, b => b.RefreshAsync(site.Id)) is var i ? (i.DocumentId, i.Net) : default;
    }

    [DatabaseFact]
    public async Task A_draft_of_a_closed_month_says_so_and_leaves_nothing_behind()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        app.GoTo(new DateOnly(2026, 5, 20));
        var order = await app.OrderAsync(admin, null, Line("Innenputz", 100m, 20m));
        var site = await app.SiteOfAsync(admin, order, i => i with { StartDate = new DateOnly(2026, 5, 4) });
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 5, 12), "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 5, 19), "10");
        var draft = await app.ProgressAsync(admin, site);
        app.GoTo(Today);
        await app.AsAsync(admin, sp => sp.GetRequiredService<PeriodLockService>().LockAsync(new PeriodLockInput(2026, 5)));

        var seen = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.Contains(seen.Problems, p => p.Code == PeriodGuard.Locked && p.Blocking);
        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(admin, draft.Invoice));
        Assert.Contains(refused.Problems, p => p.Code == PeriodGuard.Locked);
        await app.DispatchAsync();

        // it is the draft it was: no number, the site waits for it, the quantities stand on it
        var after = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.Equal((null, DocumentPhase.Draft, seen.Revision), (after.Number, after.Phase, after.Revision));
        Assert.Equal([SiteInvoiceStatus.Issued, SiteInvoiceStatus.Draft], await app.DbAsync(admin, db => Task.FromResult(db.SiteInvoice.OrderBy(i => i.Id).Select(i => i.Status).ToList())));
        Assert.Equal((40m, 10m), (await app.OpenAsync(admin, order))[0] is var open ? (open.Taken, open.Drafted) : default);
        Assert.Equal(SiteStep.IssueInvoice, (await app.NowAsync(admin, site)).NextStep);

        // with a date of today it goes out; the work stays that of May
        await app.EditAsync(admin, after.Id, i => i with { DocumentDate = Today });
        var issued = await app.IssueAsync(admin, (await app.BillingAsync(admin, b => b.RefreshAsync(site.Id))));
        Assert.Equal((Today, new DateOnly(2026, 5, 19), 200m), (issued.DocumentDate, issued.SupplyDateTo ?? issued.SupplyDate, issued.Totals.Net));
        Assert.Equal(new DateOnly(2026, 5, 20), first.DocumentDate);
    }

    [DatabaseFact]
    public async Task The_role_for_an_auditor_reads_no_sites()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var role = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditExportService>().MakeRoleAsync());
        Assert.Contains(SiteModule.ReadInvoices, role.Rights);
        Assert.DoesNotContain(role.Rights, r => r.StartsWith(ModuleIds.Site + ".", StringComparison.Ordinal));
    }

    private Task<int> StateAsync(BizActor actor, SiteDto site, Guid line, decimal percent) => app.SheetsAsync(actor, async s =>
    {
        await s.SetLineProgressAsync(site.Id, line, percent);
        return 0;
    });
}
