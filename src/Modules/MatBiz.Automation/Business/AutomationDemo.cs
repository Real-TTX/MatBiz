using MatBiz.Contracts.Automation;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Automation.Business;

/// <summary>
/// The demo data of the automation: the templates (<see cref="RuleTemplates"/>) whose event is there, as rules that are switched off (examples
/// to switch on), through <see cref="RuleService"/> like every seeder. It finds a rule by its name and adds only what is missing.
/// </summary>
public sealed class AutomationDemo(RuleService rules, IBizHost host) : IDemoData
{
    public int Order => 800;

    public string Key => "automation";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!host.Actor.Has(AutomationModule.Manage))
        {
            return;
        }

        var existing = (await rules.ListAsync(new RuleQuery(PageSize: 200), ct)).Items
            .GroupBy(r => r.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        foreach (var template in await rules.TemplatesAsync(ct))
        {
            var id = existing.TryGetValue(template.Rule.Name ?? string.Empty, out var found)
                ? found
                : (await rules.SaveAsync(template.Rule with { IsActive = false }, ct)).Rule.Id;
            context.Remember("automation.rule." + template.Key, id);
        }
    }
}
