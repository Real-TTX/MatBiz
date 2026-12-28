using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the price list of the dealers with a price for more pieces, for two customers of whom each has a credit limit,
/// and the bins of the main location. It comes after every document of the demo, whose prices stay as they are.
/// </summary>
public sealed class PricelistsDemo(PriceListService lists, CreditService credits, BinService bins, ModuleSwitchService modules, IItemReader items, IBizHost host) : IDemoData
{
    /// <summary>The key the list of the dealers is remembered under.</summary>
    public const string ListKey = "pricelists.dealers";

    /// <summary>The short name of that list.</summary>
    public const string ListCode = "HAENDLER";

    public int Order => 295;

    public string Key => "pricelists";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var customers = new[] { "Nordlicht Audio GmbH", "Plattenladen Ottensen" }.Select(name => context.FindAppId("contacts." + name)).OfType<Guid>().ToList();
        if (customers.Count == 0)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Pricelists, withRequirements: true, ct);
        if ((await lists.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var list = await lists.SaveAsync(new PriceListInput { Code = ListCode, Name = T("Dealers"), DiscountPercent = 10m, Notes = T("Dealers.Notes") }, ct: ct);
        context.Remember(ListKey, list.Id);
        foreach (var (number, quantity, price) in new[] { ("A-00142", 1m, 74m), ("A-00142", 10m, 69m), ("A-00118", 1m, 355m), ("A-00063", 1m, 560m) })
        {
            // an item the demo did not make is left out
            if (await items.FindByNumberAsync(number, ct) is { } item)
            {
                await lists.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = item.AppId, MinQuantity = quantity, Price = price }, ct);
            }
        }

        foreach (var (customer, limit) in customers.Zip([15_000m, 2_500m]))
        {
            await lists.AssignAsync(list.Id, new PriceListAssignmentInput { ContactId = customer }, ct);
            await credits.SaveAsync(customer, new CreditInput { CreditLimit = limit }, ct);
        }

        if (!bins.Available || (await bins.LocationsAsync(ct)).OrderByDescending(l => l.IsDefault).FirstOrDefault(l => l.IsActive) is not { } location)
        {
            return;
        }

        foreach (var (code, number) in new[] { ("R1-A1", "A-00142"), ("R1-A2", "A-00118"), ("R2-B1", null) })
        {
            var bin = await bins.SaveAsync(new BinInput { LocationId = location.Id, Code = code, Name = T("Bin." + code[..2]) }, ct);
            if (number is not null && await items.FindByNumberAsync(number, ct) is { } item)
            {
                await bins.AssignAsync(item.AppId, location.Id, bin.Id, ct: ct);
            }
        }
    }

    private string T(string key) => Text.In(host.Actor.Language, "pricelists.Demo." + key);
}
