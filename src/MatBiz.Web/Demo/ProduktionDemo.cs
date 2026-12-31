using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Production.Business;
using MatBiz.Sales.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// The sample company of the industry "Produktion" (B-04): „Regalwerk Süd GmbH" in Augsburg makes a heavy duty shelf from three parts. A customer waits for twenty: ten were finished today, two lay there, eight more are
/// overdue, because the screw sets have run low and their delivery is a day late.
/// </summary>
public sealed class ProduktionDemo(CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes) : IDemoData
{
    /// <summary>The industry.</summary>
    public const string Edition = "produktion";

    /// <summary>The key the company is remembered under.</summary>
    public const string CompanyKey = "company.regalwerk";

    /// <summary>The name of the company.</summary>
    public const string CompanyName = "Regalwerk S\u00fcd GmbH";

    /// <summary>What it makes.</summary>
    public const string Shelf = "Schwerlastregal SR-200";

    /// <summary>The part that has run low.</summary>
    public const string Screws = "Schraubenset M8";

    private const string Upright = "Regalst\u00e4nder 2000 mm";
    private const string Board = "Fachboden 1000 mm";
    private const string Assembly = "Montage vor Ort";

    /// <summary>The day the stock was counted: after the last invoice, before the first production order.</summary>
    private const int Counted = 6;

    public int Order => 970;

    public string Key => "editions.produktion";

    public Task SeedAsync(DemoContext context, CancellationToken ct) => IndustryDemo.SeedAsync(
        companies, creation, scopes, context, CompanyKey, Edition,
        new CompanyInput
        {
            Name = CompanyName,
            Street = "Werkstra\u00dfe 14",
            PostalCode = "86159",
            City = "Augsburg",
            Email = "info@regalwerk-sued.example",
            Website = "https://regalwerk-sued.example",
            Phone = "+49 821 5550 340",
            Manager = "Gesch\u00e4ftsf\u00fchrung: Martin Hiller",
            TaxNumber = "103/123/45678",
            VatId = "DE305719267",
            Register = "Amtsgericht Augsburg, HRB 91422",
        },
        (services, demo) => FillAsync(services, demo, context.Today, ct),
        ct);

    private static async Task FillAsync(IServiceProvider services, IndustryDemo demo, DateOnly today, CancellationToken ct)
    {
        await demo.BankAccountAsync("Stadtsparkasse Augsburg", "DE60720500000251884730", "AUGSDE77XXX");
        var logistics = await demo.ContactAsync(new ContactInput
        {
            Name = "Falkner Logistik GmbH", Street = "G\u00fcterstra\u00dfe 9", PostalCode = "89077", City = "Ulm", Email = "einkauf@falkner-logistik.example",
        });
        var market = await demo.ContactAsync(new ContactInput
        {
            Name = "Baumarkt Lindner KG", Street = "Ulmer Stra\u00dfe 210", PostalCode = "86156", City = "Augsburg", Email = "buchhaltung@baumarkt-lindner.example",
        });
        var archive = await demo.ContactAsync(new ContactInput
        {
            Name = "Aktenlager Donau GmbH", Street = "Hafenring 3", PostalCode = "93055", City = "Regensburg", Email = "rechnung@aktenlager-donau.example",
        });
        var steel = await demo.ContactAsync(new ContactInput
        {
            Name = "Stahlhandel Lech GmbH", IsSupplier = true, Street = "Lechuferstra\u00dfe 71", PostalCode = "86153", City = "Augsburg", Email = "verkauf@stahlhandel-lech.example",
        });
        var fixings = await demo.ContactAsync(new ContactInput
        {
            Name = "Schrauben Riedl e. K.", IsSupplier = true, Street = "Am Gewerbepark 5", PostalCode = "86316", City = "Friedberg", Email = "versand@schrauben-riedl.example",
        });

        var shelf = await demo.ItemAsync(Goods(Shelf, "stueck", 289m, null, "RS-SR200-00", "C", "stahl"));
        var upright = await demo.ItemAsync(Goods(Upright, "stueck", 39m, 24.50m, "RS-ST2000", "B", "stahl"));
        var board = await demo.ItemAsync(Goods(Board, "stueck", 21m, 11.80m, "RS-FB1000", "A", "stahl"));
        var screws = await demo.ItemAsync(Goods(Screws, "satz", 5.90m, 2.40m, "RS-M8-SET", "A", "edelstahl"));
        var assembly = await demo.ItemAsync(new ItemInput { Kind = ItemKind.Service, Name = Assembly, Unit = "stunde", SalesPrice = 62m });

        // the oldest first, as the numbers count
        if (await demo.HasNoneAsync(InvoicingDocuments.Invoice))
        {
            await demo.InvoiceAsync(logistics, 78, "Regale Halle 1", [(shelf.Id, 14m), (assembly.Id, 9m)], paidDaysAgo: 66);
            await demo.InvoiceAsync(archive, 47, "Regale Archivraum", [(shelf.Id, 18m), (assembly.Id, 12m)], paidDaysAgo: 35);
            await demo.InvoiceAsync(market, 25, "Regale f\u00fcr den Verkauf", [(shelf.Id, 12m)], paidDaysAgo: 12);
            await demo.InvoiceAsync(archive, 16, "Zus\u00e4tzliche Fachb\u00f6den", [(board.Id, 40m), (screws.Id, 10m)]);
            await demo.InvoiceAsync(logistics, 8, "Regale Halle 2", [(shelf.Id, 10m), (assembly.Id, 6m)]);
        }

        if (shelf.IsNew)
        {
            await demo.CountedAsync(shelf.Id, 2m, 159.40m, Counted);
            await demo.CountedAsync(upright.Id, 96m, 24.50m, Counted);
            await demo.CountedAsync(board.Id, 120m, 11.80m, Counted);
            await demo.CountedAsync(screws.Id, 14m, 2.40m, Counted);
            await demo.ReorderAsync(shelf.Id, 2m, 10m);
            await demo.ReorderAsync(upright.Id, 40m, 100m);
            await demo.ReorderAsync(board.Id, 50m, 150m);
            await demo.ReorderAsync(screws.Id, 10m, 50m);
            await demo.ConditionAsync(steel, upright.Id, "LE-2000-S", 24.50m, 7);
            await demo.ConditionAsync(steel, board.Id, "LE-FB-10", 11.80m, 7);
            await demo.ConditionAsync(fixings, screws.Id, "M8-24T", 2.40m, 4);
        }

        // twenty shelves are ordered: twelve lie there, the eight overdue ones are missing, and the screw sets they need
        if (await demo.HasNoneAsync(SalesDocuments.Order))
        {
            var order = await demo.WriteAsync(SalesDocuments.Order, services.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order), market, today.AddDays(-10), "Regale f\u00fcr den Verkauf", [(shelf.Id, 20m)]);
            await services.GetRequiredService<IDocuments>().TransitionAsync(order.Id, OrderActions.Confirm, order.Revision, ct: ct);
        }

        if (await demo.HasNoneAsync(PurchasingDocuments.Order))
        {
            await demo.PlaceAsync(fixings, 5, -1, "Schraubensets", (screws.Id, 50m));
        }

        await ProduceAsync(services, today, shelf.Id, upright.Id, board.Id, screws.Id, ct);
    }

    private static async Task ProduceAsync(IServiceProvider services, DateOnly today, Guid shelf, Guid upright, Guid board, Guid screws, CancellationToken ct)
    {
        var orders = services.GetRequiredService<ProductionOrderService>();
        if ((await orders.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var boms = services.GetRequiredService<BomService>();
        if (await boms.FindAsync(shelf, ct) is not { Lines.Count: > 0 })
        {
            await boms.SaveAsync(
                shelf, new BomInput { Notes = "F\u00fcnf B\u00f6den, 200 kg je Boden.", Lines = [new BomLineInput(upright, 4m), new BomLineInput(board, 5m), new BomLineInput(screws, 1m)] }, ct: ct);
        }

        // ten shelves, finished today: they took ten of the fourteen screw sets
        var done = await orders.CreateAsync(new ProductionOrderInput { ItemId = shelf, Quantity = 10m, PlannedStart = today.AddDays(-5), DueDate = today, Notes = "F\u00fcr das Lager" }, ct);
        done = await orders.StartAsync(done.Id, done.Revision, ct);
        await orders.CompleteAsync(done.Id, new CompleteInput { Quantity = 10m }, ct: ct);

        // eight more, overdue: four screw sets are left
        var late = await orders.CreateAsync(
            new ProductionOrderInput { ItemId = shelf, Quantity = 8m, PlannedStart = today.AddDays(-4), DueDate = today.AddDays(-1), Notes = "Wartet auf Schraubensets, bestellt bei Schrauben Riedl" }, ct);
        await orders.StartAsync(late.Id, late.Revision, ct);
    }

    private static ItemInput Goods(string name, string unit, decimal price, decimal? cost, string drawing, string revision, string material) => new()
    {
        Name = name, Unit = unit, SalesPrice = price, PurchasePrice = cost, TracksStock = true,
        CustomFields = IndustryDemo.Values(("zeichnungsnummer", drawing), ("aenderungsstand", revision), ("werkstoff", material)),
    };
}
