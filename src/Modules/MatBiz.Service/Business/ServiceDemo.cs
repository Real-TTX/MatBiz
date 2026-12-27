using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Service.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the sound systems of a hotel and a caf\u00e9 with their maintenance (one overdue, one due soon, one far away), a repair that runs, one
/// that is done and waits for its invoice, and one nobody took yet. The material is only described, so the stock of the demo stays as its own data says.
/// </summary>
public sealed class ServiceDemo(AssetService assets, ServiceOrderService orders, ModuleSwitchService modules, IBizHost host) : IDemoData
{
    /// <summary>The key the order that is done is remembered under.</summary>
    public const string DoneKey = "service.done";

    /// <summary>The key the test account's person id is remembered under (<c>AccountDemo</c> of the host).</summary>
    private const string AdminKey = "account.admin";

    public int Order => 290;

    public string Key => "service";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("contacts." + DemoContext.Klangwerk.FirstCustomer) is not { } hotel)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Service, withRequirements: true, ct);
        if ((await assets.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var today = context.Today;
        var person = context.Find(AdminKey);
        var hall = await assets.SaveAsync(
            new AssetInput
            {
                Name = T("Hall"), SerialNumber = "KW-ELA-20418", ContactId = hotel, Location = T("Hall.Place"), InstalledOn = today.AddMonths(-19), IntervalMonths = 12, LastMaintenance = today.AddMonths(-12).AddDays(-9),
                Notes = T("Hall.Notes"),
            },
            ct: ct);
        await assets.SaveAsync(
            new AssetInput { Name = T("Lobby"), SerialNumber = "KW-ST-1177", ContactId = hotel, Location = T("Lobby.Place"), InstalledOn = today.AddMonths(-5), IntervalMonths = 24 }, ct: ct);
        var cafe = context.FindAppId("contacts.Caf\u00e9 Elbblick") is { } guest
            ? await assets.SaveAsync(
                new AssetInput { Name = T("Cafe"), SerialNumber = "RX-90233", ContactId = guest, Location = T("Cafe.Place"), InstalledOn = today.AddMonths(-6).AddDays(12), IntervalMonths = 6 }, ct: ct)
            : null;

        Task Book(ServiceOrderDto order, int daysAgo, ServiceItemKind kind, decimal quantity, decimal price, string text) => orders.AddItemAsync(
            order.Id,
            new ServiceOrderItemInput { Kind = kind, WorkDate = today.AddDays(-daysAgo), Quantity = quantity, UnitPrice = price, Description = T(text), PersonId = kind == ServiceItemKind.Labor ? person : null },
            ct);

        var done = await orders.SaveAsync(
            new ServiceOrderInput { Title = T("Done"), Kind = ServiceOrderKind.Repair, AssetId = hall.Id, TechnicianId = person, ScheduledDate = today.AddDays(-3), Description = T("Done.Text") }, ct: ct);
        await Book(done, 3, ServiceItemKind.Labor, 2.5m, 80m, "Done.Work");
        await Book(done, 3, ServiceItemKind.Material, 2m, 24.90m, "Done.Material");
        await orders.SetStatusAsync(done.Id, ServiceOrderStatus.Done, T("Done.Resolution"), ct: ct);
        context.Remember(DoneKey, done.Id);

        var running = await orders.SaveAsync(
            new ServiceOrderInput
            {
                Title = T("Running"), Kind = ServiceOrderKind.Repair, Priority = ServicePriority.High, AssetId = cafe?.Id, ContactId = cafe is null ? hotel : null, TechnicianId = person, ScheduledDate = today,
                Description = T("Running.Text"),
            },
            ct: ct);
        await orders.SetStatusAsync(running.Id, ServiceOrderStatus.InProgress, ct: ct);
        await Book(running, 0, ServiceItemKind.Labor, 1.25m, 80m, "Running.Work");

        if (context.FindAppId("contacts.Plattenladen Ottensen") is { } records)
        {
            await orders.SaveAsync(new ServiceOrderInput { Title = T("New"), Kind = ServiceOrderKind.Installation, ContactId = records, Description = T("New.Text") }, ct: ct);
        }
    }

    private string T(string key) => Text.In(host.Actor.Language, "service.Demo." + key);
}
