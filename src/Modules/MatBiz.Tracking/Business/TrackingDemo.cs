using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;

namespace MatBiz.Tracking.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH", first part: streamers and subwoofers have serial numbers, cable comes in batches. It runs before the stock of the
/// demo is booked, for an item with stock keeps its kind.
/// </summary>
internal sealed class TrackingSetupDemo(TrackingSetupService setups, ModuleSwitchService modules, IItemReader items) : IDemoData
{
    /// <summary>The items and how they are tracked.</summary>
    internal static readonly (string Number, TrackingMode Mode)[] Tracked = [("A-00063", TrackingMode.Serial), ("A-00118", TrackingMode.Serial), ("A-00214", TrackingMode.Batch)];

    /// <summary>Before the stock (250).</summary>
    public int Order => 245;

    public string Key => "tracking.setup";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await modules.EnableAsync(ModuleIds.Tracking, withRequirements: true, ct);
        foreach (var (number, mode) in Tracked)
        {
            if (await ItemAsync(items, number, ct) is not { } item || await setups.GetAsync(item, ct) is not { CanChangeMode: true, Mode: TrackingMode.None } setup)
            {
                continue;
            }

            try
            {
                await setups.SetAsync(item, new TrackingSetupInput(mode), setup.Revision, ct);
            }
            catch (BizException ex) when (ex.Code == "tracking_mode_stock")
            {
                // a running app booked a demo order a moment ago: the item stays as it is
            }
        }
    }

    internal static async Task<Guid?> ItemAsync(IItemReader items, string number, CancellationToken ct) =>
        (await items.SearchAsync(number, 5, ItemKind.Goods, ct)).FirstOrDefault(i => i.Number == number)?.AppId;
}

/// <summary>The second part, after the opening stock: its numbers. What a demo delivery takes out later has none, so there is something to assign.</summary>
internal sealed class TrackingDemo(AssignmentService assignments, JournalFollower follower, IItemReader items) : IDemoData
{
    private static readonly Dictionary<string, AssignmentInput> Opening = new(StringComparer.Ordinal)
    {
        ["A-00063"] = new AssignmentInput { Serials = ["ST-26-0117", "ST-26-0118"] },
        ["A-00118"] = new AssignmentInput { Serials = ["SW10-55021", "SW10-55022", "SW10-55023", "SW10-55024", "SW10-55025"] },
        ["A-00214"] = new AssignmentInput { Batches = [new AssignmentPart("KL-2609", 1m), new AssignmentPart("KL-2611", 2m)] },
    };

    /// <summary>After the stock (250), before the goods receipts (260).</summary>
    public int Order => 255;

    public string Key => "tracking";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var (number, numbers) in Opening)
        {
            if (await TrackingSetupDemo.ItemAsync(items, number, ct) is not { } item)
            {
                continue;
            }

            await follower.CatchUpAsync(item, ct);
            var receipt = (await assignments.OpenAsync(item, ct: ct)).Items.FirstOrDefault(o => o is { Quantity: > 0m, IsConflict: false, DocumentId: null });
            if (receipt is not null && receipt.Quantity == numbers.Serials.Count + numbers.Batches.Sum(b => b.Quantity))
            {
                await assignments.AssignAsync(receipt.MovementId, numbers, ct);
            }
        }
    }
}
