using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>What the rest of the app sees of quotes and orders: search, the tab at the contact, menu, tile, "Zu erledigen", files.</summary>
[Collection(SalesCollection.Name)]
public sealed class SalesPlatformTests(SalesFactory app)
{
    private const string Contact = "contacts.contact";

    [DatabaseFact]
    public async Task Search_and_the_tab_of_the_contact_know_quotes_and_orders_for_whoever_may_read_them()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        var order = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));

        // by number, by contact, by reference; each kind for its own right
        var found = Assert.Single(await FindAsync(admin, "AN-2026-0001"));
        Assert.Equal((SalesDocuments.Quote, quote.Id, "Angebot AN-2026-0001"), (found.Record.Type, found.Record.Id, found.Title));
        Assert.Equal([SalesDocuments.Order, SalesDocuments.Quote], (await FindAsync(admin, "Elbblick")).Select(f => f.Record.Type).Where(IsSales).Order(StringComparer.Ordinal));
        Assert.Equal([SalesDocuments.Order], (await FindAsync(TestActors.Person(company, SalesModule.OrdersRead), "Elbblick")).Select(f => f.Record.Type).Where(IsSales));
        Assert.DoesNotContain(await FindAsync(TestActors.Person(company), "Elbblick"), f => IsSales(f.Record.Type));
        Assert.Empty(await FindAsync(TestActors.Admin(await app.CompanyAsync()), "AN-2026-0001"));

        // the way to the page of the record
        using var client = app.ClientAs(admin);
        using (var open = await client.GetAsync(new Uri($"/Open/{SalesDocuments.Order}/{order.Id}", UriKind.Relative)))
        {
            Assert.Equal("/sales/Orders/Details?id=" + order.Id, open.Headers.Location?.ToString(), ignoreCase: true);
        }

        // the tab counts what the person may read
        var contact = quote.ContactId!.Value;
        Assert.Equal((ContactSalesTab.Key, "Angebote & Auftr\u00e4ge", 2), await TabAsync(admin, contact));
        Assert.Equal((ContactSalesTab.Key, "Angebote & Auftr\u00e4ge", 1), await TabAsync(TestActors.Person(company, SalesModule.QuotesRead), contact));
        Assert.Null(await TabAsync(TestActors.Person(company), contact));
    }

    [DatabaseFact]
    public async Task Switched_off_the_menu_the_tile_the_tab_and_the_search_are_gone()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        await app.OrderAsync(admin);
        await app.OrderAsync(admin);

        var items = (await MenuAsync(admin)).ToDictionary(i => i.Href);
        Assert.Equal(("Angebote", "1", "1 ohne Antwort"), (items["/sales/Quotes"].Title, items["/sales/Quotes"].Badge?.Text, items["/sales/Quotes"].Badge?.Label));
        Assert.Equal(("Auftr\u00e4ge", "2", "2 nicht best\u00e4tigt"), (items["/sales/Orders"].Title, items["/sales/Orders"].Badge?.Text, items["/sales/Orders"].Badge?.Label));
        Assert.Equal(["/sales/Quotes/Edit", "/sales/Orders/Edit"], await CreateAsync(admin));

        // each entry for its right; "New" for whoever writes
        var reader = TestActors.Person(company, SalesModule.OrdersRead);
        Assert.Equal(["/sales/Orders"], (await MenuAsync(reader)).Select(i => i.Href).Where(h => h.StartsWith("/sales", StringComparison.Ordinal)));
        Assert.Empty(await CreateAsync(reader));

        await app.WhileOffAsync(company, async () =>
        {
            Assert.DoesNotContain(await MenuAsync(admin), i => i.Href.StartsWith("/sales", StringComparison.Ordinal));
            Assert.Empty(await CreateAsync(admin));
            Assert.Null(await TileAsync(admin));
            Assert.Null(await TabAsync(admin, quote.ContactId!.Value));
            Assert.Empty(await FindAsync(admin, quote.Number!));
            using var client = app.ClientAs(admin);
            foreach (var page in new[] { "/sales/Quotes", "/sales/Orders/Edit", "/sales/Contact?id=" + quote.ContactId })
            {
                using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
            }
        });
        Assert.NotNull(await TileAsync(admin));
    }

    [DatabaseFact]
    public async Task The_tile_sums_the_quotes_that_wait_for_an_answer()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        Assert.Equal((0m, "Kein Angebot wartet auf Antwort"), Figures(await TileAsync(admin)));

        await app.QuoteAsync(admin); // a draft does not count
        await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Reject);
        await app.SentQuoteAsync(admin);
        Assert.Equal((200m, "1 Angebot, netto"), Figures(await TileAsync(admin)));
        await app.SentQuoteAsync(admin, SalesFactory.Line("Kabel", 3m, 33.33m));

        var tile = await TileAsync(admin);
        Assert.Equal((299.99m, "2 Angebote, netto"), Figures(tile));
        Assert.Equal("/sales/Quotes?state=sent", tile!.Href);

        // the page behind the tile shows the same two
        using var client = app.ClientAs(admin);
        var list = await client.AssertPageAsync(tile.Href!);
        Assert.Contains("AN-2026-0003", list, StringComparison.Ordinal);
        Assert.Contains("AN-2026-0004", list, StringComparison.Ordinal);
        Assert.DoesNotContain("AN-2026-0001", list, StringComparison.Ordinal);

        // without the right to read quotes there is no tile
        Assert.Null(await TileAsync(TestActors.Person(company, SalesModule.OrdersRead)));
    }

    [DatabaseFact]
    public async Task A_sent_quote_that_ends_soon_is_a_task_until_it_is_answered()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var today = new DateOnly(2026, 6, 15);
        async Task<DocumentDto> UntilAsync(DateOnly? until, bool send = true)
        {
            var quote = await app.QuoteAsync(admin);
            quote = await app.DocsAsync(admin, d => d.UpdateAsync(quote.Id, DocumentInputs.From(quote) with { DocumentDate = today.AddDays(-20), ValidUntil = until }, quote.Revision));
            return send ? await app.ActAsync(admin, quote, QuoteActions.Send) : quote;
        }

        var soon = await UntilAsync(today.AddDays(7));
        var ended = await UntilAsync(today.AddDays(-1));
        await UntilAsync(today.AddDays(8)); // later
        await UntilAsync(null); // never ends
        await UntilAsync(today, send: false); // the customer does not have it

        await RefreshAsync(company);
        var points = (await TodosAsync(admin)).ToDictionary(t => t.Key!);
        Assert.Equal(new[] { SalesTodoSource.KeyOf(soon.Id), SalesTodoSource.KeyOf(ended.Id) }.Order(StringComparer.Ordinal), points.Keys.Order(StringComparer.Ordinal));
        var point = points[SalesTodoSource.KeyOf(soon.Id)];
        Assert.Equal(
            ($"Angebot {soon.Number} l\u00e4uft bald ab", "Caf\u00e9 Elbblick \u00b7 nachfassen", TodoSeverity.Info, (DateOnly?)today.AddDays(7), "/sales/Quotes/Details?id=" + soon.Id),
            (point.Title, point.Line, point.Severity, point.DueDate, point.ActionHref));
        Assert.Equal(($"Angebot {ended.Number} ist abgelaufen", TodoSeverity.Warn), (points[SalesTodoSource.KeyOf(ended.Id)].Title, points[SalesTodoSource.KeyOf(ended.Id)].Severity));

        // once more: the same two; whoever cannot answer the quote does not get it
        await RefreshAsync(company);
        Assert.Equal(2, (await TodosAsync(admin)).Count);
        Assert.Empty(await TodosAsync(TestActors.Person(company, SalesModule.QuotesRead)));
        Assert.Empty(await TodosAsync(TestActors.Person(company, SalesModule.QuotesWrite))); // it names number and customer: nothing without the right to read
        Assert.Equal(2, (await TodosAsync(TestActors.Person(company, SalesModule.QuotesRead, SalesModule.QuotesWrite))).Count);

        // answered: done, by the module
        await app.ActAsync(admin, ended, QuoteActions.Reject);
        await app.SalesAsync(admin, s => s.ToOrderAsync(soon.Id));
        await RefreshAsync(company);
        Assert.Empty(await TodosAsync(admin));
        Assert.Equal(TodoState.Done, (await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().GetAsync(point.Id)))!.State);
    }

    [DatabaseFact]
    public async Task Files_hang_at_a_document_for_whoever_may_read_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        var record = new RecordRef(SalesDocuments.Quote, quote.Id);
        byte[] text = [.. "%PDF-1.4\n%%EOF\n"u8];

        // also at a quote that is sent: the customer's answer comes afterwards
        var file = await app.AsAsync(admin, sp => sp.GetRequiredService<IAttachments>().AddAsync(record, new FileUpload("Zusage.pdf", text.Length, new MemoryStream(text)), null));

        Task<AttachmentRights> RightsAsync(BizActor actor, RecordRef of) => app.AsAsync(actor, sp => sp.GetRequiredService<IAttachments>().RightsAsync(of));
        Assert.Equal((true, true), Of(await RightsAsync(admin, record)));
        Assert.Equal((true, false), Of(await RightsAsync(TestActors.Person(company, SalesModule.QuotesRead), record)));
        Assert.Equal((false, false), Of(await RightsAsync(TestActors.Person(company, SalesModule.OrdersRead, SalesModule.OrdersWrite), record)));
        Assert.Equal((false, false), Of(await RightsAsync(TestActors.Admin(await app.CompanyAsync()), record)));

        // an order's id is no quote's
        Assert.Equal((false, false), Of(await RightsAsync(admin, new RecordRef(SalesDocuments.Order, quote.Id))));

        // the page has them in a tab, with the way to the file
        using var client = app.ClientAs(admin);
        var view = await client.AssertPageAsync("/sales/Quotes/Details?id=" + quote.Id);
        Assert.Contains("tab=attachments", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Zusage.pdf", view, StringComparison.Ordinal);
        Assert.Contains("Zusage.pdf", await client.AssertPageAsync($"/sales/Quotes/Details?id={quote.Id}&tab=attachments"), StringComparison.Ordinal);
        Assert.NotEqual(Guid.Empty, file.File.Id);
    }

    private static (bool Read, bool Write) Of(AttachmentRights rights) => (rights.CanRead, rights.CanWrite);

    private static bool IsSales(string type) => type is SalesDocuments.Quote or SalesDocuments.Order;

    private static (decimal? Value, string? Note) Figures(Contracts.Home.TileDto? tile) => (tile?.Kpi?.RawValue, tile?.Kpi?.Note);

    private Task RefreshAsync(long company) => app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);

    private async Task<List<TodoDto>> TodosAsync(BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == Contracts.Modules.ModuleIds.Sales)];

    private async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items)];

    private async Task<(string Key, string Title, int? Count)?> TabAsync(BizActor actor, Guid contact) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IRecordContributions>().TabsAsync(new RecordRef(Contact, contact))))
            .Where(t => t.Key == ContactSalesTab.Key).Select(t => ((string, string, int?)?)(t.Key, t.Title, t.Count)).SingleOrDefault();

    private async Task<List<Contracts.Shell.MenuItemDto>> MenuAsync(BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync())).AllItems];

    private async Task<List<string>> CreateAsync(BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().CreateEntriesAsync())).Select(e => e.Href).Where(h => h.StartsWith("/sales", StringComparison.Ordinal))];

    private async Task<Contracts.Home.TileDto?> TileAsync(BizActor actor) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync())).Tiles.SingleOrDefault(t => t.Id == "sales.openQuotes");
}
