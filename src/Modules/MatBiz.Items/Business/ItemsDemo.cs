using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Items.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the items of the mockups (<c>A-00142</c> … <c>L-00004</c>), four categories, an item
/// with variants and one with a price from five rolls and a dealer's price. It finds its items by their numbers and adds only what is missing.
/// </summary>
public sealed class ItemsDemo(ItemService items, CategoryService categories, ItemPriceService prices, VariantService variants, IBizHost host) : IDemoData
{
    /// <summary>The number of the item with variants.</summary>
    public const string HolderNumber = "A-00300";

    /// <summary>The number of the item with further prices.</summary>
    public const string CableNumber = "A-00214";

    public int Order => 40;

    public string Key => "items";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var language = host.Actor.Language;
        string T(string key) => Text.In(language, "items.Demo." + key);

        var tree = await categories.TreeAsync(ct);
        async Task<Guid> CategoryAsync(string key)
        {
            var name = T(key);
            return tree.FirstOrDefault(c => c.Name == name && c.ParentId is null)?.Id
                   ?? (await categories.SaveAsync(new CategoryInput(null, name), ct: ct)).Id;
        }

        var speakers = await CategoryAsync("Speakers");
        var amplifiers = await CategoryAsync("Amplifiers");
        var turntables = await CategoryAsync("Turntables");
        var accessories = await CategoryAsync("Accessories");
        var services = await CategoryAsync("Services");

        async Task<(ItemDto Item, bool New)> ItemAsync(string number, string name, decimal price, decimal? purchase, Guid category, ItemKind kind = ItemKind.Goods, string? unit = null, string? text = null)
        {
            if (await items.GetByNumberAsync(number, ct) is { } found)
            {
                return (found, false);
            }

            var created = await items.CreateAsync(
                new ItemInput
                {
                    Number = number,
                    Kind = kind,
                    Name = T(name),
                    ShortDescription = text is null ? null : T(text),
                    CategoryId = category,
                    Unit = unit,
                    SalesPrice = price,
                    PurchasePrice = purchase,
                    Manufacturer = kind == ItemKind.Goods && !name.StartsWith("Used", StringComparison.Ordinal) ? "Klangwerk" : null,
                },
                ct);
            return (created, true);
        }

        var ceiling = await ItemAsync("A-00142", "CeilingSpeaker", 89.00m, 52.00m, speakers, text: "CeilingSpeaker.Text");
        await ItemAsync("A-00063", "Streamer", 649.00m, 455.00m, amplifiers);
        var (cable, cableIsNew) = await ItemAsync(CableNumber, "Cable", 68.00m, 31.00m, accessories, unit: "rolle");
        await ItemAsync("A-00118", "Subwoofer", 420.00m, 280.00m, speakers);
        await ItemAsync("A-00045", "Turntable", 1248.00m, 860.00m, turntables);
        await ItemAsync("L-00004", "Installation", 85.00m, null, services, ItemKind.Service, "stunde", "Installation.Text");

        // four used pieces for the module "used" (E-01), which cannot make items itself; the prices are net like every other, 449.00, 1290.00, 189.00 and 690.00 with the tax
        await ItemAsync("A-00401", "UsedThorens", 377.31m, null, turntables);
        await ItemAsync("A-00402", "UsedMarantz", 1084.03m, null, amplifiers);
        await ItemAsync("A-00403", "UsedDual", 158.82m, null, turntables);
        await ItemAsync("A-00404", "UsedTechnics", 579.83m, null, turntables);
        context.Remember("items.ceiling", ceiling.Item.Id);
        context.Remember("items.cable", cable.Id);

        if (cableIsNew)
        {
            await prices.AddAsync(cable.Id, new ItemPriceInput(5m, 62.00m), ct);
            try
            {
                // the dealer's price needs the price groups of the module contacts
                await prices.AddAsync(cable.Id, new ItemPriceInput(1m, 55.00m, "haendler"), ct);
            }
            catch (BizException ex) when (ex.Code == "unknown_price_group")
            {
            }
        }

        var (holder, holderIsNew) = await ItemAsync(HolderNumber, "Holder", 24.90m, 11.50m, accessories);
        if (holderIsNew)
        {
            await variants.SetOptionsAsync(holder.Id, new VariantOptionsInput([new VariantOption(T("Colour"), [T("Black"), T("White")])]), ct);
            await variants.GenerateAsync(holder.Id, ct);
        }

        context.Remember("items.holder", holder.Id);
    }
}
