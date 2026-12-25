using MatBill.Domain.Billing;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Subscriptions.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the maintenance of a hotel with a contract over a year, the streaming of a caf\u00e9 every month, a quarterly
/// service that is paused. All of them run in the days to come, so that a demo that stands does not make invoices at its first minute.
/// </summary>
public sealed class SubscriptionsDemo(SubscriptionService subscriptions, ModuleSwitchService modules, IItemReader items, IBizHost host) : IDemoData
{
    /// <summary>The key the contract of the hotel is remembered under.</summary>
    public const string ContractKey = "subscriptions.contract";

    public int Order => 270;

    public string Key => "subscriptions";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("contacts." + DemoContext.Klangwerk.FirstCustomer) is not { } hotel)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Subscriptions, withRequirements: true, ct);
        if ((await subscriptions.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        // an item the demo did not make is left out: the line is free text then
        var work = (await items.SearchAsync("L-00004", 5, ct: ct)).FirstOrDefault(i => i.Number == "L-00004");
        DocumentLineInput Line(string text, decimal quantity, string unit, decimal price, bool item = false) => new()
        {
            ItemId = item ? work?.AppId : null,
            ItemNumber = item ? work?.Number : null,
            Name = T(text),
            Quantity = quantity,
            Unit = T(unit),
            UnitPrice = price,
            RateClass = "standard",
        };

        var contract = await subscriptions.SaveAsync(
            new SubscriptionInput
            {
                Name = T("Maintenance"),
                ContactId = hotel,
                Interval = RecurrenceInterval.Monthly,
                StartDate = context.Today.AddDays(12),
                Start = true,
                AutoIssue = true,
                Title = T("Maintenance.Title"),
                IntroText = T("Maintenance.Intro"),
                ContractNumber = "V-2026-014",
                MinimumTermMonths = 12,
                RenewalMonths = 12,
                NoticeDays = 90,
                Lines = [Line("Maintenance.Line", 1m, "Unit.Month", 189m), Line("Maintenance.Work", 2m, "Unit.Hour", 79m, item: true)],
            },
            null,
            ct);
        context.Remember(ContractKey, contract.Id);

        if (context.FindAppId("contacts.Caf\u00e9 Elbblick") is { } cafe)
        {
            await subscriptions.SaveAsync(
                new SubscriptionInput
                {
                    Name = T("Music"), ContactId = cafe, StartDate = context.Today.AddDays(20), Start = true, AutoIssue = true, Title = T("Music"), Lines = [Line("Music.Line", 1m, "Unit.Month", 49.90m)],
                },
                null,
                ct);
        }

        if (context.FindAppId("contacts.Plattenladen Ottensen") is { } shop)
        {
            await subscriptions.SaveAsync(
                new SubscriptionInput
                {
                    Name = T("Service"), ContactId = shop, Interval = RecurrenceInterval.Quarterly, StartDate = context.Today.AddDays(35), AutoIssue = false, Title = T("Service"),
                    Lines = [Line("Service.Line", 1m, "Unit.Piece", 120m)],
                },
                null,
                ct);
        }
    }

    private string T(string key) => Text.In(host.Actor.Language, "subscriptions.Demo." + key);
}
