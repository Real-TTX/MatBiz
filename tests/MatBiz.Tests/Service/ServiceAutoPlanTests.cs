using MatBiz.Domain.Service;
using MatBiz.Service;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Service;

/// <summary>Due maintenances plan themselves when the company wants it (E-09), each day exactly once.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceAutoPlanTests(ServiceFactory app)
{
    [DatabaseFact]
    public async Task A_due_installation_gets_exactly_one_order()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        await app.AssetAsync(admin, a => a with { Name = "Neu", InstalledOn = Today, IntervalMonths = 12 });
        await app.AssetAsync(admin, a => a with { Name = "Alt", IsActive = false });
        await app.JobAsync(company);
        Assert.Empty(await OrdersAsync());

        await app.ConfigureAsync(company, (ServiceModule.AutoPlanKey, "true"));
        await Task.WhenAll(app.JobAsync(company), app.JobAsync(company));
        await app.JobAsync(company);
        var order = Assert.Single(await OrdersAsync());
        Assert.Equal((ServiceOrderKind.Maintenance, asset.NextMaintenance), (order.Kind, (await app.NowAsync(admin, asset)).NextMaintenance));

        // given up on purpose: the same day is not planned again, the next one is
        await app.OrdersAsync(admin, o => o.SetStatusAsync(order.AppId, ServiceOrderStatus.Cancelled));
        await app.JobAsync(company);
        Assert.Single(await OrdersAsync());
        var stored = await app.NowAsync(admin, asset);
        await app.AssetsAsync(admin, a => a.SaveAsync(
            new() { Revision = stored.Revision, Name = stored.Name, ContactId = stored.ContactId, InstalledOn = stored.InstalledOn, IntervalMonths = 6, NextMaintenance = Today.AddDays(5) }, asset.Id));
        await app.JobAsync(company);
        Assert.Equal(2, (await OrdersAsync()).Count);

        Task<List<MatBiz.Service.Models.ServiceOrder>> OrdersAsync() => app.DbAsync(admin, db => db.ServiceOrder.AsNoTracking().OrderBy(o => o.Id).ToListAsync());
    }
}
