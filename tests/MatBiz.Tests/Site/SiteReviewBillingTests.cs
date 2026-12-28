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
using MatBiz.Kernel.Texts;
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
    public async Task An_order_whose_price_mode_the_extra_work_goes_by_is_not_taken_off_while_only_a_cancelled_one_is_left()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, net) = await app.SiteAsync(admin, null);
        await app.ActAsync(admin, await app.GetAsync(admin, net.Id), OrderActions.Cancel, "Neu verhandelt");
        var input = await app.InputAsync(admin, SalesDocuments.Order, net.ContactId!.Value, Line("Innenputz", 100m, 23.80m));
        var gross = await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input with { PriceMode = PriceMode.Gross })), OrderActions.Confirm);
        await AddAsync(gross);
        var extra = await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "10", 119m);
        Assert.Equal(("order_in_use", "site.Error.OrderInUse.Extras"), await RefusedAsync(gross));

        // the cancelled one can go while the other one counts, and this one when another one that counts is there
        Assert.Equal(1, (await RemoveAsync(net)).OrderCount);
        var other = await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input with { PriceMode = PriceMode.Gross })), OrderActions.Confirm);
        await AddAsync(other);
        await RemoveAsync(gross);

        // cancelled first and then taken off is the same way
        await app.ActAsync(admin, await app.GetAsync(admin, other.Id), OrderActions.Cancel, "Neu verhandelt");
        await AddAsync(gross);
        await app.ActAsync(admin, await app.GetAsync(admin, gross.Id), OrderActions.Cancel, "Neu verhandelt");
        Assert.Equal("order_in_use", (await RefusedAsync(gross)).Item1);

        // without the price nothing holds it
        await app.SheetsAsync(admin, s => s.SetPriceAsync(extra.Id, extra.Lines[0].Id, null));
        Assert.Equal(1, (await RemoveAsync(gross)).OrderCount);

        Task<SiteDto> AddAsync(DocumentDto order) => app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, order.Id));
        Task<SiteDto> RemoveAsync(DocumentDto order) => app.SitesAsync(admin, s => s.RemoveOrderAsync(site.Id, order.Id));
        async Task<(string, string)> RefusedAsync(DocumentDto order) => await Assert.ThrowsAsync<BizException>(() => RemoveAsync(order)) is var ex ? (ex.Code, ex.TextKey) : default;
    }

    [DatabaseFact]
    public async Task The_statement_is_found_by_its_lines_and_text_right_beside_it_stays()
    {
        var (_, admin) = await app.SiteCompanyAsync();

        // every line it can have: an invoice before, what is kept back with its day and in total, labour
        var (site, order) = await app.SiteAsync(admin, i => i with { PrivateCustomer = true, RetentionPercent = 5m, RetentionDueDate = new DateOnly(2031, 6, 15) });
        await app.MeasureAsync(admin, site, order, Today, "10");
        await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, Today, "80");
        var draft = (await app.ProgressAsync(admin, site)).Invoice;
        var labour = new Dictionary<string, System.Text.Json.JsonElement> { [SiteNames.LabourExtension] = System.Text.Json.JsonSerializer.SerializeToElement(new { percent = "60" }) };
        var statement = (await app.GetAsync(admin, draft.DocumentId)).ClosingText!;
        var quantity = 80m;
        foreach (var language in BizLanguages.Codes)
        {
            var title = Text.In(language, "site.Statement.Title", site.Number);
            await CheckAsync(language, s => "Vielen Dank.\n" + s, "Vielen Dank.", null);
            await CheckAsync(language, s => s + "\nZahlbar bis 15.01. Vielen Dank!", null, "Zahlbar bis 15.01. Vielen Dank!");
            await CheckAsync(language, s => "Guten Tag,\nvielen Dank.\r\n" + s.ReplaceLineEndings("\r\n") + "\r\nBis bald.\r\n\r\nIhr Team", "Guten Tag,\nvielen Dank.", "Bis bald.\n\nIhr Team");

            // between its lines, torn apart, and a second one from before
            await CheckAsync(language, s => s.Replace(title + "\n", title + "\nBitte beachten!\n\n", StringComparison.Ordinal), null, "Bitte beachten!");
            await CheckAsync(language, s => "Vielen Dank.\n" + s + "\n\n" + s, "Vielen Dank.", null);

            // words that only begin like a line of it are somebody's own
            await CheckAsync(language, s => s + "\nless 2% discount for early payment\nSicherheitseinbehalt nach Vertrag", null, "less 2% discount for early payment\nSicherheitseinbehalt nach Vertrag");
        }

        // two of them are one too many, also when both are right
        await app.EditAsync(admin, draft.DocumentId, i => i with { ClosingText = statement + "\n\n" + statement });
        Assert.True(await StaleAsync());
        await RefreshAsync();
        Assert.Equal(statement, (await app.GetAsync(admin, draft.DocumentId)).ClosingText);
        await app.IssueAsync(admin, draft);

        async Task CheckAsync(string language, Func<string, string> write, string? above, string? below)
        {
            quantity--;
            await app.EditAsync(admin, draft.DocumentId, i => i with { Language = language, ClosingText = write(statement), Lines = [i.Lines[0] with { Quantity = quantity, Extensions = labour }] });
            Assert.True(await StaleAsync());
            await RefreshAsync();
            var closing = (await app.GetAsync(admin, draft.DocumentId)).ClosingText!;
            Assert.False(await StaleAsync());
            var from = above is null ? 0 : above.Length + 2;
            var to = closing.Length - (below is null ? 0 : below.Length + 2);
            Assert.Equal((above is null ? string.Empty : above + "\n\n", below is null ? string.Empty : "\n\n" + below), (closing[..from], closing[to..]));
            statement = closing[from..to];
            Assert.Equal((8, 1), (statement.Split('\n').Length, statement.Split(Text.In(language, "site.Statement.Payable", string.Empty)).Length - 1));
            Assert.StartsWith(Text.In(language, "site.Statement.Title", site.Number) + "\n", statement, StringComparison.Ordinal);

            // once more changes nothing
            await RefreshAsync();
            Assert.Equal(closing, (await app.GetAsync(admin, draft.DocumentId)).ClosingText);
        }

        Task<SiteInvoiceDto> RefreshAsync() => app.BillingAsync(admin, b => b.RefreshAsync(site.Id));
        async Task<bool> StaleAsync() => (await app.GetAsync(admin, draft.DocumentId)).Problems.Any(p => p is { Code: "site_statement_stale", Blocking: true });
    }

    [DatabaseFact]
    public async Task What_is_kept_back_follows_the_site_while_a_draft_waits()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var draft = (await app.ProgressAsync(admin, site)).Invoice;

        // a day without a retention is nothing the invoice says
        await KeepAsync(0m, new DateOnly(2031, 6, 15));
        Assert.DoesNotContain((await app.GetAsync(admin, draft.DocumentId)).Problems, p => p.Code == "site_statement_stale");
        await KeepAsync(5m, null);
        Assert.Equal("document_problems", await CodeAsync(() => app.IssueAsync(admin, draft)));
        await app.BillingAsync(admin, b => b.RefreshAsync(site.Id));
        var issued = await app.IssueAsync(admin, draft);
        Assert.Contains("904,40", issued.ClosingText, StringComparison.Ordinal);
        Assert.Equal(47.60m, (await app.InvoicesAsync(admin, site))[0].Retention);

        // the final one needs the day, also when it is a draft already
        await KeepAsync(0m, null);
        await app.MeasureAsync(admin, site, order, Today, "60");
        await app.AcceptAsync(admin, site, Today);
        var last = (await app.FinalAsync(admin, site)).Invoice;
        var before = await app.GetAsync(admin, last.DocumentId);
        await KeepAsync(5m, null);
        Assert.Equal("retention_due", await CodeAsync(() => app.BillingAsync(admin, b => b.RefreshAsync(site.Id))));
        Assert.Equal("document_problems", await CodeAsync(() => app.IssueAsync(admin, last)));
        var after = await app.GetAsync(admin, last.DocumentId);
        Assert.Equal((before.Revision, before.ClosingText), (after.Revision, after.ClosingText));
        await KeepAsync(5m, new DateOnly(2031, 6, 15));
        await app.BillingAsync(admin, b => b.RefreshAsync(site.Id));
        await app.IssueAsync(admin, last);
        var kept = (await app.InvoicesAsync(admin, site))[1];
        Assert.Equal((71.40m, new DateOnly(2031, 6, 15)), (kept.Retention, kept.RetentionDueDate));

        async Task KeepAsync(decimal percent, DateOnly? day)
        {
            var now = await app.NowAsync(admin, site);
            await app.SitesAsync(admin, s => s.SaveAsync(SiteFactory.InputOf(now) with { RetentionPercent = percent, RetentionDueDate = day }, site.Id));
        }
    }

    [DatabaseFact]
    public async Task A_progress_invoice_cancelled_behind_the_final_one_keeps_the_site_from_being_closed()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var fitter = TestActors.Person(company, SiteModule.Read, SiteModule.Measure);
        using var client = app.ClientAs(admin);

        // measured: 40 of 100 are open again
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var first = await app.IssueProgressAsync(admin, site);
        await app.MeasureAsync(admin, site, order, Today, "60");
        await app.AcceptAsync(admin, site, Today);
        var last = await app.IssueFinalAsync(admin, site);
        Assert.Equal((SiteStep.Close, false), await NowAsync(site));
        await app.CancelAsync(admin, first.Id);
        await OutdatedAsync(site);
        Assert.Equal((SiteStep.None, null), await app.NowAsync(fitter, site) is var seen ? (seen.NextStep, seen.IsFinalInvoiceOutdated) : default);
        Assert.Equal("site.Error.Settled", (await Assert.ThrowsAsync<BizException>(() => app.SheetAsync(fitter, site))).TextKey);

        // the way out: the final invoice again, with everything
        await app.CancelAsync(admin, last.Id);
        await app.DispatchAsync();
        Assert.Equal((SiteStep.BillFinal, false), await NowAsync(site));
        Assert.Equal(2000m, (await app.IssueFinalAsync(admin, site)).Totals.Net);
        Assert.Equal((SiteStep.Close, false), await NowAsync(site));
        Assert.DoesNotContain("data-final-outdated", await client.AssertPageAsync($"/site/Details?id={site.Id}"), StringComparison.Ordinal);

        // in percent, without a sheet or a state
        var (percent, _) = await app.SiteAsync(admin, null);
        var half = await app.BillingAsync(admin, b => b.DraftAsync(percent.Id, new SiteBillingInput { Basis = BillingBasis.Percent, Percent = 50m, Day = new DateOnly(2026, 6, 10) }));
        var part = await app.IssueAsync(admin, half.Invoice);
        await app.AcceptAsync(admin, percent, Today);
        await app.IssueFinalAsync(admin, percent);
        await app.CancelAsync(admin, part.Id);
        await OutdatedAsync(percent);

        // what somebody gives back with a credit note is meant so
        var (credited, own) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, credited, own, Today, "40");
        var paid = await app.IssueProgressAsync(admin, credited);
        await app.MeasureAsync(admin, credited, own, Today, "60");
        await app.AcceptAsync(admin, credited, Today);
        await app.IssueFinalAsync(admin, credited);
        await app.IssueAsync(admin, await app.CreditAsync(admin, paid, 10m));
        await app.DispatchAsync();
        Assert.Equal((SiteStep.Close, false), await NowAsync(credited));

        // at once, before the news of it arrives, and after it
        async Task OutdatedAsync(SiteDto one)
        {
            for (var round = 0; round < 2; round++)
            {
                Assert.Equal((SiteStep.None, true), await NowAsync(one));
                Assert.Equal("site.Error.FinalOutdated", (await Assert.ThrowsAsync<BizException>(() => app.SheetAsync(admin, one))).TextKey);
                var page = await client.AssertPageAsync($"/site/Details?id={one.Id}");
                Assert.Contains("data-final-outdated", page, StringComparison.Ordinal);
                Assert.Matches("mat-btn--secondary\" data-site-status=\"Closed\"", page);
                await app.DispatchAsync();
            }
        }

        async Task<(SiteStep, bool?)> NowAsync(SiteDto one) => await app.NowAsync(admin, one) is var now ? (now.NextStep, now.IsFinalInvoiceOutdated) : default;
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
