using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Site;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>What the review of E-07 found at the pages of sites and at "Zu erledigen".</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteReviewPageTests(SiteFactory app)
{
    [DatabaseFact]
    public async Task The_tab_of_the_invoices_brings_the_statement_of_a_draft_up_to_date()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { PrivateCustomer = true });
        await app.MeasureAsync(admin, site, order, Today, "40");
        var tab = $"/site/Details?id={site.Id}&tab=invoices";
        using var client = app.ClientAs(admin);
        Assert.DoesNotContain("data-statement-refresh", await client.AssertPageAsync(tab), StringComparison.Ordinal);
        var draft = await app.ProgressAsync(admin, site);
        await app.EditAsync(admin, draft.Invoice.DocumentId, i => i with
        {
            ClosingText = i.ClosingText + "\n\nBis bald.",
            Lines = [i.Lines[0] with { Quantity = 30m, Extensions = new Dictionary<string, System.Text.Json.JsonElement> { [SiteNames.LabourExtension] = System.Text.Json.JsonSerializer.SerializeToElement(new { percent = "60" }) } }],
        });
        Assert.Contains((await app.GetAsync(admin, draft.Invoice.DocumentId)).Problems, p => p is { Code: "site_statement_stale", Blocking: true });

        var html = await client.AssertPageAsync(tab);
        Assert.Contains("data-statement-refresh", html, StringComparison.Ordinal);
        Assert.Contains("Aufstellung aktualisieren", html, StringComparison.Ordinal);
        using (var sent = await client.PostFormAsync(tab, new Dictionary<string, string> { ["Id"] = site.Id.ToString() }, $"/site/Details?id={site.Id}&handler=Refresh"))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/Open/invoicing.invoice/" + draft.Invoice.DocumentId), (sent.StatusCode, sent.Headers.Location!.OriginalString));
        }

        var document = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.Contains("Lohnkosten", document.ClosingText, StringComparison.Ordinal);
        Assert.EndsWith("\n\nBis bald.", document.ClosingText, StringComparison.Ordinal);
        Assert.Equal(30m, document.Lines[0].Quantity);
        await app.IssueAsync(admin, draft.Invoice);

        // who may not bill gets neither the button nor the way
        var reader = TestActors.Person(company, SiteModule.Read, SiteModule.ReadInvoices);
        using var other = app.ClientAs(reader);
        await app.MeasureAsync(admin, site, order, Today, "5");
        await app.ProgressAsync(admin, site);
        Assert.DoesNotContain("data-statement-refresh", await other.AssertPageAsync(tab), StringComparison.Ordinal);
        Assert.Equal("forbidden", await CodeAsync(() => app.BillingAsync(reader, b => b.RefreshAsync(site.Id))));
    }

    [DatabaseFact]
    public async Task A_state_in_percent_keeps_its_day_until_it_changes()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        var day = new DateOnly(2026, 6, 10);
        await app.SheetsAsync(admin, async s =>
        {
            await s.SetLineProgressAsync(site.Id, order.Lines[0].Id, 50m, day);
            return 0;
        });
        var page = $"/site/Progress?id={site.Id}&line={order.Lines[0].Id}";
        using var client = app.ClientAs(admin);

        // the stored day is said, and the field is empty: today would move the work, the old day would hide new work
        var html = await client.AssertPageAsync(page);
        Assert.Contains("Stand vom 10.06.2026", html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"2026-06-15\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"2026-06-10\"", html, StringComparison.Ordinal);
        await SendAsync("50");
        Assert.Equal((50m, day), await StateAsync());
        await SendAsync("80");
        Assert.Equal((80m, Today), await StateAsync());

        // a new state is from today unless somebody says another day
        Assert.Contains("value=\"2026-06-15\"", await client.AssertPageAsync($"/site/Progress?id={site.Id}&line={order.Lines[1].Id}"), StringComparison.Ordinal);

        async Task SendAsync(string percent)
        {
            using var sent = await client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = site.Id.ToString(), ["Line"] = order.Lines[0].Id.ToString(), ["Percent"] = percent, ["Day"] = string.Empty, ["next"] = "false" });
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        }

        async Task<(decimal?, DateOnly?)> StateAsync() => (await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines[0] is var l ? (l.Percent, l.Day) : default;
    }

    [DatabaseFact]
    public async Task Work_beyond_the_order_and_a_site_billed_in_percent_leave_nothing_to_do()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (more, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, more, order, new DateOnly(2026, 6, 2), "100");
        await app.IssueProgressAsync(admin, more);
        await app.MeasureAsync(admin, more, order, new DateOnly(2026, 6, 3), "5");
        var (percent, _) = await app.SiteAsync(admin, null);
        await BillAsync(60m, 10);

        // nobody has to measure there, and the next step is the next invoice
        using var client = app.ClientAs(admin);
        Assert.Equal((SiteStep.BillProgress, null), await NextAsync(admin));
        Assert.DoesNotContain("data-site-done", await client.AssertPageAsync($"/site/Details?id={percent.Id}"), StringComparison.Ordinal);
        Assert.Contains("data-site-done", await client.AssertPageAsync($"/site/Details?id={more.Id}"), StringComparison.Ordinal);
        Assert.Equal((SiteStep.Measure, null), await NextAsync(TestActors.Person(company, SiteModule.Read, SiteModule.Measure)));
        app.GoTo(new DateOnly(2026, 7, 20));
        Assert.Empty(await TodosAsync(company, admin));
        await BillAsync(100m, 12);
        Assert.Equal((SiteStep.None, null), await NextAsync(admin));
        app.GoTo(Today);

        async Task BillAsync(decimal state, int day) => await app.IssueAsync(admin, (await app.BillingAsync(admin, b => b.DraftAsync(
            percent.Id, new SiteBillingInput { Basis = BillingBasis.Percent, Percent = state, Day = new DateOnly(2026, 6, day) }))).Invoice);
        async Task<(SiteStep, decimal?)> NextAsync(BizActor actor) => await app.NowAsync(actor, percent) is var s ? (s.NextStep, s.ProgressPercent) : default;
    }

    [DatabaseFact]
    public async Task No_measurement_is_missing_where_the_setting_or_a_first_draft_bills_in_percent()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        app.GoTo(new DateOnly(2026, 6, 16));
        Assert.Equal(["measurement.missing"], await KindsAsync());

        // the setting alone, without an invoice
        await app.ConfigureAsync(company, (SiteModule.BasisKey, nameof(BillingBasis.Percent)));
        Assert.Empty(await KindsAsync());

        // the setting says measured, the first draft goes by percent
        await app.ConfigureAsync(company, (SiteModule.BasisKey, nameof(BillingBasis.Measured)));
        Assert.Equal(["measurement.missing"], await KindsAsync());
        await app.BillingAsync(admin, b => b.DraftAsync(site.Id, new SiteBillingInput { Basis = BillingBasis.Percent, Percent = 50m, Day = new DateOnly(2026, 6, 10) }));
        Assert.Empty(await KindsAsync());
        app.GoTo(Today);

        async Task<List<string?>> KindsAsync() => [.. (await TodosAsync(company, admin)).Select(t => t.Kind)];
    }

    [DatabaseFact]
    public async Task The_page_of_a_sheet_offers_nothing_the_final_invoice_refuses()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        var extra = await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "10", 50m);
        var open = await app.SheetAsync(admin, site);
        await app.SheetsAsync(admin, s => s.AddLineAsync(open.Id, new MeasurementLineInput { OrderLineId = order.Lines[0].Id, Formula = "5" }));
        await app.SheetsAsync(admin, s => s.AddLineAsync(open.Id, new MeasurementLineInput { Description = "Geruest", Formula = "1", Unit = "Std.", UnitPrice = 10m }));
        await app.AcceptAsync(admin, site, Today);
        using var client = app.ClientAs(admin);
        string[] writes = ["data-line-new", "data-extra-new", "data-sheet-finalize", "data-sheet-edit", "data-line-edit"];
        await OffersAsync(true);
        var draft = await app.FinalAsync(admin, site);
        await OffersAsync(false);
        await app.DeleteDraftAsync(admin, draft.Invoice.DocumentId);
        await app.DispatchAsync();
        await OffersAsync(true);
        await app.IssueFinalAsync(admin, site);
        await OffersAsync(false);
        await app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Closed));
        await OffersAsync(false);

        async Task OffersAsync(bool any)
        {
            var (unfinished, finished) = (await client.AssertPageAsync($"/site/Measurements/Details?id={open.Id}"), await client.AssertPageAsync($"/site/Measurements/Details?id={extra.Id}"));
            Assert.All(writes, w => Assert.Equal(any, unfinished.Contains(w, StringComparison.Ordinal)));

            // the price link belongs to finished sheets, and does not come up where the others went
            Assert.DoesNotContain("data-price-edit", unfinished, StringComparison.Ordinal);
            Assert.Equal(any, finished.Contains("data-price-edit", StringComparison.Ordinal));
        }
    }

    [DatabaseFact]
    public async Task Invoices_that_are_due_are_said_only_to_who_may_read_invoices()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        var (running, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, running, order, new DateOnly(2026, 6, 2), "40");
        await app.AcceptAsync(admin, site, Today);
        app.GoTo(new DateOnly(2026, 7, 20));
        Assert.Equal(["invoice.due", "invoice.due"], (await TodosAsync(company, admin)).Select(t => t.Kind));
        Assert.Empty(await TodosAsync(company, TestActors.Person(company, SiteModule.Read, SiteModule.Write, SiteModule.Measure, SiteModule.Bill)));
        app.GoTo(Today);
    }

    [DatabaseFact]
    public async Task A_day_for_the_retention_agreed_later_holds_for_the_invoices_before()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { RetentionPercent = 5m });
        await app.MeasureAsync(admin, site, order, Today, "100");
        var issued = await app.IssueProgressAsync(admin, site);
        Assert.Null((await app.InvoicesAsync(admin, site))[0].RetentionDueDate);
        await DueAsync(new DateOnly(2026, 7, 1));
        Assert.Equal(new DateOnly(2026, 7, 1), Assert.Single(await TodosAsync(company, admin), t => t.Kind == "retention.due").DueDate);
        Assert.Equal(new DateOnly(2026, 7, 1), (await app.InvoicesAsync(admin, site))[0].RetentionDueDate);

        // corrected: one point, on the new day; the paper stays what it was
        await DueAsync(new DateOnly(2026, 7, 5));
        Assert.Equal(new DateOnly(2026, 7, 5), Assert.Single(await TodosAsync(company, admin), t => t.Kind == "retention.due").DueDate);
        Assert.Equal(issued.ClosingText, (await app.GetAsync(admin, issued.Id)).ClosingText);

        async Task DueAsync(DateOnly day)
        {
            var now = await app.NowAsync(admin, site);
            await app.SitesAsync(admin, s => s.SaveAsync(SiteFactory.InputOf(now) with { RetentionDueDate = day }, site.Id));
        }
    }

    [DatabaseFact]
    public async Task Who_finishes_or_deletes_a_sheet_has_seen_its_lines_and_two_fitters_meet_no_conflict()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var seen = await app.SheetAsync(admin, site);

        // side by side, each with lines of its own
        await Task.WhenAll(Enumerable.Range(1, 6).Select(i => AddAsync(i.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var now = (await app.SheetsAsync(admin, s => s.FindAsync(seen.Id)))!;
        Assert.Equal((6, 21m), (now.Lines.Count, now.Lines.Sum(l => l.Quantity)));

        // the old page knows none of them
        Assert.Equal("conflict", await CodeAsync(() => app.SheetsAsync(admin, s => s.FinalizeAsync(seen.Id, seen.Revision))));
        Assert.Equal("conflict", await CodeAsync(() => app.SheetsAsync(admin, async s =>
        {
            await s.DeleteAsync(seen.Id, seen.Revision);
            return 0;
        })));

        // a line that was changed or taken off counts as well, and with what stands there now it works
        var line = now.Lines[0];
        var changed = await app.SheetsAsync(admin, s => s.ChangeLineAsync(seen.Id, line.Id, new MeasurementLineInput { OrderLineId = line.OrderLineId, Formula = "7", Revision = line.Revision }));
        Assert.True(changed.Revision > now.Revision);
        var fewer = await app.SheetsAsync(admin, s => s.RemoveLineAsync(seen.Id, line.Id));
        Assert.True(fewer.Revision > changed.Revision);
        Assert.Equal(MeasurementStatus.Final, (await app.SheetsAsync(admin, s => s.FinalizeAsync(seen.Id, fewer.Revision))).Status);

        Task<MeasurementDto> AddAsync(string formula) => app.SheetsAsync(admin, s => s.AddLineAsync(seen.Id, new MeasurementLineInput { OrderLineId = order.Lines[0].Id, Formula = formula }));
    }

    [DatabaseFact]
    public async Task Nobody_is_no_choice_for_who_measured()
    {
        const string none = "data-value=\"\"";
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        var id = await app.AsAsync(admin, async sp => (await sp.GetRequiredService<ICompanyReader>().CurrentAsync()).Id);
        TestAccount account;
        do
        {
            // the first accounts of a database have the ids of the actors of the tests
            account = await app.CreateAccountAsync(companies: new TestCompany(company, id, string.Empty));
        }
        while (account.PersonId <= TestActors.PersonId);

        var member = admin with { PersonId = account.PersonId };
        using var client = app.ClientAs(member);
        var offered = Persons(await client.AssertPageAsync($"/site/Measurements/Edit?site={site.Id}"));
        Assert.Contains($"data-value=\"{account.PersonId}\"", offered, StringComparison.Ordinal);
        Assert.DoesNotContain(none, offered, StringComparison.Ordinal);
        var sheet = await app.SheetAsync(member, site);
        Assert.Equal(account.PersonId, sheet.PersonId);
        Assert.DoesNotContain(none, Persons(await client.AssertPageAsync($"/site/Measurements/Edit?id={sheet.Id}")), StringComparison.Ordinal);

        // a sheet that names nobody may stay so: whoever wrote it is no person of the company
        var bare = await app.SheetAsync(admin with { PersonId = 999_031 }, site);
        Assert.Null(bare.PersonId);
        Assert.Contains(none, Persons(await client.AssertPageAsync($"/site/Measurements/Edit?id={bare.Id}")), StringComparison.Ordinal);

        static string Persons(string html)
        {
            var from = html.IndexOf("name=\"PersonId\"", StringComparison.Ordinal);
            var to = html.IndexOf("name=\"Notes\"", StringComparison.Ordinal);
            Assert.True(from > 0 && to > from);
            return html[from..to];
        }
    }

    [DatabaseFact]
    public async Task A_comma_before_three_digits_is_not_clear_in_english()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var english = admin with { Language = "en" };
        var sheet = await app.SheetAsync(admin, site);
        var line = (await AddAsync(admin, "2 \u00d7 1,250")).Lines[0];
        Assert.Equal(2.5m, line.Quantity);
        var ex = await Assert.ThrowsAsync<BizException>(() => AddAsync(english, "2 \u00d7 1,250"));
        Assert.Equal(("formula", "site.Error.Formula.Number"), (ex.Code, ex.TextKey));

        // the formula of a colleague stays when only the place changes
        var moved = await app.SheetsAsync(english, s => s.ChangeLineAsync(sheet.Id, line.Id, new MeasurementLineInput { OrderLineId = line.OrderLineId, Formula = " 2 \u00d7 1,250 ", Location = "Flur" }));
        Assert.Equal(("Flur", 2.5m), (moved.Lines[0].Location, moved.Lines[0].Quantity));

        Task<MeasurementDto> AddAsync(BizActor actor, string formula) => app.SheetsAsync(actor, s => s.AddLineAsync(sheet.Id, new MeasurementLineInput { OrderLineId = order.Lines[0].Id, Formula = formula }));
    }

    [DatabaseFact]
    public async Task A_draft_of_the_final_invoice_says_that_it_is_in_the_way_and_hides_what_it_refuses()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "40");
        await app.AcceptAsync(admin, site, Today);
        Assert.False((await app.NowAsync(admin, site)).HasFinalInvoice);
        var draft = await app.FinalAsync(admin, site);
        Assert.True((await app.NowAsync(admin, site)).HasFinalInvoice);

        // who may not see invoices hears only that nothing goes
        var fitter = TestActors.Person(company, SiteModule.Read, SiteModule.Measure);
        Assert.Null((await app.NowAsync(fitter, site)).HasFinalInvoice);
        Assert.Equal(("site_settled", "site.Error.FinalDraft"), await RefusedAsync(() => app.SheetAsync(admin, site)));
        Assert.Equal(("site_settled", "site.Error.Settled"), await RefusedAsync(() => app.SheetAsync(fitter, site)));
        Assert.Equal(("site_settled", "site.Error.FinalDraft"), await RefusedAsync(() => app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Running))));

        using var client = app.ClientAs(admin);
        string[] refused = ["data-sheet-new", "data-progress-edit", "data-order-add", "data-order-remove", "data-site-status=\"Running\"", "data-site-status=\"Closed\""];
        var blocked = await AllAsync();
        Assert.DoesNotContain(refused, r => blocked.Contains(r, StringComparison.Ordinal));

        // issued, it can be closed; deleted, everything goes on
        await app.DeleteDraftAsync(admin, draft.Invoice.DocumentId);
        await app.DispatchAsync();
        var open = await AllAsync();
        Assert.Contains("data-sheet-new", open, StringComparison.Ordinal);
        Assert.Contains("data-site-status=\"Running\"", open, StringComparison.Ordinal);
        await app.IssueFinalAsync(admin, site);
        Assert.Equal(("site_settled", "site.Error.Settled"), await RefusedAsync(() => app.SheetAsync(admin, site)));
        Assert.Contains("data-site-status=\"Closed\"", await AllAsync(), StringComparison.Ordinal);
        await app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Closed));
        Assert.Contains("data-site-status=\"Accepted\"", await AllAsync(), StringComparison.Ordinal);

        async Task<string> AllAsync() => string.Concat(await Task.WhenAll(new[] { "overview", "orders", "measurements" }.Select(t => client.AssertPageAsync($"/site/Details?id={site.Id}&tab={t}"))));
        static async Task<(string, string)> RefusedAsync(Func<Task> action) => await Assert.ThrowsAsync<BizException>(action) is var ex ? (ex.Code, ex.TextKey) : default;
    }

    private async Task<List<TodoDto>> TodosAsync(long company, BizActor actor)
    {
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        return [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Site)];
    }
}
