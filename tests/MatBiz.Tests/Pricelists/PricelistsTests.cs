using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Pos.Business;
using MatBiz.Pricelists.Business;
using MatBiz.Subscriptions.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using RecurrenceInterval = MatBill.Domain.Billing.RecurrenceInterval;

namespace MatBiz.Tests.Pricelists;

/// <summary>Price lists and what a document takes from them (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PricelistsTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_document_line_takes_the_price_of_the_contacts_list()
    {
        var admin = await app.WholesaleAsync();
        var (dealer, other) = (await app.CustomerAsync(admin), await app.CustomerAsync(admin));
        var (record, cable) = (await app.ArticleAsync(admin, "Plattenspieler", 100m), await app.ArticleAsync(admin, "Kabel", 10m));
        var list = await app.PriceListAsync(admin, "H1", prices: (record, 80m));
        await app.PriceAsync(admin, list.Id, record, 70m, 10m);
        await app.ForContactAsync(admin, list.Id, dealer);

        // the price with its source, by quantity; an item the list does not have keeps its own
        var line = await app.LineOfAsync(admin, dealer, record);
        Assert.Equal((80m, "Preisliste Liste H1", false), (line.UnitPrice, line.PriceSource, line.PriceMissing));
        Assert.Equal([80m, 70m, 70m], new[] { await app.PriceOfAsync(admin, dealer, record, 9.999m), await app.PriceOfAsync(admin, dealer, record, 10m), await app.PriceOfAsync(admin, dealer, record, 500m) });
        Assert.Equal((10m, string.Empty), await app.LineOfAsync(admin, dealer, cable) is var own ? (own.UnitPrice, own.PriceSource) : default);
        Assert.Equal(100m, await app.PriceOfAsync(admin, other, record));

        // a typed price is nobody's
        var typed = await app.LineOfAsync(admin, dealer, record, typed: 95m);
        Assert.Equal((95m, null), (typed.UnitPrice, typed.PriceSource));

        // switched off everything is as it was, and on again too
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pricelists, async () =>
        {
            var plain = await app.LineOfAsync(admin, dealer, record);
            Assert.Equal((100m, string.Empty), (plain.UnitPrice, plain.PriceSource));
            using var client = app.ClientAs(admin);
            using var door = await client.GetAsync(new Uri("/pricelists", UriKind.Relative));
            Assert.Equal(System.Net.HttpStatusCode.NotFound, door.StatusCode);
        });
        Assert.Equal(80m, await app.PriceOfAsync(admin, dealer, record));
    }

    [DatabaseFact]
    public async Task The_list_of_the_contact_goes_before_the_one_of_its_group_and_a_rank_decides()
    {
        var admin = await app.WholesaleAsync();
        var item = await app.ArticleAsync(admin, "Tonarm", 100m);
        var groups = await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Fields.ILookups>().ValuesAsync("contacts.group"));
        var group = groups[0].Key;
        var contact = await app.CustomerAsync(admin, c => c with { Group = group });
        var byGroup = await app.PriceListAsync(admin, "G", prices: (item, 60m));
        await app.ForGroupAsync(admin, byGroup.Id, group);
        Assert.Equal(60m, await app.PriceOfAsync(admin, contact, item));

        var (second, first) = (await app.PriceListAsync(admin, "A", prices: (item, 85m)), await app.PriceListAsync(admin, "Z", prices: (item, 90m)));
        await app.ForContactAsync(admin, second.Id, contact, 2);
        await app.ForContactAsync(admin, first.Id, contact, 1);
        Assert.Equal(90m, await app.PriceOfAsync(admin, contact, item));

        // the setting of the documents decides against the price of the item, not the list
        var dear = await app.ArticleAsync(admin, "Nadel", 50m);
        await app.PriceAsync(admin, first.Id, dear, 55m);
        Assert.Equal(55m, await app.PriceOfAsync(admin, contact, dear));
        await app.SettingsAsync(admin, Kernel.Modules.KernelManifest.ModuleId, ("doc.priceRule", "lowest"));
        Assert.Equal(50m, await app.PriceOfAsync(admin, contact, dear));
    }

    [DatabaseFact]
    public async Task A_list_counts_on_the_day_of_the_document_only_while_it_is_in_use_and_in_its_currency()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Verstaerker", 100m));
        var list = await app.PriceListAsync(admin, "S", l => l with { ValidFrom = Today, ValidTo = Today.AddDays(5) }, (item, 80m));
        await app.ForContactAsync(admin, list.Id, contact);
        foreach (var (days, price) in new[] { (-1, 100m), (0, 80m), (5, 80m), (6, 100m) })
        {
            Assert.Equal(price, await app.PriceOfAsync(admin, contact, item, change: d => d with { DocumentDate = Today.AddDays(days) }));
        }

        // another currency than the document: nobody converts
        Assert.NotEqual(80m, await app.PriceOfAsync(admin, contact, item, change: d => d with { Currency = "USD" }));
        var dollars = await app.PriceListAsync(admin, "US", l => l with { Currency = "usd" }, (item, 75m));
        await app.ForContactAsync(admin, dollars.Id, contact, 1);
        Assert.Equal(75m, await app.PriceOfAsync(admin, contact, item, change: d => d with { Currency = "USD" }));
        Assert.Equal(80m, await app.PriceOfAsync(admin, contact, item));

        list = (await app.ListsAsync(admin, l => l.FindAsync(list.Id)))!;
        Assert.True(list.AppliesToday);
        list = await app.ListsAsync(admin, l => l.SaveAsync(InputOf(list) with { IsActive = false }));
        Assert.False(list.AppliesToday);
        Assert.Equal(100m, await app.PriceOfAsync(admin, contact, item));
    }

    [DatabaseFact]
    public async Task Net_and_gross_prices_and_the_discount_of_a_list_follow_the_document()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item, plain) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Boxen", 100m), await app.ArticleAsync(admin, "Staender", 119m, mode: PriceMode.Gross));
        var gross = await app.PriceListAsync(admin, "B", l => l with { PriceMode = PriceMode.Gross, DiscountPercent = 10m }, (item, 95.20m));
        await app.ForContactAsync(admin, gross.Id, contact);
        Assert.Equal((80m, 95.20m), (await app.PriceOfAsync(admin, contact, item), await app.PriceOfAsync(admin, contact, item, change: InGross)));

        // the discount is taken once from the item's own price, whichever way the document counts
        Assert.Equal((90m, 107.10m), (await app.PriceOfAsync(admin, contact, plain), await app.PriceOfAsync(admin, contact, plain, change: InGross)));

        // a small business states no tax: net and gross are the same
        await app.AsAsync(admin, async sp =>
        {
            var master = await sp.GetRequiredService<Contracts.Companies.ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, master.ToInput() with { SmallBusiness = true }, master.Revision);
        });
        Assert.Equal((95.20m, 95.20m), (await app.PriceOfAsync(admin, contact, item), await app.PriceOfAsync(admin, contact, item, change: InGross)));

        static DocumentInput InGross(DocumentInput input) => input with { PriceMode = PriceMode.Gross };
    }

    [DatabaseFact]
    public async Task Goods_taken_back_have_the_price_they_were_sold_at()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item, plain) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Boxen", 100m), await app.ArticleAsync(admin, "Staender", 50m));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemPriceService>().AddAsync(plain, new ItemPriceInput(10m, 40m)));
        var list = await app.PriceListAsync(admin, "R", l => l with { DiscountPercent = 10m }, (item, 80m));
        await app.PriceAsync(admin, list.Id, item, 70m, 10m);
        await app.ForContactAsync(admin, list.Id, contact);
        foreach (var (what, quantity, price) in new[] { (item, 2m, 80m), (item, 10m, 70m), (plain, 1m, 45m), (plain, 10m, 36m) })
        {
            Assert.Equal((what, quantity, price, price), (what, quantity, await app.PriceOfAsync(admin, contact, what, quantity), await app.PriceOfAsync(admin, contact, what, -quantity)));
        }
    }

    [DatabaseFact]
    public async Task What_the_company_buys_never_asks_a_price_list()
    {
        var admin = await app.WholesaleAsync();
        await app.TurnAsync(admin, ModuleIds.Purchasing, true);
        var item = await app.ArticleAsync(admin, "Trafo", 100m);
        var both = await app.CustomerAsync(admin, c => c with { IsSupplier = true });
        await app.ForContactAsync(admin, (await app.PriceListAsync(admin, "V", l => l with { DiscountPercent = 5m }, (item, 80m))).Id, both);
        var bought = await app.LineOfAsync(admin, both, item, type: PurchasingDocuments.Order);
        Assert.Equal((0m, true), (bought.UnitPrice, bought.PriceMissing));
    }

    [DatabaseFact]
    public async Task An_agreed_price_stays_in_the_next_document_and_a_copy_takes_the_price_of_today()
    {
        var admin = await app.WholesaleAsync();
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Tuner", 100m));
        var list = await app.PriceListAsync(admin, "N", prices: (item, 80m));
        await app.ForContactAsync(admin, list.Id, contact);
        var line = await app.LineOfAsync(admin, contact, item, type: SalesDocuments.Order);
        var typed = await app.LineOfAsync(admin, contact, item, typed: 77m, type: SalesDocuments.Order);
        var input = await app.InputAsync(admin, SalesDocuments.Order, contact, line, typed);
        var order = await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input)), OrderActions.Confirm);
        await app.ListsAsync(admin, async l => await l.SaveLineAsync(list.Id, new PriceListLineInput { Id = (await l.ForItemAsync(item))[0].Id, ItemId = item, Price = 60m }));

        // the stored order and the invoice made of it keep 80 and 77, also when the editor prices the invoice again
        Assert.Equal([80m, 77m], (await app.GetAsync(admin, order.Id)).Lines.Select(l => l.UnitPrice));
        var invoice = await app.PartAsync(admin, order);
        Assert.Equal([80m, 77m], invoice.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.UnitPrice));
        var again = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().RepriceAsync(InvoicingDocuments.Invoice, DocumentInputs.From(invoice), recognise: true));
        Assert.Equal([80m, 77m], again.Lines!.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.UnitPrice));

        // a copy starts as the document was; its prices stay what was written
        var copy = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().CopyAsync(order.Id));
        Assert.Equal([80m, 77m], copy.Lines!.Select(l => l.UnitPrice));

        // an open line follows another quantity and another customer, a typed one never
        var other = await app.CustomerAsync(admin);
        var draft = await app.InputAsync(admin, SalesDocuments.Quote, contact, await app.LineOfAsync(admin, contact, item), await app.LineOfAsync(admin, contact, item, typed: 77m));
        Assert.Equal(60m, draft.Lines![0].UnitPrice);
        var moved = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().RepriceAsync(SalesDocuments.Quote, draft with { ContactId = other }));
        Assert.Equal([100m, 77m], moved.Lines!.Select(l => l.UnitPrice));
    }

    [DatabaseFact]
    public async Task The_till_and_an_invoice_take_the_price_of_the_list_too()
    {
        var admin = await app.WholesaleAsync();
        await app.TurnAsync(admin, ModuleIds.Pos, true);
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Buerste", 119m, mode: PriceMode.Gross));
        await app.ForContactAsync(admin, (await app.PriceListAsync(admin, "K", prices: (item, 50m))).Id, contact);
        Assert.Equal(50m, (await app.LineOfAsync(admin, contact, item, type: InvoicingDocuments.Invoice)).UnitPrice);
        var till = (await app.AsAsync(admin, sp => sp.GetRequiredService<RegisterService>().ListAsync()))[0];
        Assert.Equal(119m, await TotalAsync(null));
        Assert.Equal(59.50m, await TotalAsync(contact));

        async Task<decimal> TotalAsync(Guid? customer) => (await app.AsAsync(admin, sp => sp.GetRequiredService<SaleService>().QuoteAsync(
            new PosSaleInput { RegisterId = till.Id, ContactId = customer, Lines = [new PosSaleLineInput { ItemId = item }] }))).Total;
    }

    [DatabaseFact]
    public async Task A_subscription_keeps_the_price_it_was_agreed_with()
    {
        var admin = await app.WholesaleAsync();
        await app.TurnAsync(admin, ModuleIds.Subscriptions, true);
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Wartung", 100m));
        var list = await app.PriceListAsync(admin, "ABO", prices: (item, 80m));
        await app.ForContactAsync(admin, list.Id, contact);
        var line = await app.LineOfAsync(admin, contact, item, type: InvoicingDocuments.Invoice);
        var made = await app.AsAsync(admin, sp => sp.GetRequiredService<SubscriptionService>().SaveAsync(
            new SubscriptionInput { Name = "Wartung", ContactId = contact, Interval = RecurrenceInterval.Monthly, Start = true, AutoIssue = true, Lines = [line] }, null));
        await app.ListsAsync(admin, l => l.DeleteAsync(list.Id));
        await app.AsAsync(TestActors.System(admin.CompanyId), sp => sp.GetRequiredService<SubscriptionRunner>().RunDueAsync());
        var run = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SubscriptionRunner>().RunsAsync(made.Id)));
        Assert.Equal(80m, (await app.GetAsync(admin, run.DocumentId!.Value)).Lines.Single(l => l.ItemId == item).UnitPrice);
    }

    [DatabaseFact]
    public async Task The_same_line_twice_is_refused_and_a_copy_with_surcharge_rounds_each_price()
    {
        var admin = await app.WholesaleAsync();
        var (a, b) = (await app.ArticleAsync(admin, "A", 1m), await app.ArticleAsync(admin, "B", 1m));
        var list = await app.PriceListAsync(admin, "R", l => l with { DiscountPercent = 5m }, (a, 9.99m), (b, 0.3333m));
        Assert.Equal("price_exists", await CodeAsync(() => app.PriceAsync(admin, list.Id, a, 5m)));
        Assert.Equal("price_exists", await CodeAsync(() => app.PriceAsync(admin, list.Id, a, 5m, 1.0004m)));
        await app.PriceAsync(admin, list.Id, a, 9m, 5m);
        await app.ForContactAsync(admin, list.Id, await app.CustomerAsync(admin));

        var input = new PriceListCopyInput { Id = Guid.CreateVersion7(), Code = "R2", Name = "Neu", Percent = 3.5m };
        var copy = await app.ListsAsync(admin, l => l.CopyAsync(list.Id, input));
        var lines = (await app.ListsAsync(admin, l => l.LinesAsync(copy.Id, new Contracts.Lists.ListRequest()))).Items;
        Assert.Equal([10.34m, 9.32m, 0.345m], lines.Select(l => decimal.Round(l.Price, 4)).OrderDescending().Select(Shown));
        Assert.Equal((5m, 0, 3), (copy.DiscountPercent, copy.Assignments, copy.Lines));

        // sent twice there is one copy
        Assert.Equal("code_exists", await CodeAsync(() => app.ListsAsync(admin, l => l.CopyAsync(list.Id, input))));
        Assert.Equal("invalid_percent", await CodeAsync(() => app.ListsAsync(admin, l => l.CopyAsync(list.Id, input with { Id = null, Code = "R3", Percent = -100.01m }))));

        static decimal Shown(decimal price) => price / 1.000000000000000000000000000000m;
    }

    [DatabaseFact]
    public async Task A_list_refuses_what_makes_no_sense()
    {
        var admin = await app.WholesaleAsync();
        var item = await app.ArticleAsync(admin, "A", 1m);
        var list = await app.PriceListAsync(admin, "F", prices: (item, 1m));
        var contact = await app.CustomerAsync(admin);
        await app.ForContactAsync(admin, list.Id, contact);
        (string Code, Func<PriceListService, Task> Call)[] cases =
        [
            ("required", l => l.SaveAsync(new PriceListInput { Name = "x" })),
            ("required", l => l.SaveAsync(new PriceListInput { Code = "x" })),
            ("code_exists", l => l.SaveAsync(new PriceListInput { Code = "f", Name = "x" })),
            ("invalid_currency", l => l.SaveAsync(new PriceListInput { Code = "x", Name = "x", Currency = "EURO" })),
            ("invalid_period", l => l.SaveAsync(new PriceListInput { Code = "x", Name = "x", ValidFrom = Today, ValidTo = Today.AddDays(-1) })),
            ("invalid_percent", l => l.SaveAsync(new PriceListInput { Code = "x", Name = "x", DiscountPercent = 100.01m })),
            ("discount_currency", l => l.SaveAsync(new PriceListInput { Code = "x", Name = "x", DiscountPercent = 5m, Currency = "USD" })),
            ("list_has_prices", l => l.SaveAsync(InputOf(list) with { Currency = "USD" })),
            ("list_has_prices", l => l.SaveAsync(InputOf(list) with { PriceMode = PriceMode.Gross })),
            ("not_found", l => l.SaveAsync(InputOf(list) with { Id = Guid.NewGuid() })),
            ("invalid_price", l => l.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = item, MinQuantity = 2m, Price = -0.01m })),
            ("invalid_quantity", l => l.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = item, MinQuantity = 0m, Price = 1m })),
            ("unknown_item", l => l.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = Guid.NewGuid(), Price = 1m })),
            ("required", l => l.AssignAsync(list.Id, new PriceListAssignmentInput())),
            ("required", l => l.AssignAsync(list.Id, new PriceListAssignmentInput { ContactId = contact, PriceGroup = "x" })),
            ("assignment_exists", l => l.AssignAsync(list.Id, new PriceListAssignmentInput { ContactId = contact })),
            ("unknown_contact", l => l.AssignAsync(list.Id, new PriceListAssignmentInput { ContactId = Guid.NewGuid() })),
            ("unknown_group", l => l.AssignAsync(list.Id, new PriceListAssignmentInput { PriceGroup = "nobody" })),
            ("invalid_rank", l => l.AssignAsync(list.Id, new PriceListAssignmentInput { ContactId = contact, Rank = 0 })),
        ];
        foreach (var (code, call) in cases)
        {
            Assert.Equal(code, await CodeAsync(() => app.ListsAsync(admin, call)));
        }
    }

    [DatabaseFact]
    public async Task Two_tabs_and_a_request_sent_twice_lose_nothing()
    {
        var admin = await app.WholesaleAsync();
        var item = await app.ArticleAsync(admin, "A", 1m);
        var list = await app.PriceListAsync(admin, "T", prices: (item, 1m));
        var line = (await app.ListsAsync(admin, l => l.ForItemAsync(item)))[0];
        await app.ListsAsync(admin, l => l.SaveAsync(InputOf(list) with { Name = "Erste" }));
        await Assert.ThrowsAsync<BizConflictException>(() => app.ListsAsync(admin, l => l.SaveAsync(InputOf(list) with { Name = "Zweite" })));
        await Assert.ThrowsAsync<BizConflictException>(() => app.ListsAsync(admin, l => l.DeleteAsync(list.Id, list.Revision)));
        var input = new PriceListLineInput { Id = line.Id, ItemId = item, Price = 2m, Revision = line.Revision };
        await app.ListsAsync(admin, l => l.SaveLineAsync(list.Id, input));
        await Assert.ThrowsAsync<BizConflictException>(() => app.ListsAsync(admin, l => l.SaveLineAsync(list.Id, input with { Price = 3m })));
        await Assert.ThrowsAsync<BizConflictException>(() => app.ListsAsync(admin, l => l.RemoveLineAsync(list.Id, line.Id, line.Revision)));

        // removed in another tab: it is not made again
        await app.ListsAsync(admin, l => l.RemoveLineAsync(list.Id, line.Id));
        Assert.Equal("not_found", await CodeAsync(() => app.ListsAsync(admin, l => l.SaveLineAsync(list.Id, input))));

        // the same new price from two tabs at one moment: one of them is told
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CodeAsync(() => app.PriceAsync(admin, list.Id, item, 5m, 3m))));
        Assert.Equal((1, 3), (results.Count(r => r is null), results.Count(r => r == "price_exists")));

        // a line is found through its own list only
        var second = await app.PriceListAsync(admin, "T2");
        var stored = (await app.ListsAsync(admin, l => l.ForItemAsync(item)))[0];
        Assert.Null(await app.ListsAsync(admin, l => l.FindLineAsync(second.Id, stored.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.ListsAsync(admin, l => l.RemoveLineAsync(second.Id, stored.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.ListsAsync(admin, l => l.SaveLineAsync(second.Id, new PriceListLineInput { Id = stored.Id, ItemId = item, Price = 1m }))));
    }

    [DatabaseFact]
    public async Task A_contact_or_item_that_is_gone_leaves_the_lists()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "A", 1m));
        var list = await app.PriceListAsync(admin, "W", prices: (item, 1m));
        await app.ForContactAsync(admin, list.Id, contact);
        await app.LimitAsync(admin, contact, 100m);
        await app.DispatchAsync();
        await app.AsAsync(admin, async sp =>
        {
            await sp.GetRequiredService<ContactService>().DeleteAsync(contact);
            await sp.GetRequiredService<ItemService>().DeleteAsync(item);
        });
        await app.DispatchAsync();
        var left = (await app.ListsAsync(admin, l => l.FindAsync(list.Id)))!;
        Assert.Equal((0, 0), (left.Lines, left.Assignments));
        Assert.Empty((await app.CreditsAsync(admin, c => c.ListAsync(new Contracts.Lists.ListRequest()))).Items);
    }

    internal static PriceListInput InputOf(PriceListDto list) => new()
    {
        Id = list.Id, Code = list.Code, Name = list.Name, Currency = list.Currency, PriceMode = list.PriceMode, ValidFrom = list.ValidFrom, ValidTo = list.ValidTo, IsActive = list.IsActive,
        DiscountPercent = list.DiscountPercent, Notes = list.Notes, Revision = list.Revision,
    };
}
