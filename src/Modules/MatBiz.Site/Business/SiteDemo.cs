using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Site.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the hotel of the confirmed order as a construction site that runs, with a finished sheet of the lobby and one of the bar somebody
/// still writes on. It makes no invoice (the figures of the demo stay as the other modules say); the one over half of the order counts as an earlier one.
/// </summary>
public sealed class SiteDemo(SiteService sites, MeasurementService sheets, IDocuments documents, ModuleSwitchService modules, IBizHost host) : IDemoData
{
    /// <summary>The key the site is remembered under.</summary>
    public const string SiteKey = "site.hotel";

    /// <summary>The key the test account's person id is remembered under (<c>AccountDemo</c> of the host).</summary>
    private const string AdminKey = "account.admin";

    public int Order => 295;

    public string Key => "site";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("contacts." + DemoContext.Klangwerk.FirstCustomer) is not { } hotel)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Site, withRequirements: true, ct);
        if ((await sites.ListAsync(ListRequest.Default, ct)).Total > 0
            || (await documents.ListAsync(new DocumentQuery(SalesDocuments.Order, Phase: DocumentPhase.Issued, ContactId: hotel), ct)).Items is not [var order, ..])
        {
            return;
        }

        var today = context.Today;
        var person = context.Find(AdminKey);
        var site = await sites.SaveAsync(
            await sites.FromOrderAsync(order.Id, ct) with { ManagerId = person, StartDate = today.AddDays(-12), RetentionPercent = 5m, RetentionDueDate = today.AddYears(5), PrivateCustomer = false, Notes = T("Notes") }, ct: ct);
        await sites.SetStatusAsync(site.Id, SiteStatus.Running, ct: ct);
        context.Remember(SiteKey, site.Id);

        var lines = (await documents.GetAsync(order.Id, ct))!.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var lobby = await sheets.SaveAsync(new MeasurementInput { SiteId = site.Id, Title = T("Lobby"), MeasureDate = today.AddDays(-4), PersonId = person }, ct: ct);

        // half of the order is billed by the demo of the invoices already: the lobby is further than that
        string[] measured = ["2 \u00d7 8", "2", "2 \u00d7 6,5 + 7"];
        foreach (var (line, formula) in lines.Zip(measured))
        {
            await sheets.AddLineAsync(lobby.Id, new MeasurementLineInput { OrderLineId = line.Id, Location = T("Lobby.Place"), Formula = formula }, ct);
        }

        await sheets.FinalizeAsync(lobby.Id, ct: ct);
        var bar = await sheets.SaveAsync(new MeasurementInput { SiteId = site.Id, Title = T("Bar"), MeasureDate = today, PersonId = person }, ct: ct);
        if (lines.Count > 0)
        {
            await sheets.AddLineAsync(bar.Id, new MeasurementLineInput { OrderLineId = lines[0].Id, Location = T("Bar.Place"), Formula = "3 + 2" }, ct);
        }
    }

    private string T(string key) => Text.In(host.Actor.Language, "site.Demo." + key);
}
