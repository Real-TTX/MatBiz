using System.Text.Json;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Editions;
using MatBiz.Pos.Business;
using MatBiz.Tracking.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// The sample company of the industry "Gastronomie" (B-04): „Café Elbblick GmbH" in Hamburg with ten things on its card, two batches (the cheesecake must go within two days, the next
/// one comes today), an open shift with five receipts, and some breakfasts on invoice. Nobody signs its receipts: they are training receipts, as those of Klangwerk (E-10).
/// </summary>
public sealed class GastronomieDemo(CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes) : IDemoData
{
    /// <summary>The industry.</summary>
    public const string Edition = "gastronomie";

    /// <summary>The key the company is remembered under.</summary>
    public const string CompanyKey = "company.elbblick";

    /// <summary>The name of the company.</summary>
    public const string CompanyName = "Caf\u00e9 Elbblick GmbH";

    /// <summary>The cake whose batch must go within two days.</summary>
    public const string Cake = "K\u00e4sekuchen";

    /// <summary>The batch of the cake.</summary>
    public const string CakeBatch = "KK-118";

    /// <summary>The drink in bottles, with a batch too.</summary>
    public const string Spritzer = "Apfelschorle";

    /// <summary>The batch of the bottles.</summary>
    public const string SpritzerBatch = "AS-4471";

    private const string Food = "Speisen";
    private const string Drinks = "Getr\u00e4nke";
    private const string Roll = "Franzbr\u00f6tchen";
    private const string Quiche = "Quiche mit Lauch";
    private const string Soup = "Tomatensuppe";
    private const string Bagel = "Bagel mit Lachs";
    private const string Coffee = "Filterkaffee";
    private const string Cappuccino = "Cappuccino";

    public int Order => 980;

    public string Key => "editions.gastronomie";

    public Task SeedAsync(DemoContext context, CancellationToken ct) => IndustryDemo.SeedAsync(
        companies, creation, scopes, context, CompanyKey, Edition,
        new CompanyInput
        {
            Name = CompanyName,
            Street = "\u00d6velg\u00f6nne 12",
            PostalCode = "22605",
            City = "Hamburg",
            Email = "moin@cafe-elbblick.example",
            Website = "https://cafe-elbblick.example",
            Phone = "+49 40 5550 612",
            Manager = "Gesch\u00e4ftsf\u00fchrung: Nele Brodersen",
            TaxNumber = "41/702/23456",
            VatId = "DE321940737",
            Register = "Amtsgericht Hamburg, HRB 176204",
        },
        (services, demo) => FillAsync(services, demo, context.Today, ct),
        ct);

    private static async Task FillAsync(IServiceProvider services, IndustryDemo demo, DateOnly today, CancellationToken ct)
    {
        await demo.BankAccountAsync("Hamburger Sparkasse", "DE58200505501319442070", "HASPDEHHXXX");
        var printer = await demo.ContactAsync(new ContactInput
        {
            Name = "Elbdruck Nord GmbH", Street = "Gau\u00dfstra\u00dfe 51", PostalCode = "22765", City = "Hamburg", Email = "buero@elbdruck-nord.example",
        });
        var yard = await demo.ContactAsync(new ContactInput
        {
            Name = "Bootswerft Petersen GmbH", Street = "Neum\u00fchlen 30", PostalCode = "22763", City = "Hamburg", Email = "werft@bootswerft-petersen.example",
        });
        var bakery = await demo.ContactAsync(new ContactInput
        {
            Name = "Konditorei Marten", IsSupplier = true, Street = "Gro\u00dfe Brunnenstra\u00dfe 18", PostalCode = "22763", City = "Hamburg", Email = "backstube@konditorei-marten.example",
        });
        var beverages = await demo.ContactAsync(new ContactInput
        {
            Name = "Getr\u00e4nke Harms KG", IsSupplier = true, Street = "Schnackenburgallee 116", PostalCode = "22525", City = "Hamburg", Email = "bestellung@getraenke-harms.example",
        });

        var card = await CardAsync(services, demo, ct);
        if (card[Cake].IsNew)
        {
            // the batches come with the booking: their items keep batches from the start
            var setups = services.GetRequiredService<TrackingSetupService>();
            foreach (var (item, batch, quantity, cost, daysAgo, bestBefore) in new[] { (card[Cake].Id, CakeBatch, 24m, 1.60m, 1, 2), (card[Spritzer].Id, SpritzerBatch, 72m, 0.85m, 6, 170) })
            {
                await setups.SetAsync(item, new TrackingSetupInput(TrackingMode.Batch, BestBeforeRequired: true), (await setups.GetAsync(item, ct))?.Revision, ct);
                await demo.CountedAsync(item, quantity, cost, daysAgo, Batch(batch, today.AddDays(bestBefore)));
            }

            await demo.ReorderAsync(card[Cake].Id, 12m, 24m);
            await demo.ReorderAsync(card[Spritzer].Id, 24m, 96m);
            await demo.ConditionAsync(bakery, card[Cake].Id, "KT-12", 1.60m, 1);
            await demo.ConditionAsync(beverages, card[Spritzer].Id, "4471-24", 0.85m, 2);
        }

        if (await demo.HasNoneAsync(InvoicingDocuments.Invoice))
        {
            await demo.InvoiceAsync(printer, 71, "Fr\u00fchst\u00fcck f\u00fcr das Team", [(card[Roll].Id, 24m), (card[Bagel].Id, 12m), (card[Coffee].Id, 30m)], paidDaysAgo: 60);
            await demo.InvoiceAsync(yard, 42, "Mittagessen zur Taufe", [(card[Quiche].Id, 28m), (card[Soup].Id, 12m), (card[Coffee].Id, 20m)], paidDaysAgo: 30);
            await demo.InvoiceAsync(yard, 17, "Fr\u00fchst\u00fcck Werftbesuch", [(card[Bagel].Id, 14m), (card[Coffee].Id, 14m)]);
            await demo.InvoiceAsync(printer, 5, "Fr\u00fchst\u00fcck f\u00fcr das Team", [(card[Roll].Id, 24m), (card[Bagel].Id, 12m), (card[Coffee].Id, 30m)]);
        }

        if (await demo.HasNoneAsync(PurchasingDocuments.Order))
        {
            await demo.PlaceAsync(bakery, 1, 0, "Kuchen", (card[Cake].Id, 24m));
        }

        await SellAsync(services, card, ct);
    }

    private static async Task<Dictionary<string, (Guid Id, bool IsNew)>> CardAsync(IServiceProvider services, IndustryDemo demo, CancellationToken ct)
    {
        var categories = services.GetRequiredService<CategoryService>();
        var known = (await categories.TreeAsync(ct)).ToDictionary(c => c.Name, c => c.Id, StringComparer.Ordinal);
        foreach (var name in new[] { Food, Drinks })
        {
            if (!known.ContainsKey(name))
            {
                known[name] = (await categories.SaveAsync(new CategoryInput(null, name), ct: ct)).Id;
            }
        }

        var card = new Dictionary<string, (Guid Id, bool IsNew)>(StringComparer.Ordinal);
        foreach (var (name, category, unit, price, storage, counted, deposit, allergens) in new (string, string, string, decimal, string, bool, bool, string[])[]
                 {
                     (Cake, Food, "portion", 4.40m, "kuehl", true, false, ["gluten", "eier", "milch"]),
                     (Roll, Food, "stueck", 2.90m, "trocken", false, false, ["gluten", "milch"]),
                     ("Croissant", Food, "stueck", 2.60m, "trocken", false, false, ["gluten", "eier", "milch"]),
                     (Quiche, Food, "portion", 8.90m, "kuehl", false, false, ["gluten", "eier", "milch"]),
                     (Bagel, Food, "stueck", 9.80m, "kuehl", false, false, ["gluten", "fische", "milch", "sesamsamen"]),
                     (Soup, Food, "portion", 6.90m, "tk", false, false, ["sellerie"]),
                     (Coffee, Drinks, "portion", 3.20m, "trocken", false, false, []),
                     (Cappuccino, Drinks, "portion", 3.90m, "trocken", false, false, ["milch"]),
                     (Spritzer, Drinks, "flasche", 3.60m, "kuehl", true, true, []),
                     ("Grauburgunder 0,2 l", Drinks, "glas", 7.50m, "kuehl", false, false, ["sulphite"]),
                 })
        {
            card[name] = await demo.ItemAsync(new ItemInput
            {
                // food takes the class and the gross price of the industry; a drink has the standard rate
                Name = name, CategoryId = known[category], Unit = unit, SalesPrice = price, TracksStock = counted, RateClass = category == Drinks ? TaxRateClasses.Standard : null,
                CustomFields = IndustryDemo.Values(("allergene", allergens), ("lagerung", storage), ("pfand", deposit)),
            });
        }

        return card;
    }

    /// <summary>The till with its keys, a shift, and five receipts of today. The shift stays open.</summary>
    private static async Task SellAsync(IServiceProvider services, Dictionary<string, (Guid Id, bool IsNew)> card, CancellationToken ct)
    {
        var (registers, shifts, sales) = (services.GetRequiredService<RegisterService>(), services.GetRequiredService<ShiftService>(), services.GetRequiredService<SaleService>());
        if ((await registers.ListAsync(ct: ct)).FirstOrDefault() is not { } till || (await shifts.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        await registers.SaveKeysAsync(
            till.Id,
            new PosKeysInput(
            [
                .. new[] { (Cake, Food), (Roll, Food), (Quiche, Food), (Bagel, Food), (Soup, Food), (Coffee, Drinks), (Cappuccino, Drinks), (Spritzer, Drinks) }
                    .Select((k, i) => new PosKeyInput(card[k.Item1].Id, null, k.Item2, (i + 1) * 10)),
            ]),
            ct);
        await shifts.OpenAsync(till.Id, new PosOpenInput(150m), ct);

        var number = 0;
        async Task Sell(TenderKind kind, decimal? given, params (string Item, decimal Quantity)[] wanted)
        {
            var basket = new PosSaleInput
            {
                RegisterId = till.Id,
                Lines =
                [
                    .. wanted.Select(w => new PosSaleLineInput
                    {
                        ItemId = card[w.Item].Id, Quantity = w.Quantity, Extensions = w.Item == Cake ? Batch(CakeBatch) : w.Item == Spritzer ? Batch(SpritzerBatch) : null,
                    }),
                ],
            };
            var total = (await sales.QuoteAsync(basket, ct: ct)).Total;
            await sales.CompleteAsync(basket with { Total = total, Payments = [new PosTenderInput(kind, given ?? total)] }, "demo-" + (++number), ct);
        }

        await Sell(TenderKind.Cash, 10m, (Roll, 1m), (Coffee, 1m));
        await Sell(TenderKind.Card, null, (Quiche, 1m), (Spritzer, 1m));
        await Sell(TenderKind.Cash, null, (Cappuccino, 2m));
        await Sell(TenderKind.Card, null, (Cake, 2m), (Cappuccino, 2m));
        await Sell(TenderKind.Cash, 10m, (Soup, 1m));
    }

    /// <summary>The batch of a line, as the form of the module tracking keeps it.</summary>
    private static Dictionary<string, JsonElement> Batch(string number, DateOnly? bestBefore = null) => new(StringComparer.Ordinal)
    {
        [TrackingNames.Numbers] = bestBefore is { } day ? JsonSerializer.SerializeToElement(new { batch1 = number, bestBefore1 = day }) : JsonSerializer.SerializeToElement(new { batch1 = number }),
    };
}
