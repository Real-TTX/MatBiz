using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Pos.Business;

/// <summary>The till of "Klangwerk": quick keys in two groups, an open shift and two sales of today, one in cash and one with a card.</summary>
internal sealed class PosDemo(ModuleSwitchService modules, RegisterService registers, ShiftService shifts, SaleService sales, IItemReader items, IBizHost host) : IDemoData
{
    /// <summary>The numbers of the items on the keys, as the demo of the module items has them.</summary>
    private static readonly IReadOnlyList<(string Number, bool Goods)> Numbers = [("A-00142", true), ("A-00214", true), ("A-00118", true), ("A-00063", true), ("A-00045", true), ("L-00004", false)];

    /// <summary>After the stock (250) and the used goods (280).</summary>
    public int Order => 290;

    public string Key => "pos";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await modules.EnableAsync(ModuleIds.Pos, withRequirements: true, ct);
        if ((await registers.ListAsync(ct)).FirstOrDefault() is not { } register || (await shifts.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var found = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (number, _) in Numbers)
        {
            if (await items.FindByNumberAsync(number, ct) is { } item)
            {
                found[number] = item.AppId;
            }
        }

        string T(string key) => Text.In(host.Actor.Language, "pos.Demo." + key);
        await registers.SaveKeysAsync(
            register.Id,
            new PosKeysInput([.. Numbers.Where(n => found.ContainsKey(n.Number)).Select((n, i) => new PosKeyInput(found[n.Number], null, T(n.Goods ? "Goods" : "Services"), (i + 1) * 10))]),
            ct);
        await shifts.OpenAsync(register.Id, new PosOpenInput(150m), ct);
        async Task SellAsync(string key, string number, TenderKind kind, decimal? cash)
        {
            if (!found.TryGetValue(number, out var item))
            {
                return;
            }

            var basket = new PosSaleInput { RegisterId = register.Id, Lines = [new PosSaleLineInput { ItemId = item }] };
            var total = (await sales.QuoteAsync(basket, ct: ct)).Total;
            await sales.CompleteAsync(basket with { Total = total, Payments = [new PosTenderInput(kind, cash ?? total)] }, "demo-" + key, ct);
        }

        await SellAsync("1", "L-00004", TenderKind.Cash, 120m);
        await SellAsync("2", "A-00045", TenderKind.Card, null);
    }
}
