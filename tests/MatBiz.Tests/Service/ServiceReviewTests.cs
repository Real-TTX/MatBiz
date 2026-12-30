using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Service;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Service.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Pricelists;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Service;

/// <summary>What the review of E-09 found: whose order it is, what a booking says after a correction, which day is billed, and what happens a second time.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceReviewTests(ServiceFactory app)
{
    // ------------------------------------------------------------------------------------------------------------- the customer

    [DatabaseFact]
    public async Task Work_that_was_begun_or_done_stays_with_its_customer()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var (done, begun) = (await app.AssetAsync(admin), await app.AssetAsync(admin));
        var next = await app.CustomerAsync(admin, c => c with { Name = "Nachfolger GmbH" });

        // done, then the installation is sold, then somebody corrects the title
        var order = await app.PlanAsync(admin, done);
        await app.HoursAsync(admin, order, 1m);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet");
        await SellAsync(admin, done, next);
        Assert.Equal(done.ContactId, (await app.ChangeAsync(admin, order, o => o with { Title = "Wartung Halle 2" })).ContactId);
        Assert.Equal(done.ContactId, (await app.ChangeAsync(admin, order, o => o with { ContactId = null })).ContactId);
        Assert.Equal(done.ContactId, (await app.GetAsync(admin, (await app.BillAsync(admin, order)).InvoiceId)).ContactId);

        // in progress it stays too, also when its head is saved
        var running = await app.PlanAsync(admin, begun);
        await app.StatusAsync(admin, running, ServiceOrderStatus.InProgress);
        await SellAsync(admin, begun, next);
        Assert.Equal(begun.ContactId, (await app.NowAsync(admin, running)).ContactId);
        Assert.Equal(begun.ContactId, (await app.ChangeAsync(admin, running, o => o with { Title = "Wartung" })).ContactId);
    }

    [DatabaseFact]
    public async Task A_maintenance_nobody_began_goes_with_its_installation()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var (asset, other) = (await app.AssetAsync(admin), await app.AssetAsync(admin));
        var next = await app.CustomerAsync(admin, c => c with { Name = "Nachfolger GmbH" });
        var order = await app.PlanAsync(admin, asset);
        await SellAsync(admin, asset, next);
        var moved = await app.NowAsync(admin, order);
        Assert.Equal((next, "Nachfolger GmbH"), (moved.ContactId, moved.ContactName));
        Assert.Contains(
            await app.DbAsync(admin, db => db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type == ServiceEvents.Updated).Select(m => m.Payload).ToListAsync()),
            p => p.Contains("Nachfolger", StringComparison.Ordinal));

        // somebody else pays for this one: that was chosen, so it stays
        var payer = await app.CustomerAsync(admin, c => c with { Name = "Vermieter GmbH" });
        var planned = await app.PlanAsync(admin, other);
        Assert.Equal(payer, (await app.ChangeAsync(admin, planned, o => o with { ContactId = payer })).ContactId);
        await SellAsync(admin, other, next);
        Assert.Equal(payer, (await app.NowAsync(admin, planned)).ContactId);

        // moved to another installation, a maintenance has the customer of that one
        await app.StatusAsync(admin, order, ServiceOrderStatus.Cancelled);
        var third = await app.AssetAsync(admin);
        var elsewhere = await app.PlanAsync(admin, asset);
        Assert.Equal(third.ContactId, (await app.ChangeAsync(admin, elsewhere, o => o with { AssetId = third.Id })).ContactId);
    }

    [DatabaseFact]
    public async Task An_installation_is_sold_while_its_maintenance_is_finished()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        for (var round = 0; round < 4; round++)
        {
            var asset = await app.AssetAsync(admin);
            var order = await app.PlanAsync(admin, asset);
            var next = await app.CustomerAsync(admin);
            await Task.WhenAll(
                Task.Run(() => SellAsync(admin, asset, next, checks: false)),
                Task.Run(() => app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet")),
                Task.Run(() => app.HoursAsync(admin, order, 1m)).ContinueWith(_ => { }, TaskScheduler.Default));
            Assert.Equal((next, ServiceOrderStatus.Done), ((await app.NowAsync(admin, asset)).ContactId, (await app.NowAsync(admin, order)).Status));
        }
    }

    // ------------------------------------------------------------------------------------------------------------- a booking that is corrected

    [DatabaseFact]
    public async Task Another_article_brings_its_name_and_its_price()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var (small, big) = (await PumpAsync(admin, "Pumpe A", 120m), await PumpAsync(admin, "Pumpe B", 480m));
        var order = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, order, 1m, null, item: small.Id);

        // the form sends back what stood in it
        var changed = await CorrectAsync(admin, order, i => i with { ItemId = big.Id });
        Assert.Equal(("Pumpe B", 480m, (Guid?)big.Id), (changed.Description, changed.UnitPrice, changed.ItemId));

        // what a person changed with it holds
        changed = await CorrectAsync(admin, order, i => i with { ItemId = small.Id, UnitPrice = 99m, Description = "Pumpe A, Vorf\u00fchrger\u00e4t" });
        Assert.Equal(("Pumpe A, Vorf\u00fchrger\u00e4t", 99m), (changed.Description, changed.UnitPrice));

        // a field that is left out follows as well, and a price of zero is one
        changed = await CorrectAsync(admin, order, i => i with { ItemId = big.Id, UnitPrice = null, Description = null });
        Assert.Equal(("Pumpe B", 480m), (changed.Description, changed.UnitPrice));
        Assert.Equal(0m, (await CorrectAsync(admin, order, i => i with { ItemId = small.Id, UnitPrice = 0m })).UnitPrice);
    }

    [DatabaseFact]
    public async Task A_price_that_depends_on_the_quantity_follows_it()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var foil = await PumpAsync(admin, "Folie", 10m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemPriceService>().AddAsync(foil.Id, new ItemPriceInput(10m, 8m)));
        var order = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, order, 1m, null, item: foil.Id);
        Assert.Equal(8m, (await CorrectAsync(admin, order, i => i with { Quantity = 12m })).UnitPrice);
        Assert.Equal(10m, (await CorrectAsync(admin, order, i => i with { Quantity = 2m })).UnitPrice);

        // a price somebody made stays, whatever the quantity
        await CorrectAsync(admin, order, i => i with { UnitPrice = 9.50m });
        Assert.Equal(9.50m, (await CorrectAsync(admin, order, i => i with { Quantity = 12m })).UnitPrice);
    }

    [DatabaseFact]
    public async Task Hours_of_nobody_stay_so_when_they_are_corrected()
    {
        var (company, _) = await app.ServiceCompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin);
        await app.HoursAsync(admin, order, 1m);
        Assert.Null(Assert.Single((await app.NowAsync(admin, order)).Items).PersonId);
        var member = await MemberAsync(company);
        Assert.Null((await CorrectAsync(TestActors.Admin(company) with { PersonId = member }, order, i => i with { Description = "Probelauf" })).PersonId);
    }

    // ------------------------------------------------------------------------------------------------------------- used goods

    [DatabaseFact]
    public async Task Used_goods_under_the_margin_scheme_are_refused()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.SwitchAsync(company, ModuleIds.Used, true);
        var (margin, normal) = (await UsedAsync("Verst\u00e4rker", true), await UsedAsync("Boxen", false));
        var order = await app.OrderAsync(admin);
        Assert.Equal("used_item", await CodeAsync(() => app.MaterialAsync(admin, order, 1m, null, item: margin)));
        Assert.Empty((await app.NowAsync(admin, order)).Items);
        Assert.Equal(1000m, Assert.Single((await app.MaterialAsync(admin, order, 1m, null, item: normal)).Items).UnitPrice);

        // marked after it was booked: no invoice at the net price either
        await MarkAsync(normal, true);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Aufgebaut");
        Assert.Equal("used_item", await CodeAsync(() => app.BillAsync(admin, order)));
        Assert.Equal((0, ServiceOrderStatus.Done), (await app.InvoiceCountAsync(admin), (await app.NowAsync(admin, order)).Status));

        // without the module nothing knows of it, and the article is billed as any other
        await app.SwitchAsync(company, ModuleIds.Used, false);
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, order)).InvoiceId);
        Assert.Equal((1000m, 1190m), (invoice.Totals.Net, invoice.Totals.Gross));

        async Task<Guid> UsedAsync(string name, bool isMargin)
        {
            var item = await app.AsAsync(admin, async sp =>
                (await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = 1190m, PriceMode = Domain.PriceMode.Gross, TracksStock = false })).Id);
            await MarkAsync(item, isMargin);
            return item;
        }

        Task MarkAsync(Guid item, bool isMargin) => app.AsAsync(admin, sp =>
            sp.GetRequiredService<UsedItemService>().SaveAsync(item, new UsedItemInput { Condition = "gebraucht", IsUnique = true, MarginScheme = isMargin }));
    }

    // ------------------------------------------------------------------------------------------------------------- the day

    [DatabaseFact]
    public async Task The_day_of_supply_is_the_day_of_the_work()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        Assert.Equal(Today, (await app.NowAsync(admin, order)).SuggestedDoneDate);
        await BookAsync(Today.AddDays(-20));
        await BookAsync(Today.AddDays(-16));
        Assert.Equal(Today.AddDays(-16), (await app.NowAsync(admin, order)).SuggestedDoneDate);
        Assert.Equal("day", await CodeAsync(() => FinishAsync(Today.AddDays(1))));
        Assert.Equal("day", await CodeAsync(() => FinishAsync(new DateOnly(1999, 12, 31))));

        // nobody names a day: the last one worked
        var done = await FinishAsync(null);
        Assert.Equal((Today.AddDays(-16), null), (done.DoneDate, done.SuggestedDoneDate));
        var billed = await app.BillAsync(admin, order);
        Assert.Equal(Today.AddDays(-16), (await app.GetAsync(admin, billed.InvoiceId)).SupplyDate);

        // two months later the quantity is corrected: the day stays
        await app.DeleteDraftAsync(admin, billed.InvoiceId);
        await app.DispatchAsync();
        app.GoTo(Today.AddMonths(2));
        Assert.Equal(Today.AddDays(-16), (await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress)).SuggestedDoneDate);
        Assert.Equal(Today.AddDays(-16), (await FinishAsync(null)).DoneDate);

        // named by a person it wins, and is suggested from then on
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        using (var client = app.ClientAs(admin))
        using (var named = await client.PostJsonAsync($"/api/apps/v1/service/orders/{order.Id}/status", new { status = "Done", doneDate = "2026-06-12" }))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, named.StatusCode);
        }

        Assert.Equal(Today.AddDays(-3), (await app.NowAsync(admin, order)).DoneDate);
        Assert.Equal(Today.AddDays(-3), (await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress)).SuggestedDoneDate);

        // work that is booked ahead was not done yet
        var ahead = await app.OrderAsync(admin);
        await app.OrdersAsync(admin, o => o.AddItemAsync(ahead.Id, new ServiceOrderItemInput { Kind = ServiceItemKind.Labor, Quantity = 1m, WorkDate = Today.AddMonths(2).AddDays(3) }));
        Assert.Equal(Today.AddMonths(2), (await app.NowAsync(admin, ahead)).SuggestedDoneDate);

        Task<ServiceOrderDto> BookAsync(DateOnly day) =>
            app.OrdersAsync(admin, o => o.AddItemAsync(order.Id, new ServiceOrderItemInput { Kind = ServiceItemKind.Labor, Quantity = 1m, UnitPrice = 80m, WorkDate = day }));
        Task<ServiceOrderDto> FinishAsync(DateOnly? day) => app.OrdersAsync(admin, o => o.SetStatusAsync(order.Id, ServiceOrderStatus.Done, "Fertig", doneDate: day));
    }

    [DatabaseFact]
    public async Task A_maintenance_counts_from_the_day_it_was_done()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var order = await app.PlanAsync(admin, asset);
        await app.OrdersAsync(admin, o => o.SetStatusAsync(order.Id, ServiceOrderStatus.Done, "Gewartet", doneDate: Today.AddDays(-10)));
        var now = await app.NowAsync(admin, asset);
        Assert.Equal((Today.AddDays(-10), Today.AddDays(-10).AddMonths(6)), (now.LastMaintenance, now.NextMaintenance));
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        Assert.Equal((null, asset.NextMaintenance), ((await app.NowAsync(admin, asset)).LastMaintenance, (await app.NowAsync(admin, asset)).NextMaintenance));
    }

    [DatabaseFact]
    public async Task What_a_second_person_wrote_is_not_lost_without_a_word()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        await FinishAsync("Filter getauscht", order.Revision);
        await FinishAsync("Filter getauscht", order.Revision);
        await FinishAsync(null, order.Revision);
        await Assert.ThrowsAsync<BizConflictException>(() => FinishAsync("Lager defekt", order.Revision));
        Assert.Equal("order_done", await CodeAsync(() => FinishAsync("Lager defekt", null)));
        Assert.Equal("order_done", await CodeAsync(() => app.OrdersAsync(admin, o => o.SetStatusAsync(order.Id, ServiceOrderStatus.Done, doneDate: Today.AddDays(-1)))));
        Assert.Equal("Filter getauscht", (await app.NowAsync(admin, order)).Resolution);

        Task<ServiceOrderDto> FinishAsync(string? text, long? revision) => app.OrdersAsync(admin, o => o.SetStatusAsync(order.Id, ServiceOrderStatus.Done, text, revision));
    }

    // ------------------------------------------------------------------------------------------------------------- the invoice

    [DatabaseFact]
    public async Task A_copy_of_the_cancelled_invoice_is_asked_about()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var billed = await app.BillAsync(admin, order);
        await app.IssueAsync(admin, await app.GetAsync(admin, billed.InvoiceId));
        await app.CancelAsync(admin, billed.InvoiceId);
        await app.DispatchAsync();

        // written anew by hand: the order knows nothing of it
        var copy = await app.AsAsync(admin, async sp =>
            await sp.GetRequiredService<Kernel.Documents.IDocuments>().CreateAsync(InvoicingDocuments.Invoice, await sp.GetRequiredService<IDocumentEditor>().CopyAsync(billed.InvoiceId)));
        Assert.Equal("invoice_exists", await CodeAsync(() => app.BillAsync(admin, order)));
        copy = await app.IssueAsync(admin, copy);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.BillAsync(admin, order));
        Assert.Equal(("invoice_exists", copy.Number), (refused.Code, refused.Args.Single()));
        Assert.Equal(ServiceOrderStatus.Done, (await app.NowAsync(admin, order)).Status);

        // over the interface the same, with a code of its own
        using var client = app.ClientAs(admin);
        using (var api = await client.PostJsonAsync($"/api/apps/v1/service/orders/{order.Id}/bill", new { }))
        {
            Assert.Equal((System.Net.HttpStatusCode.UnprocessableEntity, true), (api.StatusCode, (await api.Content.ReadAsStringAsync()).Contains("invoice_exists", StringComparison.Ordinal)));
        }

        // the page asks, and yes means yes
        var details = $"/service/Orders/Details?id={order.Id}";
        Assert.Contains($"schon die Rechnung {copy.Number}", await client.AssertPageAsync(details), StringComparison.Ordinal);
        using (var plain = await client.PostFormAsync(details, new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Again"] = "false" }, details + "&handler=Bill"))
        {
            Assert.Equal(details, plain.Headers.Location!.ToString());
        }

        using (var yes = await client.PostFormAsync(details, new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Again"] = "true" }, details + "&handler=Bill"))
        {
            Assert.StartsWith("/Open/invoicing.invoice/", yes.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        // an order nobody billed by hand is not asked about
        var other = await app.DoneAsync(admin);
        Assert.DoesNotContain("name=\"Again\"", await client.AssertPageAsync($"/service/Orders/Details?id={other.Id}"), StringComparison.Ordinal);
        Assert.False((await app.BillAsync(admin, other)).Existing);
    }

    [DatabaseFact]
    public async Task The_order_says_when_its_invoice_has_another_amount()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        await app.HoursAsync(admin, order, 2.5m);
        await app.HoursAsync(admin, order, 2m, text: "Probelauf");
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        var billed = await app.BillAsync(admin, order);
        Assert.Equal((360m, 360m, "EUR"), (billed.Order.Amount, billed.Order.InvoiceAmount, billed.Order.InvoiceCurrency));
        using var client = app.ClientAs(admin);
        var details = $"/service/Orders/Details?id={order.Id}";
        Assert.DoesNotContain("data-invoice-amount", await client.AssertPageAsync(details), StringComparison.Ordinal);

        // a line is taken out of the draft
        var draft = await app.GetAsync(admin, billed.InvoiceId);
        await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Lines = [.. DocumentInputs.From(draft).Lines.Take(1)] }, draft.Revision));
        var now = await app.NowAsync(admin, order);
        Assert.Equal((360m, 200m), (now.Amount, now.InvoiceAmount));
        Assert.Contains("data-invoice-amount", await client.AssertPageAsync(details), StringComparison.Ordinal);
        Assert.Null((await app.NowAsync(TestActors.Person(company, MatBiz.Service.ServiceModule.Read), order)).InvoiceAmount);
    }

    [DatabaseFact]
    public async Task The_draft_has_the_standard_texts_of_the_company()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.SetAsync(company, ("invoicing.priceMode", "Gross"), ("invoicing.introduction", "Vielen Dank."), ("invoicing.terms", "Bitte Nummer angeben."));
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, await app.DoneAsync(admin))).InvoiceId);
        Assert.Equal(("Vielen Dank.", "Bitte Nummer angeben."), (invoice.IntroText, invoice.ClosingText));

        // the prices of an order are net, whatever the editor starts with
        Assert.Equal((Domain.PriceMode.Net, 200m), (invoice.PriceMode, invoice.Totals.Net));
    }

    // ------------------------------------------------------------------------------------------------------------- the stock, off for a while

    [DatabaseFact]
    public async Task Goods_are_let_go_of_when_the_order_ended_without_the_stock()
    {
        var (company, admin) = await app.ServiceCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 20m);
        var orders = new List<ServiceOrderDto>();
        for (var i = 0; i < 4; i++)
        {
            orders.Add(await app.OrderAsync(admin));
            await app.MaterialAsync(admin, orders[i], 2m, null, item: goods.Id);
        }

        Assert.Equal((20m, 8m), await app.LevelAsync(admin, goods));
        await app.SwitchAsync(company, ModuleIds.Stock, false);
        await app.StatusAsync(admin, orders[0], ServiceOrderStatus.Cancelled);
        await app.StatusAsync(admin, orders[1], ServiceOrderStatus.Done, "Fertig");
        foreach (var order in orders[2..])
        {
            var item = Assert.Single((await app.NowAsync(admin, order)).Items);
            await app.OrdersAsync(admin, o => o.RemoveItemAsync(order.Id, item.Id));
        }

        await app.OrdersAsync(admin, async o =>
        {
            await o.DeleteAsync(orders[3].Id);
            return 0;
        });
        await app.DispatchAsync();
        await app.SwitchAsync(company, ModuleIds.Stock, true);
        await app.DispatchAsync();
        Assert.Equal((20m, 0m), await app.LevelAsync(admin, goods));
        Assert.Empty(await app.MovementsAsync(admin, goods));
    }

    [DatabaseFact]
    public async Task Goods_that_had_left_leave_again_after_the_order_was_reopened_without_the_stock()
    {
        var (company, admin) = await app.ServiceCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 10m);
        var order = await app.OrderAsync(admin);
        await app.MaterialAsync(admin, order, 3m, null, item: goods.Id);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        Assert.Equal((7m, 0m), await app.LevelAsync(admin, goods));
        await app.SwitchAsync(company, ModuleIds.Stock, false);
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        await app.HoursAsync(admin, order, 1m);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Jetzt fertig");
        await app.DispatchAsync();
        await app.SwitchAsync(company, ModuleIds.Stock, true);
        await app.DispatchAsync();
        await app.JobAsync(company);
        Assert.Equal((7m, 0m), await app.LevelAsync(admin, goods));
    }

    [DatabaseFact]
    public async Task The_price_list_of_the_customer_counts_on_its_order_as_on_an_invoice()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.SwitchAsync(company, ModuleIds.Pricelists, true);
        var article = await app.ArticleAsync(admin, "Filter", 20m);
        var order = await app.OrderAsync(admin);
        Assert.Equal(20m, Assert.Single((await app.MaterialAsync(admin, order, 1m, null, item: article)).Items).UnitPrice);

        var list = await app.PriceListAsync(admin, "W1", null, (article, 15m));
        await app.PriceAsync(admin, list.Id, article, 12.5m, 10m);
        await app.ForContactAsync(admin, list.Id, (await app.NowAsync(admin, order)).ContactId!.Value);
        var items = (await app.MaterialAsync(admin, order, 2m, null, item: article)).Items;
        Assert.Contains(items, i => i is { Quantity: 2m, UnitPrice: 15m });
        items = (await app.MaterialAsync(admin, order, 10m, null, item: article)).Items;
        Assert.Contains(items, i => i is { Quantity: 10m, UnitPrice: 12.5m });

        // who books work needs no right to write invoices, and a typed price stays
        var worker = TestActors.Person(company, MatBiz.Service.ServiceModule.Read, MatBiz.Service.ServiceModule.Write);
        Assert.Equal(15m, await app.OrdersAsync(worker, o => o.PriceAsync(order.Id, article, 3m)));
        items = (await app.MaterialAsync(admin, order, 4m, 9m, item: article)).Items;
        Assert.Contains(items, i => i is { Quantity: 4m, UnitPrice: 9m });
    }

    // ------------------------------------------------------------------------------------------------------------- maintenance

    [DatabaseFact]
    public async Task The_next_maintenance_is_planned_after_an_order_was_done_twice()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.ConfigureAsync(company, (MatBiz.Service.ServiceModule.AutoPlanKey, "true"), (MatBiz.Service.ServiceModule.DueDaysKey, "100"));
        var asset = await app.AssetAsync(admin, a => a with { InstalledOn = Today.AddMonths(-4), IntervalMonths = 3 });
        var order = await app.PlanAsync(admin, asset);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet");
        await app.JobAsync(company);
        var next = (await app.NowAsync(admin, asset)).OpenMaintenanceId!.Value;

        // material was forgotten: the new one is given up, the old one is done once more on the same day
        await app.OrdersAsync(admin, o => o.SetStatusAsync(next, ServiceOrderStatus.Cancelled));
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet");
        await app.JobAsync(company);
        var planned = await app.NowAsync(admin, asset);
        Assert.Equal(Today.AddMonths(3), planned.NextMaintenance);
        Assert.NotNull(planned.OpenMaintenanceId);
    }

    [DatabaseFact]
    public async Task The_next_maintenance_is_planned_after_one_was_done_for_the_day_of_the_last()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.ConfigureAsync(company, (MatBiz.Service.ServiceModule.AutoPlanKey, "true"), (MatBiz.Service.ServiceModule.DueDaysKey, "100"));
        var asset = await app.AssetAsync(admin, a => a with { InstalledOn = Today.AddMonths(-8), IntervalMonths = 3, LastMaintenance = Today.AddDays(-10) });
        await app.JobAsync(company);
        var planned = (await app.NowAsync(admin, asset)).OpenMaintenanceId!.Value;

        // it was the one of that day, entered late
        await app.OrdersAsync(admin, o => o.SetStatusAsync(planned, ServiceOrderStatus.Done, "Gewartet", doneDate: Today.AddDays(-10)));
        await PlannedOnceAsync(company, admin, asset, Today.AddDays(-10).AddMonths(3));
    }

    [DatabaseFact]
    public async Task The_next_maintenance_is_planned_after_an_older_one_was_corrected()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        await app.ConfigureAsync(company, (MatBiz.Service.ServiceModule.DueDaysKey, "100"));
        var asset = await app.AssetAsync(admin, a => a with { InstalledOn = Today.AddMonths(-8), IntervalMonths = 3 });
        var older = await app.PlanAsync(admin, asset);
        await app.OrdersAsync(admin, o => o.SetStatusAsync(older.Id, ServiceOrderStatus.Done, "Gewartet", doneDate: Today.AddDays(-20)));
        var newer = await app.PlanAsync(admin, asset);
        await app.OrdersAsync(admin, o => o.SetStatusAsync(newer.Id, ServiceOrderStatus.Done, "Gewartet", doneDate: Today.AddDays(-2)));

        // a filter was forgotten on the older one
        await app.StatusAsync(admin, older, ServiceOrderStatus.InProgress);
        await app.StatusAsync(admin, older, ServiceOrderStatus.Done);
        Assert.Equal(Today.AddDays(-20), (await app.NowAsync(admin, older)).DoneDate);
        await app.ConfigureAsync(company, (MatBiz.Service.ServiceModule.AutoPlanKey, "true"), (MatBiz.Service.ServiceModule.DueDaysKey, "100"));
        await PlannedOnceAsync(company, admin, asset, Today.AddDays(-2).AddMonths(3));
    }

    /// <summary>The job plans the maintenance of <paramref name="day"/> exactly once, however often it runs, and not again when somebody gives it up.</summary>
    private async Task PlannedOnceAsync(long company, BizActor admin, AssetDto asset, DateOnly day)
    {
        var before = await CountAsync();
        await Task.WhenAll(app.JobAsync(company), app.JobAsync(company));
        await app.JobAsync(company);
        var now = await app.NowAsync(admin, asset);
        Assert.Equal((day, before + 1), (now.NextMaintenance, await CountAsync()));
        await app.OrdersAsync(admin, o => o.SetStatusAsync(now.OpenMaintenanceId!.Value, ServiceOrderStatus.Cancelled));
        await app.JobAsync(company);
        Assert.Equal(before + 1, await CountAsync());

        Task<int> CountAsync() => app.DbAsync(admin, db => db.ServiceOrder.AsNoTracking().CountAsync());
    }

    [DatabaseFact]
    public async Task A_day_chosen_by_hand_stays_when_the_day_of_installation_is_filled_in()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var chosen = Today.AddDays(40);
        var asset = await app.AssetAsync(admin, a => a with { InstalledOn = null, IntervalMonths = 12, NextMaintenance = chosen });
        Assert.Equal(chosen, (await ChangeAssetAsync(admin, asset, a => a with { InstalledOn = Today.AddMonths(-5) })).NextMaintenance);
        Assert.Equal(chosen, (await ChangeAssetAsync(admin, asset, a => a with { InstalledOn = Today.AddMonths(-7) })).NextMaintenance);
        Assert.Equal(Today.AddMonths(-1), (await ChangeAssetAsync(admin, asset, a => a with { IntervalMonths = 6 })).NextMaintenance);
    }

    [DatabaseFact]
    public async Task Work_after_an_order_was_taken_up_again_moves_its_day()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        await BookAsync(ServiceItemKind.Labor, Today.AddDays(-12));
        Assert.Equal(Today.AddDays(-12), (await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig")).DoneDate);
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        await CorrectAsync(admin, order, i => i with { Quantity = 2m });
        Assert.Equal(Today.AddDays(-12), (await app.NowAsync(admin, order)).SuggestedDoneDate);
        await BookAsync(ServiceItemKind.Labor, Today.AddDays(-2));
        Assert.Equal(Today.AddDays(-2), (await app.NowAsync(admin, order)).SuggestedDoneDate);

        // put aside long before the appointment: that was no work
        order = await app.OrderAsync(admin, o => o with { ScheduledDate = Today.AddDays(-1) });
        await BookAsync(ServiceItemKind.Material, Today.AddDays(-30));
        Assert.Equal(Today, (await app.NowAsync(admin, order)).SuggestedDoneDate);

        Task<ServiceOrderDto> BookAsync(ServiceItemKind kind, DateOnly day) =>
            app.OrdersAsync(admin, o => o.AddItemAsync(order.Id, new ServiceOrderItemInput { Kind = kind, Quantity = 1m, UnitPrice = 80m, WorkDate = day, Description = "Dichtung" }));
    }

    [DatabaseFact]
    public async Task Another_day_of_installation_moves_the_next_maintenance()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin, a => a with { InstalledOn = Today, IntervalMonths = 12 });
        Assert.Equal(Today.AddMonths(12), asset.NextMaintenance);
        var moved = await SaveAsync(a => a with { InstalledOn = Today.AddMonths(-5) });
        Assert.Equal(Today.AddMonths(7), moved.NextMaintenance);

        // a day a person changed wins, and once there was a maintenance the installation counts no more
        Assert.Equal(Today.AddDays(9), (await SaveAsync(a => a with { InstalledOn = Today.AddMonths(-6), NextMaintenance = Today.AddDays(9) })).NextMaintenance);
        await SaveAsync(a => a with { LastMaintenance = Today.AddMonths(-1) });
        Assert.Equal(Today.AddMonths(11), (await SaveAsync(a => a with { InstalledOn = Today.AddMonths(-8) })).NextMaintenance);

        Task<AssetDto> SaveAsync(Func<AssetInput, AssetInput> change) => ChangeAssetAsync(admin, asset, change);
    }

    // ------------------------------------------------------------------------------------------------------------- the pages

    [DatabaseFact]
    public async Task The_pages_say_what_happened()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        using var client = app.ClientAs(admin);
        var member = await MemberAsync(company);
        var order = await app.OrderAsync(admin);

        // the sheet of a colleague: day and person stay for the next row, and nobody is no choice
        var hours = $"/service/Orders/Item?id={order.Id}&kind=Labor";
        var key = Guid.CreateVersion7().ToString();
        var row = new Dictionary<string, string>
        {
            ["Id"] = order.Id.ToString(), ["Kind"] = "Labor", ["Key"] = key, ["WorkDate"] = "2026-06-03", ["Quantity"] = "2", ["UnitPrice"] = "80", ["Worker"] = member.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var next = await PostAsync(hours, new(row) { ["next"] = "true" });
        Assert.Equal($"{hours}&day=2026-06-03&person={member}", next);
        var form = await client.AssertPageAsync(next);
        Assert.Contains($"name=\"Worker\" value=\"{member}\"", form, StringComparison.Ordinal);
        Assert.DoesNotContain("Niemand", form, StringComparison.Ordinal);

        // sent again with other hours after the answer got lost
        var there = await PostAsync(hours, new(row) { ["Quantity"] = "3", ["next"] = "true" });
        var booked = Assert.Single((await app.NowAsync(admin, order)).Items);
        Assert.Equal((2m, $"/service/Orders/Item?id={order.Id}&item={booked.Id}"), (booked.Quantity, there));
        Assert.Contains("Gebucht sind schon 2", await client.TextAsync(there), StringComparison.Ordinal);
        Assert.Equal(next, await PostAsync(hours, new(row) { ["next"] = "true" }));

        // done asks for the day; a second text is not lost
        var complete = $"/service/Orders/Complete?id={order.Id}";
        Assert.Contains("2026-06-03", await client.AssertPageAsync(complete), StringComparison.Ordinal);
        await ShownAsync(complete, new() { ["Id"] = order.Id.ToString(), ["Resolution"] = "Fertig", ["DoneDate"] = "2026-06-16" }, "W\u00e4hle einen Tag bis heute.");
        await PostAsync(complete, new() { ["Id"] = order.Id.ToString(), ["Resolution"] = "Fertig", ["DoneDate"] = "2026-06-04" });
        Assert.Equal(new DateOnly(2026, 6, 4), (await app.NowAsync(admin, order)).DoneDate);
        using (var second = await client.PostFormAsync($"/service/Orders/Complete?id={(await app.OrderAsync(admin)).Id}", new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Resolution"] = "Lager defekt" }, complete))
        {
            var html = System.Net.WebUtility.HtmlDecode(await second.Content.ReadAsStringAsync());
            Assert.Contains("Der Auftrag ist schon erledigt.", html, StringComparison.Ordinal);
            Assert.Contains("Lager defekt", html, StringComparison.Ordinal);
        }

        // an installation that is sold names the work that stays
        var asset = await app.AssetAsync(admin);
        var running = await app.PlanAsync(admin, asset);
        await app.StatusAsync(admin, running, ServiceOrderStatus.InProgress);
        var buyer = await app.CustomerAsync(admin, c => c with { Name = "Nachfolger GmbH" });
        var edit = $"/service/Assets/Edit?id={asset.Id}";
        var details = await PostAsync(edit, new()
        {
            ["Id"] = asset.Id.ToString(), ["Name"] = asset.Name, ["ContactId"] = buyer.ToString(), ["InstalledOn"] = "2025-11-15", ["IntervalMonths"] = "6", ["IsActive"] = "true",
        });
        Assert.Contains($"Die offene Wartung {running.Number} bleibt bei {asset.ContactName}.", await client.TextAsync(details), StringComparison.Ordinal);

        async Task<string> PostAsync(string page, Dictionary<string, string> fields)
        {
            using var response = await client.PostFormAsync(page, fields);
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.Redirect, page + ": " + System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
            return response.Headers.Location!.ToString();
        }

        async Task ShownAsync(string page, Dictionary<string, string> fields, string text)
        {
            using var response = await client.PostFormAsync(page, fields);
            Assert.Contains(text, System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- what the tests share

    /// <summary>A person of the company; the first accounts of a database have the ids of the actors of the tests.</summary>
    private async Task<long> MemberAsync(long company)
    {
        while (true)
        {
            if ((await app.CreatePersonAsync(company, "staff")).PersonId is > TestActors.PersonId and var person)
            {
                return person;
            }
        }
    }

    private Task<ItemDto> PumpAsync(BizActor actor, string name, decimal price) => app.AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = price }));

    /// <summary>Changes the only item of an order the way the form does: everything that stood there is sent back.</summary>
    private async Task<ServiceOrderItemDto> CorrectAsync(BizActor actor, ServiceOrderDto order, Func<ServiceOrderItemInput, ServiceOrderItemInput> change)
    {
        var item = Assert.Single((await app.NowAsync(actor, order)).Items);
        var input = new ServiceOrderItemInput
        {
            Revision = item.Revision, Kind = item.Kind, WorkDate = item.WorkDate, Description = item.Description, Quantity = item.Quantity, UnitPrice = item.UnitPrice, ItemId = item.ItemId, PersonId = item.PersonId,
        };
        return Assert.Single((await app.OrdersAsync(actor, o => o.ChangeItemAsync(order.Id, item.Id, change(input)))).Items);
    }

    private async Task SellAsync(BizActor actor, AssetDto asset, Guid buyer, bool checks = true) =>
        await ChangeAssetAsync(actor, asset, a => a with { ContactId = buyer, Revision = checks ? a.Revision : null });

    private async Task<AssetDto> ChangeAssetAsync(BizActor actor, AssetDto asset, Func<AssetInput, AssetInput> change)
    {
        var a = await app.NowAsync(actor, asset);
        var input = new AssetInput
        {
            Revision = a.Revision, Name = a.Name, SerialNumber = a.SerialNumber, ContactId = a.ContactId, Location = a.Location, InstalledOn = a.InstalledOn, IntervalMonths = a.IntervalMonths,
            LastMaintenance = a.LastMaintenance, NextMaintenance = a.NextMaintenance, IsActive = a.IsActive, Notes = a.Notes,
        };
        return await app.AssetsAsync(actor, s => s.SaveAsync(change(input), asset.Id));
    }
}
