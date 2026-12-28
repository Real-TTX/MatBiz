using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Projects;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Projects;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>Every hour is billed exactly once (E-05): drafts, two people at once, a draft that goes, invoices taken back in one or several parts, and news that come late or never.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectBillingTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task The_draft_has_the_standard_texts_of_the_company()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetAsync(company, ("invoicing.priceMode", "Gross"), ("invoicing.introduction", "Vielen Dank."), ("invoicing.terms", "Bitte Nummer angeben."));
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 2m);
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, project.Id)).Run.DocumentId);
        Assert.Equal(("Vielen Dank.", "Bitte Nummer angeben."), (invoice.IntroText, invoice.ClosingText));
        Assert.Equal((Domain.PriceMode.Net, 180m), (invoice.PriceMode, invoice.Totals.Net));
    }

    [DatabaseFact]
    public async Task Unbilled_billable_hours_become_one_invoice_draft()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var anna = await app.PersonAsync(company, "staff");
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 6m, day: Today.AddDays(-3));
        await app.BookAsync(admin, project.Id, 2m, billable: false, day: Today.AddDays(-3));
        await app.BookAsync(anna, project.Id, 1.25m, day: Today.AddDays(-1));
        await app.BookAsync(anna, project.Id, 0.5m);
        await app.BookAsync(anna, project.Id, 3m, day: Today.AddDays(2)); // ahead: it waits

        var preview = await app.BillingAsync(admin, b => b.PreviewAsync(project.Id, new BillingInput()));
        Assert.Equal((7.75m, 697.50m, 2, Today.AddDays(-3), Today, null), (preview.Hours, preview.Amount, preview.Lines.Count, preview.From, preview.To, preview.DraftId));
        Assert.Equal(0, await app.InvoiceCountAsync(admin));

        var made = await app.BillAsync(admin, project.Id);
        Assert.Equal((false, BillingRunStatus.Drafted, 7.75m, 697.50m), (made.Existing, made.Run.Status, made.Run.Hours, made.Run.Amount));
        var invoice = await app.GetAsync(admin, made.Run.DocumentId);
        Assert.Equal((DocumentPhase.Draft, 697.50m, project.Number, "Umbau"), (invoice.Phase, invoice.Totals.Net, invoice.Reference, invoice.Subject));
        Assert.Equal((Today.AddDays(-3), Today, project.ContactId), (invoice.SupplyDate, invoice.SupplyDateTo, invoice.ContactId));
        Assert.Equal([1.75m, 6m], invoice.Lines.Select(l => l.Quantity).Order());
        Assert.All(invoice.Lines, l => Assert.Equal((90m, "Arbeitszeit", "Std."), (l.UnitPrice, l.Name, l.Unit)));

        var stored = await app.StoredAsync(admin, project.Id);
        Assert.Equal((12.75m, 10.75m, 3m, 270m), (stored.BookedHours, stored.BillableHours, stored.UnbilledHours, stored.UnbilledValue));
        Assert.Equal(3, (await app.EntriesAsync(admin, project.Id)).Count(t => t.State == TimeEntryState.Drafted && !t.CanChange));
        Assert.Equal(7.75m, Assert.Single(await app.ToldAsync<ProjectBilledEvent>(company, ProjectsEvents.Billed)).Hours);
    }

    [DatabaseFact]
    public async Task Two_clicks_and_two_people_make_one_draft()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var other = await app.PersonAsync(company, "manager");
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 4m);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => app.BillAsync(i % 2 == 0 ? admin : other, project.Id)));
        Assert.Single(results.Select(r => r.Run.DocumentId).Distinct());
        Assert.Single(results, r => !r.Existing);
        Assert.Equal(1, await app.InvoiceCountAsync(admin));

        // hours booked meanwhile wait for the next one
        await app.BookAsync(admin, project.Id, 1m);
        var draft = (await app.BillAsync(admin, project.Id)).Run;
        Assert.Equal((true, 4m), ((await app.BillAsync(admin, project.Id)).Existing, draft.Hours));
        await app.IssueAsync(admin, await app.GetAsync(admin, draft.DocumentId));
        var next = await app.BillAsync(admin, project.Id); // the news of the issue is still on its way
        Assert.Equal((false, 1m), (next.Existing, next.Run.Hours));
        Assert.Equal([BillingRunStatus.Drafted, BillingRunStatus.Issued], (await app.RunsAsync(admin, project.Id)).Select(r => r.Status));
        await app.DispatchAsync();
        Assert.Equal([BillingRunStatus.Drafted, BillingRunStatus.Issued], (await app.RunsAsync(admin, project.Id)).Select(r => r.Status));
    }

    [DatabaseFact]
    public async Task Booking_changing_and_billing_at_once_lose_nothing()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        var entry = await app.BookAsync(admin, project.Id, 1m);
        var others = Enumerable.Range(0, 4).Select(_ => CodeAsync(() => app.BookAsync(admin, project.Id, 1m)));
        var change = CodeAsync(() => app.UpdateAsync(admin, entry, t => t with { Hours = 2m }));
        var billed = app.BillAsync(admin, project.Id);
        await Task.WhenAll([.. others, change, billed]);

        var run = (await billed).Run;
        var entries = await app.EntriesAsync(admin, project.Id);
        Assert.Equal(run.Hours, entries.Where(t => t.State == TimeEntryState.Drafted).Sum(t => t.Hours));
        Assert.Equal(run.Hours, (await app.GetAsync(admin, run.DocumentId)).Lines.Sum(l => l.Quantity));
        Assert.Equal(await change is null ? 6m : 5m, entries.Sum(t => t.Hours));
        Assert.Contains(await change, new[] { null, "time_billed" });
    }

    [DatabaseFact]
    public async Task A_deleted_draft_frees_the_hours()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        var entry = await app.BookAsync(admin, project.Id, 4m);
        var first = (await app.BillAsync(admin, project.Id)).Run;
        Assert.Equal("time_billed", await CodeAsync(() => app.UpdateAsync(admin, entry, t => t with { Hours = 5m })));
        await app.DeleteDraftAsync(admin, first.DocumentId);
        await app.DispatchAsync();
        Assert.Equal((4m, TimeEntryState.Open), ((await app.StoredAsync(admin, project.Id)).UnbilledHours, (await app.EntriesAsync(admin, project.Id)).Single().State));
        Assert.Equal(BillingRunStatus.Discarded, Assert.Single(await app.RunsAsync(admin, project.Id)).Status);

        // deleted, and billed again before the news of it arrives: the late news does nothing to the new draft
        var second = (await app.BillAsync(admin, project.Id)).Run;
        var held = await app.BillingAsync(admin, b => b.PreviewAsync(project.Id, new BillingInput()));
        Assert.Equal((0m, second.DocumentId), (held.Hours, held.DraftId));
        await app.DeleteDraftAsync(admin, second.DocumentId);
        var free = await app.BillingAsync(admin, b => b.PreviewAsync(project.Id, new BillingInput()));
        Assert.Equal((4m, null), (free.Hours, free.DraftId));
        var third = await app.BillAsync(admin, project.Id);
        Assert.Equal((false, 4m), (third.Existing, third.Run.Hours));
        await app.DispatchAsync();
        Assert.Equal([BillingRunStatus.Drafted, BillingRunStatus.Discarded, BillingRunStatus.Discarded], (await app.RunsAsync(admin, project.Id)).Select(r => r.Status));
        Assert.Equal(TimeEntryState.Drafted, (await app.EntriesAsync(admin, project.Id)).Single().State);
    }

    [DatabaseFact]
    public async Task An_issued_invoice_locks_its_hours()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        var entry = await app.BookAsync(admin, project.Id, 4m);
        var run = (await app.BillAsync(admin, project.Id)).Run;
        var invoice = await app.IssueAsync(admin, await app.GetAsync(admin, run.DocumentId));
        await app.DispatchAsync();
        var billed = Assert.Single(await app.RunsAsync(admin, project.Id));
        Assert.Equal((BillingRunStatus.Issued, invoice.Number, 360m), (billed.Status, billed.DocumentNumber, billed.InvoicedAmount));
        Assert.Equal((TimeEntryState.Billed, false), ((await app.EntriesAsync(admin, project.Id)).Single().State, (await app.EntriesAsync(admin, project.Id)).Single().CanChange));
        Assert.Equal("time_billed", await CodeAsync(() => app.UpdateAsync(admin, entry, t => t with { Hours = 5m })));
        Assert.Equal("time_billed", await CodeAsync(() => app.TimesAsync(admin, async t =>
        {
            await t.DeleteAsync(entry.Id);
            return true;
        })));
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, project.Id)));
        Assert.Equal("project_has_hours", await CodeAsync(() => app.ProjectsAsync(admin, async p =>
        {
            await p.DeleteAsync(project.Id);
            return true;
        })));
    }

    [DatabaseFact]
    public async Task A_cancelled_invoice_frees_the_hours_and_a_partial_credit_note_does_not()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 4m);
        var invoice = await IssuedAsync();
        await app.CancelAsync(admin, invoice.Id);
        await app.DispatchAsync();
        Assert.Equal(4m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        // billed again; one hour is credited: a matter of the price, the hours stay billed
        invoice = await IssuedAsync();
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.DispatchAsync();
        Assert.Equal((0m, TimeEntryState.Billed), ((await app.StoredAsync(admin, project.Id)).UnbilledHours, (await app.EntriesAsync(admin, project.Id)).Single().State));
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, project.Id)));

        // the rest follows: now the whole invoice is taken back
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 3m));
        await app.DispatchAsync();
        Assert.Equal(4m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);
        Assert.Equal((false, 4m), ((await app.BillAsync(admin, project.Id)).Existing, (await app.BillAsync(admin, project.Id)).Run.Hours));

        async Task<DocumentDto> IssuedAsync()
        {
            var run = (await app.BillAsync(admin, project.Id)).Run;
            var issued = await app.IssueAsync(admin, await app.GetAsync(admin, run.DocumentId));
            await app.DispatchAsync();
            return issued;
        }
    }

    [DatabaseFact]
    public async Task A_copy_of_the_cancelled_invoice_is_asked_about()
    {
        var admin = TestActors.Admin(await app.ProjectCompanyAsync());
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 4m);
        var run = (await app.BillAsync(admin, project.Id)).Run;
        await app.IssueAsync(admin, await app.GetAsync(admin, run.DocumentId));
        await app.CancelAsync(admin, run.DocumentId);

        // cancelled alone: the hours are open again, and nobody is asked, also before the news of it arrives
        var page = $"/projects/Bill?id={project.Id}";
        using var client = app.ClientAs(admin);
        Assert.Null((await PreviewAsync()).OtherInvoiceId);
        await app.DispatchAsync();
        Assert.Null((await PreviewAsync()).OtherInvoiceId);
        Assert.DoesNotContain("data-bill-other", await client.AssertPageAsync(page), StringComparison.Ordinal);

        // the cancelled invoice written anew by hand: the project knows nothing of it
        var copy = await CopyAsync(run.DocumentId);
        Assert.Equal((4m, copy.Id, null), ((await PreviewAsync()).Hours, (await PreviewAsync()).OtherInvoiceId, (await PreviewAsync()).OtherInvoiceNumber));
        Assert.Equal("invoice_exists", await CodeAsync(() => app.BillAsync(admin, project.Id)));
        copy = await app.IssueAsync(admin, copy);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.BillAsync(admin, project.Id));
        Assert.Equal(("invoice_exists", "projects.Error.InvoiceExists", copy.Number), (refused.Code, refused.TextKey, refused.Args.Single()));
        Assert.Equal(4m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        // over the interface the same, with a code of its own
        using (var api = await client.PostJsonAsync($"{ProjectsFactory.ProjectsApi}projects/{project.Id}/bill", new { }))
        {
            Assert.Equal((System.Net.HttpStatusCode.UnprocessableEntity, true), (api.StatusCode, (await api.Content.ReadAsStringAsync()).Contains("invoice_exists", StringComparison.Ordinal)));
        }

        // the page says what to do, and yes means yes
        var html = await client.AssertPageAsync(page);
        Assert.Contains($"Die Rechnung {copy.Number} nennt dieses Projekt schon.", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        var fields = EditorForms.FormOf(html, "bill-form");
        Assert.Equal("true", fields["Again"]);
        using (var plain = await client.PostFormAsync(page, new Dictionary<string, string>(fields) { ["Again"] = "false" }, page))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, plain.StatusCode);
        }

        using (var yes = await client.PostFormAsync(page, fields, page))
        {
            Assert.StartsWith("/Open/invoicing.invoice/", yes.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        // hours of other days were on no invoice yet: nobody is asked about them
        await app.IssueAsync(admin, await app.GetAsync(admin, (await app.BillAsync(admin, project.Id)).Run.DocumentId));
        await app.BookAsync(admin, project.Id, 1m, day: Today.AddDays(-9));
        Assert.Null((await PreviewAsync()).OtherInvoiceId);
        Assert.False((await app.BillAsync(admin, project.Id)).Existing);

        Task<BillingPreviewDto> PreviewAsync() => app.BillingAsync(admin, b => b.PreviewAsync(project.Id, new BillingInput()));
        Task<DocumentDto> CopyAsync(Guid invoice) => app.AsAsync(admin, async sp =>
            await sp.GetRequiredService<IDocuments>().CreateAsync(InvoicingDocuments.Invoice, await sp.GetRequiredService<IDocumentEditor>().CopyAsync(invoice)));
    }

    [DatabaseFact]
    public async Task An_invoice_for_something_else_may_name_the_project()
    {
        var admin = TestActors.Admin(await app.ProjectCompanyAsync());
        var project = await app.ProjectAsync(admin);
        var travel = await app.InputAsync(admin, InvoicingDocuments.Invoice, project.ContactId!.Value, Line("Reisekosten", 1m, 50m)) with { Reference = project.Number };
        await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, travel)));
        await app.BookAsync(admin, project.Id, 2m);
        Assert.False((await app.BillAsync(admin, project.Id)).Existing);

        // a cancelled invoice with another reference: its copy is found by the same words, but only for the same customer
        var other = await app.ProjectAsync(admin);
        await app.BookAsync(admin, other.Id, 2m);
        var draft = await app.GetAsync(admin, (await app.BillAsync(admin, other.Id)).Run.DocumentId);
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Reference = "Bestellung 4711" }, draft.Revision));
        await app.IssueAsync(admin, draft);
        await app.CancelAsync(admin, draft.Id);
        await WriteAsync(await app.CustomerAsync(admin));
        Assert.Null(await OtherAsync());
        Assert.Equal(await WriteAsync(other.ContactId!.Value), await OtherAsync());

        async Task<Guid> WriteAsync(Guid customer)
        {
            var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, customer, Line("Arbeitszeit", 2m, 90m)) with { Reference = "Bestellung 4711" };
            return (await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input))).Id;
        }

        async Task<Guid?> OtherAsync() => (await app.BillingAsync(admin, b => b.PreviewAsync(other.Id, new BillingInput()))).OtherInvoiceId;
    }

    [DatabaseFact]
    public async Task What_happened_while_a_module_was_off_is_made_up_for()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 4m);
        var run = (await app.BillAsync(admin, project.Id)).Run;

        // the draft goes while nobody here listens
        await app.WhileOffAsync(company, ModuleIds.Projects, async () =>
        {
            await app.DeleteDraftAsync(admin, run.DocumentId);
            await app.DispatchAsync();
        });
        await app.DispatchAsync();
        Assert.Equal(4m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        // while the invoices are off, nothing is free, and hours go on
        await app.BillAsync(admin, project.Id);
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            await app.DispatchAsync();
            Assert.Equal("module_off", await CodeAsync(() => app.BillAsync(admin, project.Id)));
            Assert.Equal(TimeEntryState.Drafted, (await app.EntriesAsync(admin, project.Id)).Single().State);
            await app.BookAsync(admin, project.Id, 1m);
        });
        await app.DispatchAsync();
        Assert.Equal((5m, 1m), ((await app.StoredAsync(admin, project.Id)).BookedHours, (await app.StoredAsync(admin, project.Id)).UnbilledHours));
        Assert.True((await app.BillAsync(admin, project.Id)).Existing);
    }

    [DatabaseFact]
    public async Task What_is_missing_is_said_before_anything_is_made()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var own = await app.ProjectAsync(admin, p => p with { ContactId = null });
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, own.Id)));
        await app.BookAsync(admin, own.Id, 1m);
        Assert.Equal("no_customer", await CodeAsync(() => app.BillAsync(admin, own.Id)));

        var free = await app.ProjectAsync(admin, p => p with { HourlyRate = null });
        await app.BookAsync(admin, free.Id, 1m);
        Assert.Equal("no_rate", await CodeAsync(() => app.BillAsync(admin, free.Id)));
        Assert.Null((await app.BillingAsync(admin, b => b.PreviewAsync(free.Id, new BillingInput()))).Rate);
        Assert.Equal("end_before_start", await CodeAsync(() => app.BillAsync(admin, free.Id, new BillingInput(Today, Today.AddDays(-1)))));
        Assert.Equal(0, await app.InvoiceCountAsync(admin));

        // the hours were not touched
        await app.ConfigureAsync(company, (ProjectsModule.HourlyRateKey, "75.5"));
        Assert.Equal(75.5m, (await app.BillAsync(admin, free.Id)).Run.Amount);
        Assert.Equal("forbidden", await CodeAsync(() => app.BillAsync(TestActors.Person(company, [.. ProjectsFactory.Booking, ProjectsModule.Bill]), free.Id)));
    }

    [DatabaseFact]
    public async Task A_line_counts_hours_whatever_the_service_is_sold_in()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Beratung", Kind = ItemKind.Service, Unit = "tag", SalesPrice = 800m }));
        var project = await app.ProjectAsync(admin, p => p with { ItemId = item.Id, HourlyRate = 100m });
        await app.BookAsync(admin, project.Id, 8m);
        var line = Assert.Single((await app.GetAsync(admin, (await app.BillAsync(admin, project.Id)).Run.DocumentId)).Lines);
        Assert.Equal(("Beratung", 8m, "Std.", 100m), (line.Name, line.Quantity, line.Unit, line.UnitPrice));
    }

    [DatabaseFact]
    public async Task Days_and_lines_are_what_was_chosen()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { HourlyRate = 33.33m });
        for (var i = 1; i <= 4; i++)
        {
            await app.BookAsync(admin, project.Id, 0.25m, day: Today.AddDays(-i), text: "Tag " + i);
        }

        var input = new BillingInput(Today.AddDays(-3), Today.AddDays(-1), TimeGrouping.PerEntry);
        var preview = await app.BillingAsync(admin, b => b.PreviewAsync(project.Id, input));
        var run = (await app.BillAsync(admin, project.Id, input)).Run;
        var invoice = await app.GetAsync(admin, run.DocumentId);
        Assert.Equal((24.99m, 24.99m, 24.99m), (preview.Amount, run.Amount, invoice.Totals.Net)); // 3 x 8.33
        Assert.Equal(["12.06.2026: Tag 3", "13.06.2026: Tag 2", "14.06.2026: Tag 1"], invoice.Lines.Select(l => l.Description));
        Assert.Equal(0.25m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        // the closed project bills the rest, in one line: one day is no span
        await app.DeleteDraftAsync(admin, run.DocumentId);
        await app.ChangeAsync(admin, project.Id, p => p with { Status = ProjectStatus.Completed });
        run = (await app.BillAsync(admin, project.Id, new BillingInput(To: Today.AddDays(-4), Grouping: TimeGrouping.Total))).Run;
        invoice = await app.GetAsync(admin, run.DocumentId);
        Assert.Equal((Today.AddDays(-4), null, 8.33m), (invoice.SupplyDate, invoice.SupplyDateTo, invoice.Totals.Net));
        Assert.Null(Assert.Single(invoice.Lines).Description);
    }

    [DatabaseFact]
    public async Task A_customer_abroad_gets_the_tax_case_of_a_service()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Radio Wien", Country = "AT", PostalCode = "1010", City = "Wien", VatId = "ATU12345675", Kind = ContactKind.Company });
        var project = await app.ProjectAsync(admin, p => p with { ContactId = contact });
        await app.BookAsync(admin, project.Id, 2m);
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, project.Id)).Run.DocumentId);
        Assert.Equal((180m, 0m), (invoice.Totals.Net, invoice.Totals.Tax));
        Assert.Equal(InvoicingDocuments.Invoice, invoice.TypeId);
    }
}
