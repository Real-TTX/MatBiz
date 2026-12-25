using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Demo;
using MatBiz.Subscriptions.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Subscriptions;

/// <summary>The subscriptions of the demo „Klangwerk".</summary>
public sealed class SubscriptionsDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_three_subscriptions_and_a_second_run_changes_nothing()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = await ListAsync();
        Assert.Equal([SubscriptionStatus.Paused, SubscriptionStatus.Active, SubscriptionStatus.Active], first.Select(s => s.Status).Order());
        var contract = Assert.Single(first, s => s.Id == context.GetAppId(SubscriptionsDemo.ContractKey));
        Assert.Equal((347m, 90), (contract.NetAmount, contract.NoticeDays));
        await seeder.RunAsync();
        Assert.Equal(first.Select(s => (s.Id, s.Revision)), (await ListAsync()).Select(s => (s.Id, s.Revision)));

        async Task<IReadOnlyList<SubscriptionDto>> ListAsync() => (await app.AsAsync(admin, sp => sp.GetRequiredService<SubscriptionService>().ListAsync(ListRequest.Default))).Items;
    }
}
