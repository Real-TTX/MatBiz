using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>What the rest of the app sees of invoices: search, the tab at the contact, menu, tile, "Zu erledigen", files, the CSV.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingPlatformTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task Search_and_the_tab_of_the_contact_know_invoices_and_credit_notes()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await app.CancelAsync(admin, invoice.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));

        var found = (await FindAsync(admin, "GS-2026-0001")).Single(r => r.Record.Id == credit.Id);
        Assert.Equal((InvoicingDocuments.CreditNote, "Stornorechnung GS-2026-0001"), (found.Record.Type, found.Title));
        Assert.Equal(
            [InvoicingDocuments.CreditNote, InvoicingDocuments.Invoice],
            (await FindAsync(admin, "Elbblick")).Select(r => r.Record.Type).Where(IsOurs).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(await FindAsync(TestActors.Person(company), "Elbblick"), r => IsOurs(r.Record.Type));
        Assert.Empty(await FindAsync(TestActors.Admin(await app.CompanyAsync()), "GS-2026-0001"));

        // the way to the page of each
        using var client = app.ClientAs(admin);
        foreach (var (type, id, page) in new[] { (InvoicingDocuments.Invoice, invoice.Id, "Invoices"), (InvoicingDocuments.CreditNote, credit.Id, "CreditNotes") })
        {
            using var open = await client.GetAsync(new Uri($"/Open/{type}/{id}", UriKind.Relative));
            Assert.Equal($"/invoicing/{page}/Details?id={id}", open.Headers.Location?.ToString(), ignoreCase: true);
        }

        Assert.Equal((ContactInvoices.Key, "Rechnungen", 2), await TabAsync(admin, invoice.ContactId!.Value));
        Assert.Null(await TabAsync(TestActors.Person(company), invoice.ContactId.Value));
    }

    [DatabaseFact]
    public async Task The_tile_the_badge_and_the_tasks_follow_what_is_open()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        Assert.Equal((0m, "Alles bezahlt", null), Figures(await TileAsync(admin)));
        Assert.Null((await MenuAsync(admin)).Badge);

        await app.DraftAsync(admin); // a draft is no claim
        await app.InvoiceAsync(admin);
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Montage", 1m, 100m)) with { DocumentDate = Today.AddDays(-30) };
        var overdue = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));

        var tile = await TileAsync(admin);
        Assert.Equal((357m, "2 Rechnungen", "1 \u00fcberf\u00e4llig"), Figures(tile));
        Assert.Equal(TileTone.Error, tile!.Kpi!.PillTone);
        Assert.StartsWith("/invoicing/Invoices?status=open", tile.Href, StringComparison.Ordinal);
        Assert.Null(await TileAsync(TestActors.Person(company)));
        var badge = (await MenuAsync(admin)).Badge!;
        Assert.Equal(("1", MenuBadgeTone.Error, "1 \u00fcberf\u00e4llig"), (badge.Text, badge.Tone, badge.Label));

        await RefreshAsync(company);
        var point = Assert.Single(await TodosAsync(admin));
        Assert.Equal(
            (OverdueTodoSource.KeyOf(overdue.Id), $"Rechnung {overdue.Number} ist \u00fcberf\u00e4llig", "Caf\u00e9 Elbblick \u00b7 an die Zahlung erinnern", overdue.DueDate, "/invoicing/Invoices/Details?id=" + overdue.Id),
            (point.Key, point.Title, point.Line, point.DueDate, point.ActionHref));

        // it names number and customer: nothing without the right to read, nothing for whoever only reads
        Assert.Empty(await TodosAsync(TestActors.Person(company, InvoicingModule.Read)));
        Assert.Empty(await TodosAsync(TestActors.Person(company, InvoicingModule.Write)));
        Assert.Single(await TodosAsync(TestActors.Person(company, InvoicingModule.Read, InvoicingModule.Write)));

        // paid: done, by the module
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(overdue.Id, new BalanceInput(119m, 1)));
        await RefreshAsync(company);
        Assert.Empty(await TodosAsync(admin));
        Assert.Equal((238m, "1 Rechnung", null), Figures(await TileAsync(admin)));
        Assert.Null((await MenuAsync(admin)).Badge);
    }

    [DatabaseFact]
    public async Task Switched_off_nothing_of_the_module_is_left_to_see()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            Assert.Null(await TileAsync(admin));
            Assert.Null(await TabAsync(admin, invoice.ContactId!.Value));
            Assert.Empty(await FindAsync(admin, invoice.Number!));
            Assert.DoesNotContain((await app.AsAsync(admin, sp => sp.GetRequiredService<MenuService>().BuildAsync())).AllItems, i => i.Href.StartsWith("/invoicing", StringComparison.Ordinal));
        });
        Assert.NotNull(await TileAsync(admin));
    }

    [DatabaseFact]
    public async Task Files_hang_at_an_invoice_for_whoever_may_read_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var record = new RecordRef(InvoicingDocuments.Invoice, invoice.Id);
        async Task<(bool, bool)> RightsAsync(BizActor actor, RecordRef of)
        {
            var rights = await app.AsAsync(actor, sp => sp.GetRequiredService<IAttachments>().RightsAsync(of));
            return (rights.CanRead, rights.CanWrite);
        }

        Assert.Equal((true, true), await RightsAsync(admin, record));
        Assert.Equal((true, false), await RightsAsync(TestActors.Person(company, InvoicingModule.Read), record));
        Assert.Equal((false, false), await RightsAsync(TestActors.Person(company), record));
        Assert.Equal((false, false), await RightsAsync(TestActors.Admin(await app.CompanyAsync()), record));
        Assert.Equal((false, false), await RightsAsync(admin, new RecordRef(InvoicingDocuments.CreditNote, invoice.Id)));
    }

    [DatabaseFact]
    public async Task The_csv_has_what_the_list_shows_and_needs_its_own_right()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var paid = await app.InvoiceAsync(admin);
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(paid.Id, new BalanceInput(238m, 1)));

        const string export = "/transfer/export?type=invoicing.invoices&status=open";
        using var client = app.ClientAs(admin);
        var csv = await client.GetStringAsync(new Uri(export, UriKind.Relative));
        Assert.Contains(invoice.Number!, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(paid.Number!, csv, StringComparison.Ordinal);

        using var reader = app.ClientAs(TestActors.Person(company, InvoicingModule.Read));
        using var refused = await reader.GetAsync(new Uri(export, UriKind.Relative));
        Assert.False(refused.IsSuccessStatusCode);
        Assert.DoesNotContain("data-list-export", await reader.AssertPageAsync("/invoicing/Invoices"), StringComparison.Ordinal);
    }

    private static bool IsOurs(string type) => type is InvoicingDocuments.Invoice or InvoicingDocuments.CreditNote;

    private static (decimal? Value, string? Note, string? Pill) Figures(TileDto? tile) => (tile?.Kpi?.RawValue, tile?.Kpi?.Note, tile?.Kpi?.Pill);

    private Task RefreshAsync(long company) => app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);

    private async Task<List<TodoDto>> TodosAsync(BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Invoicing)];

    private async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items)];

    private async Task<(string Key, string Title, int? Count)?> TabAsync(BizActor actor, Guid contact) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IRecordContributions>().TabsAsync(new RecordRef(ContactInvoices.ContactType, contact))))
            .Where(t => t.Key == ContactInvoices.Key).Select(t => ((string, string, int?)?)(t.Key, t.Title, t.Count)).SingleOrDefault();

    /// <summary>The menu item as the next page shows it: a request that changes something forgets the kept counts, a call of a service does not.</summary>
    private async Task<MenuItemDto> MenuAsync(BizActor actor)
    {
        app.Services.GetRequiredService<MenuBadgeCache>().Forget(actor.CompanyId);
        return (await app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync())).AllItems.Single(i => i.Href == "/invoicing/Invoices");
    }

    private async Task<TileDto?> TileAsync(BizActor actor) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync())).Tiles.SingleOrDefault(t => t.Id == "invoicing.receivables");
}
