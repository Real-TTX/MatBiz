using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Production.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the subwoofer is made in the own workshop, with one order that is planned and one that is worked on. It takes only
/// components without numbers, of which enough lies there.
/// </summary>
internal sealed class ProductionDemo(BomService boms, ProductionOrderService orders, ModuleSwitchService modules, IItemReader items) : IDemoData
{
    /// <summary>The article that is made.</summary>
    internal const string Made = "A-00118";

    /// <summary>What it is made of; of an article with variants the first one.</summary>
    internal static readonly (string Number, decimal Quantity)[] Parts = [("A-00142", 2m), ("A-00300", 1m)];

    /// <summary>After the opening stock (250) and what the module tracking makes of it (255).</summary>
    public int Order => 265;

    public string Key => "production";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        async Task<Guid?> ItemAsync(string number) => (await items.FindByNumberAsync(number, ct)) is { Kind: ItemKind.Goods } found ? found.AppId : null;
        if (await ItemAsync(Made) is not { } made)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Production, withRequirements: true, ct);
        if ((await orders.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var lines = new List<BomLineInput>();
        foreach (var (number, quantity) in Parts)
        {
            if (await ItemAsync(number) is { } part)
            {
                lines.Add(new BomLineInput((await items.VariantsAsync(part, ct)).FirstOrDefault()?.AppId ?? part, quantity));
            }
        }

        if (lines.Count == 0)
        {
            return;
        }

        await boms.SaveAsync(made, new BomInput { Notes = Text.In("de", "production.Demo.Notes"), Lines = lines }, ct: ct);
        await orders.CreateAsync(new ProductionOrderInput { ItemId = made, Quantity = 4m, PlannedStart = context.Today.AddDays(3), DueDate = context.Today.AddDays(10) }, ct);
        var begun = await orders.CreateAsync(
            new ProductionOrderInput { ItemId = made, Quantity = 2m, PlannedStart = context.Today.AddDays(-2), DueDate = context.Today.AddDays(4), Notes = Text.In("de", "production.Demo.Order") }, ct);
        await orders.StartAsync(begun.Id, ct: ct);
    }
}
