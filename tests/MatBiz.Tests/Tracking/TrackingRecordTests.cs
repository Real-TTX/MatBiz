using System.Text;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Modules;
using MatBiz.Service.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>A recall names who got goods with a record of another module that is for a contact (E-09): the material of a service order, for instance.</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingRecordTests(TrackingFactory app)
{
    [DatabaseFact]
    public async Task A_recall_names_the_customer_of_a_service_order()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Service, withRequirements: true));
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 20m, Batches(("L-1", 15m, null), ("L-2", 5m, null)));
        var (hotel, later) = (await app.CustomerAsync(admin, "Hotel Hafenblick"), await app.CustomerAsync(admin, "Pension Seeblick"));
        var order = await OrderAsync(hotel.Id, 3m);
        var unnamed = await OrderAsync(null, 2m);
        await app.DispatchAsync();
        var batch = await app.BatchAsync(admin, item, "L-1");

        // the numbers are named later under /tracking/Open; until then it may be of this batch
        Assert.Contains("Hotel Hafenblick", await ListAsync(), StringComparison.Ordinal);
        Assert.Contains("noch offen", await ListAsync(), StringComparison.Ordinal);
        foreach (var open in await app.OpenAsync(admin, item))
        {
            await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Batches = [new AssignmentPart("L-1", -open.Quantity)] }));
        }

        var list = await ListAsync();
        Assert.Contains("Hotel Hafenblick", list, StringComparison.Ordinal);
        Assert.Contains(order.Number, list, StringComparison.Ordinal);
        Assert.Contains(unnamed.Number, list, StringComparison.Ordinal);
        Assert.DoesNotContain("noch offen", list, StringComparison.Ordinal);

        // the customer is entered when the goods are gone already
        Assert.DoesNotContain("Pension Seeblick", list, StringComparison.Ordinal);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ServiceOrderService>().SaveAsync(new ServiceOrderInput { Title = "Reinigung", ContactId = later.Id, Resolution = "Gereinigt" }, unnamed.Id));
        Assert.Contains("Pension Seeblick", await ListAsync(), StringComparison.Ordinal);

        // who may not read service orders gets no list that is short without a word
        var seller = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport, "contacts.read", "items.read");
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(seller, t => t.RecipientsCsvAsync(batch.Id))));

        // switched off, nobody has its right, and the recall goes on for whoever may read contacts; on again, its right is needed as before
        var office = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport, "contacts.read");
        var stranger = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Service));
        foreach (var who in new[] { admin, office })
        {
            Assert.True(await app.TraceAsync(who, t => t.MayExportAsync(batch.Id)));
            Assert.Contains("Hotel Hafenblick", Encoding.UTF8.GetString((await app.TraceAsync(who, t => t.RecipientsCsvAsync(batch.Id)))!.Value.Content), StringComparison.Ordinal);
        }

        Assert.False(await app.TraceAsync(stranger, t => t.MayExportAsync(batch.Id)));
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(stranger, t => t.RecipientsCsvAsync(batch.Id))));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Service, withRequirements: true));
        Assert.False(await app.TraceAsync(office, t => t.MayExportAsync(batch.Id)));
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(office, t => t.RecipientsCsvAsync(batch.Id))));

        // what came back is with nobody
        await app.AsAsync(admin, sp => sp.GetRequiredService<ServiceOrderService>().SetStatusAsync(unnamed.Id, ServiceOrderStatus.InProgress));
        await app.DispatchAsync();
        Assert.DoesNotContain("Pension Seeblick", await ListAsync(), StringComparison.Ordinal);

        async Task<string> ListAsync() => Encoding.UTF8.GetString((await app.TraceAsync(admin, t => t.RecipientsCsvAsync(batch.Id)))!.Value.Content);

        async Task<ServiceOrderDto> OrderAsync(Guid? contact, decimal quantity) => await app.AsAsync(admin, async sp =>
        {
            var orders = sp.GetRequiredService<ServiceOrderService>();
            var made = await orders.SaveAsync(new ServiceOrderInput { Title = "Reinigung", ContactId = contact });
            await orders.AddItemAsync(made.Id, new ServiceOrderItemInput { Kind = ServiceItemKind.Material, Quantity = quantity, ItemId = item.Id });
            return await orders.SetStatusAsync(made.Id, ServiceOrderStatus.Done, "Gereinigt");
        });
    }

    [DatabaseFact]
    public async Task What_stays_in_the_house_is_in_no_recall()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 5m, Batch("L-1"));
        await app.AsAsync(admin, sp => sp.GetRequiredService<IStockBooking>()
            .BookAsync(new StockSource(ProductionNames.OrderRecord, Guid.CreateVersion7(), "FA-1"), "1", [new StockBookingLine(item.Id, -2m)]));
        await app.DispatchAsync();
        var batch = await app.BatchAsync(admin, item, "L-1");
        Assert.DoesNotContain("FA-1", Encoding.UTF8.GetString((await app.TraceAsync(admin, t => t.RecipientsCsvAsync(batch.Id)))!.Value.Content), StringComparison.Ordinal);
    }
}
