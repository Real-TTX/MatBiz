using MatBiz.Automation.Business;
using MatBiz.Contracts.Automation;
using MatBiz.Kernel.Demo;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rules;

/// <summary>The demo „Klangwerk": the templates whose event is there, as rules that are off; a second run adds nothing.</summary>
public sealed class AutomationDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_the_templates_as_rules_that_are_off()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        await seeder.RunAsync();

        var rules = await app.AsAsync(TestActors.Admin(context.CompanyId), sp => sp.GetRequiredService<RuleService>().ListAsync(new RuleQuery()));
        var welcome = Assert.Single(rules.Items, r => r.EventType == RuleTemplates.ContactCreated);
        Assert.False(welcome.IsActive);
        Assert.Equal("Neuer Kunde: Begr\u00fc\u00dfungsanruf", welcome.Name);
        Assert.Equal(TodoAction.ActionId, Assert.Single(welcome.Actions).Id);
        Assert.Equal(welcome.Id, context.FindAppId("automation.rule." + RuleTemplates.Welcome));
    }
}
