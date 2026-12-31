using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Pricelists.Business;
using MatBiz.Sales.Business;
using MatBiz.Stock.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// The sample company of the industry "Großhandel" (B-04): „Audiovertrieb Süd GmbH" in Stuttgart sells hi-fi to dealers at two price lists. Klangwerk HiFi GmbH keeps within its credit
/// limit, a dealer in Munich is late with an invoice and over its own, and a dealer in Vienna gets its goods as an intra-community supply. Every item has its bin.
/// </summary>
public sealed class GrosshandelDemo(CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes) : IDemoData
{
    /// <summary>The industry.</summary>
    public const string Edition = "grosshandel";

    /// <summary>The key the company is remembered under.</summary>
    public const string CompanyKey = "company.audiovertrieb";

    /// <summary>The name of the company.</summary>
    public const string CompanyName = "Audiovertrieb S\u00fcd GmbH";

    /// <summary>The key account; a company of its own in this installation too, which shares nothing with this contact.</summary>
    public const string KeyAccount = "Klangwerk HiFi GmbH";

    /// <summary>The dealer over its credit limit.</summary>
    public const string Dealer = "H\u00f6rraum Isar GmbH";

    /// <summary>The dealer in Austria.</summary>
    public const string Abroad = "Wiener Klanghaus GmbH";

    /// <summary>The list of the dealers.</summary>
    public const string DealerList = "FACHHANDEL";

    /// <summary>The list of the key accounts.</summary>
    public const string KeyAccountList = "GROSSKUNDE";

    /// <summary>The headphones: in cartons of ten, below their reorder level.</summary>
    public const string Headphones = "Kopfh\u00f6rer K-7";

    private const string Speaker = "Regallautsprecher LS-40";
    private const string Amplifier = "Stereo-Verst\u00e4rker V-80";
    private const string Turntable = "Plattenspieler P-3";
    private const string Cable = "Lautsprecherkabel 2 \u00d7 2,5 mm\u00b2, 25 m";

    public int Order => 990;

    public string Key => "editions.grosshandel";

    public Task SeedAsync(DemoContext context, CancellationToken ct) => IndustryDemo.SeedAsync(
        companies, creation, scopes, context, CompanyKey, Edition,
        new CompanyInput
        {
            Name = CompanyName,
            Street = "Industriestra\u00dfe 48",
            PostalCode = "70565",
            City = "Stuttgart",
            Email = "vertrieb@audiovertrieb-sued.example",
            Website = "https://audiovertrieb-sued.example",
            Phone = "+49 711 5550 480",
            Manager = "Gesch\u00e4ftsf\u00fchrung: Sibel Aydin",
            TaxNumber = "99/012/34567",
            VatId = "DE294618372",
            Register = "Amtsgericht Stuttgart, HRB 768115",
        },
        (services, demo) => FillAsync(services, demo, context.Today, ct),
        ct);

    private static async Task FillAsync(IServiceProvider services, IndustryDemo demo, DateOnly today, CancellationToken ct)
    {
        await demo.BankAccountAsync("Baden-W\u00fcrttembergische Bank", "DE55600501017003318265", "SOLADEST600");

        // the VAT IDs are made up: their form is right, their check digits are not
        var klangwerk = await demo.ContactAsync(Customer("grosskunde", "dap", 500m) with
        {
            Name = KeyAccount, Street = "Speicherstra\u00dfe 12", PostalCode = "20457", City = "Hamburg", Email = "einkauf@klangwerk.example", VatId = "DE318204667",
        });
        var isar = await demo.ContactAsync(Customer("fachhandel", "exw", 250m) with
        {
            Name = Dealer, Street = "Fraunhoferstra\u00dfe 27", PostalCode = "80469", City = "M\u00fcnchen", Email = "bestellung@hoerraum-isar.example", VatId = "DE265804175",
        });
        var vienna = await demo.ContactAsync(Customer("fachhandel", "dap", 750m) with
        {
            Name = Abroad, Street = "Neubaugasse 64", PostalCode = "1070", City = "Wien", Country = "AT", Email = "office@wiener-klanghaus.example", VatId = "ATU63418205",
        });
        var maker = await demo.ContactAsync(new ContactInput
        {
            Name = "Tonwerk Fertigung GmbH", IsSupplier = true, Street = "Schwarzwaldstra\u00dfe 90", PostalCode = "78112", City = "St. Georgen", Email = "auftrag@tonwerk-fertigung.example",
        });

        var stock = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (name, unit, price, cost, pack, tariff, origin, counted, reorder, bin) in new[]
                 {
                     (Speaker, "stueck", 149m, 88m, 2m, "85182200", "DE", 46m, 20m, "A-01-1"),
                     (Amplifier, "stueck", 329m, 205m, 1m, "85184000", "DE", 18m, 6m, "A-01-2"),
                     (Turntable, "stueck", 249m, 154m, 1m, "85193000", "CZ", 14m, 5m, "A-02-1"),
                     (Headphones, "stueck", 79m, 42m, 10m, "85183000", "CN", 20m, 40m, "B-01-1"),
                     (Cable, "rolle", 38m, 17.50m, 5m, "85444993", "DE", 65m, 25m, "B-01-2"),
                 })
        {
            var (item, isNew) = await demo.ItemAsync(new ItemInput
            {
                Name = name, Unit = unit, SalesPrice = price, PurchasePrice = cost, TracksStock = true, PackagingUnit = pack, CustomsTariff = tariff, CountryOfOrigin = origin,
            });
            stock[name] = item;
            if (isNew)
            {
                // counted after the last invoice, so nothing sold before is missing
                await demo.CountedAsync(item, counted, cost, 2);
                await demo.ReorderAsync(item, reorder, reorder * 2m);
                await demo.ConditionAsync(maker, item, "TW-" + bin.Replace("-", string.Empty, StringComparison.Ordinal), cost, 10);
                await BinAsync(services, item, bin, ct);
            }
        }

        await PricesAsync(services, stock, ct);
        var credits = services.GetRequiredService<CreditService>();
        foreach (var (customer, limit) in new[] { (klangwerk, 15_000m), (isar, 2_000m), (vienna, 6_000m) })
        {
            if (await credits.FindAsync(customer, ct) is not { CreditLimit: not null })
            {
                await credits.SaveAsync(customer, new CreditInput { CreditLimit = limit }, ct);
            }
        }

        if (await demo.HasNoneAsync(InvoicingDocuments.Invoice))
        {
            await demo.InvoiceAsync(klangwerk, 84, "Bestellung Fr\u00fchjahr", [(stock[Speaker], 20m), (stock[Amplifier], 6m), (stock[Cable], 10m)], paidDaysAgo: 58);
            await demo.InvoiceAsync(isar, 63, "Erstausstattung", [(stock[Speaker], 6m), (stock[Turntable], 2m)], paidDaysAgo: 34);
            await demo.InvoiceAsync(isar, 38, "Nachbestellung", [(stock[Amplifier], 4m), (stock[Turntable], 4m), (stock[Headphones], 10m)]);
            await demo.InvoiceAsync(vienna, 19, "Erstausstattung Wien", [(stock[Speaker], 10m), (stock[Amplifier], 5m), (stock[Cable], 5m)]);
            await demo.InvoiceAsync(klangwerk, 6, "Nachbestellung", [(stock[Turntable], 6m), (stock[Headphones], 40m), (stock[Speaker], 10m)]);
        }

        if (await demo.HasNoneAsync(SalesDocuments.Order))
        {
            var order = await demo.WriteAsync(
                SalesDocuments.Order, services.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order), klangwerk, today.AddDays(-1), "Lagerauff\u00fcllung", [(stock[Speaker], 12m), (stock[Cable], 10m)]);
            await services.GetRequiredService<IDocuments>().TransitionAsync(order.Id, OrderActions.Confirm, order.Revision, ct: ct);
        }

        if (await demo.HasNoneAsync(PurchasingDocuments.Order))
        {
            await demo.PlaceAsync(maker, 7, 3, "Kopfh\u00f6rer", (stock[Headphones], 60m));
        }
    }

    /// <summary>A customer of a group, whose price list and terms it has: 30 days to pay (there is no such setting of the company).</summary>
    private static ContactInput Customer(string group, string terms, decimal least) => new()
    {
        Group = group, PriceGroup = group, PaymentTermDays = 30,
        CustomFields = IndustryDemo.Values(("lieferbedingung", terms), ("mindestbestellwert", least), ("aussendienst", "Daniel Roth")),
    };

    private static async Task BinAsync(IServiceProvider services, Guid item, string code, CancellationToken ct)
    {
        var bins = services.GetRequiredService<BinService>();
        var location = (await services.GetRequiredService<LocationService>().ListAsync(ct: ct)).OrderByDescending(l => l.IsDefault).First();
        var bin = (await bins.OfLocationAsync(location.Id, ct)).FirstOrDefault(b => b.Code == code)
            ?? await bins.SaveAsync(new BinInput { LocationId = location.Id, Code = code, Name = "Gang " + code[..1] + ", Regal " + code[2..4] }, ct);
        await bins.AssignAsync(item, location.Id, bin.Id, ct: ct);
    }

    /// <summary>The list of the dealers takes 10 % off, the one of the key accounts 18 %; some items have a price of their own, less from a carton on.</summary>
    private static async Task PricesAsync(IServiceProvider services, Dictionary<string, Guid> items, CancellationToken ct)
    {
        var lists = services.GetRequiredService<PriceListService>();
        if ((await lists.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        foreach (var (code, name, group, discount, prices) in new (string, string, string, decimal, (string Item, decimal From, decimal Price)[])[]
                 {
                     (DealerList, "Fachhandel", "fachhandel", 10m, [(Speaker, 1m, 132m), (Speaker, 10m, 126m), (Headphones, 1m, 69m), (Headphones, 10m, 65m)]),
                     (KeyAccountList, "Gro\u00dfkunde", "grosskunde", 18m, [(Speaker, 1m, 121m), (Speaker, 20m, 116m), (Headphones, 10m, 59m)]),
                 })
        {
            var list = await lists.SaveAsync(new PriceListInput { Code = code, Name = name, DiscountPercent = discount }, ct: ct);
            foreach (var (item, from, price) in prices)
            {
                await lists.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = items[item], MinQuantity = from, Price = price }, ct);
            }

            await lists.AssignAsync(list.Id, new PriceListAssignmentInput { PriceGroup = group }, ct);
        }
    }
}
