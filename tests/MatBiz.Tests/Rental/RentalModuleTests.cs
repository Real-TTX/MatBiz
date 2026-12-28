using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rental;

/// <summary>The module switched off with records in it, its tile, its events, the search and the demo (E-12).</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalModuleTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task Switching_off_hides_everything_and_keeps_the_data()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var unit = await app.UnitAsync(admin);
        var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, unit);
        using var client = app.ClientAs(admin);
        var contact = $"/contacts/Details?id={contract.ContactId}";
        Assert.Contains("href=\"/rental/Contracts", await client.TextAsync("/"), StringComparison.Ordinal);
        Assert.Contains("/rental/Contracts/Contact?id=", await client.TextAsync(contact), StringComparison.Ordinal);
        Assert.Superset(new HashSet<string?> { RentalModule.ContractsFeature, RentalModule.CalendarFeature }, await FeaturesAsync(client));
        Assert.NotNull(await TileAsync(admin));

        await app.SwitchAsync(company, ModuleIds.Rental, false);
        foreach (var page in new[]
                 {
                     "/rental/Contracts", $"/rental/Contracts/Details?id={contract.Id}", "/rental/Contracts/Edit", $"/rental/Contracts/Line?id={contract.Id}", $"/rental/Contracts/HandOut?id={contract.Id}",
                     $"/rental/Contracts/Return?id={contract.Id}", $"/rental/Contracts/Deposit?id={contract.Id}", $"/rental/Contracts/Bill?id={contract.Id}", $"/rental/Contracts/Cancel?id={contract.Id}",
                     $"/rental/Contracts/Contact?id={contract.ContactId}", "/rental/Units", $"/rental/Units/Details?id={unit.Id}", "/rental/Units/Edit", "/rental/Calendar",
                 })
        {
            using var gone = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal((page, HttpStatusCode.NotFound), (page, gone.StatusCode));
        }

        foreach (var page in new[] { "/", contact })
        {
            Assert.DoesNotContain("/rental/", await client.AssertPageAsync(page), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(await FeaturesAsync(client), f => f!.StartsWith("rental", StringComparison.Ordinal));
        await app.SwitchAsync(company, ModuleIds.Rental, true);
        Assert.Equal((RentalStatus.Out, 50m), ((await app.NowAsync(admin, contract)).Status, (await app.NowAsync(admin, contract)).Rent));
        Assert.Equal(0, (await app.NowAsync(admin, unit)).FreeToday);
    }

    [DatabaseFact]
    public async Task The_tile_shows_what_goes_and_comes_today()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var late = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        app.GoTo(RentalFactory.Today.AddDays(2));
        var today = await app.OutAsync(admin, 2, RentalCycle.AtEnd, await app.UnitAsync(admin));
        var leaves = await app.ReservedAsync(admin, 2, 4, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReservedAsync(admin, 3, 4, RentalCycle.AtEnd, await app.UnitAsync(admin));
        var rows = (await TileAsync(admin))!.List!.Rows;
        Assert.Equal(new[] { late.Id, today.Id, leaves.Id }.Order(), rows.Select(r => Guid.Parse(r.Href!.Split("id=")[1])).Order());
        Assert.Equal(TileTone.Warn, rows.Single(r => r.Href!.EndsWith(late.Id.ToString("D"), StringComparison.Ordinal)).PillTone);
        Assert.Null(await TileAsync(TestActors.Person(company, "contacts.read")));
    }

    [DatabaseFact]
    public async Task Events_say_what_happened_without_a_name_and_only_to_whom_may_know()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        await app.BillAsync(admin, contract);
        var sent = await app.DbAsync(admin, db => db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type.StartsWith("rental.")).OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync());
        Assert.Equal([RentalEvents.Reserved, RentalEvents.HandedOut, RentalEvents.Returned, RentalEvents.Billed], sent.Select(m => m.Type));
        Assert.All(sent, m => Assert.DoesNotContain("Elbblick", m.Payload, StringComparison.Ordinal));
        Assert.All(sent, m => Assert.Contains(contract.Number, m.Payload, StringComparison.Ordinal));

        // a webhook of somebody who may not bill hears nothing of what was billed
        Assert.Equal((true, true), await ToldAsync(admin));
        Assert.Equal((true, false), await ToldAsync(TestActors.Person(company, RentalModule.Read)));
        Assert.Equal((false, false), await ToldAsync(TestActors.Person(company, "contacts.read")));

        Task<(bool, bool)> ToldAsync(BizActor actor) => app.AsAsync(actor, sp =>
        {
            var catalog = sp.GetRequiredService<IEventCatalog>();
            return Task.FromResult((catalog.MayRead(RentalEvents.Returned), catalog.MayRead(RentalEvents.Billed)));
        });
    }

    [DatabaseFact]
    public async Task Records_are_found_by_those_who_may_read_them()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var unit = await app.UnitAsync(admin, u => u with { Name = "Hebeb\u00fchne", SerialNumber = "HB-9" });
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, unit);
        Assert.Equal((contract.Number, unit.Name), await NamesAsync(admin));
        Assert.Equal((null, null), await NamesAsync(TestActors.Person(company, "contacts.read")));
        Assert.Equal((null, null), await NamesAsync((await app.RentalCompanyAsync()).Admin));
        Assert.Equal(contract.Number, Assert.Single((await app.ContractsAsync(admin, c => c.ListAsync(new ListRequest { Search = "Hebeb\u00fchne" }))).Items).Number);

        Task<(string?, string?)> NamesAsync(BizActor actor) => app.AsAsync(actor, async sp =>
        {
            var links = sp.GetRequiredService<IRecordLinks>();
            return ((await links.FindAsync(new RecordRef(RentalNames.ContractRecord, contract.Id)))?.Title, (await links.FindAsync(new RecordRef(RentalNames.UnitRecord, unit.Id)))?.Title);
        });
    }

    [DatabaseFact]
    public async Task The_demo_has_contracts_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = await ListAsync();
        Assert.Equal([RentalStatus.Draft, RentalStatus.Reserved, RentalStatus.Out, RentalStatus.Returned], first.Select(c => c.Status).Order());
        Assert.All(first, c => Assert.True(c.Rent > 0m));
        await seeder.RunAsync();
        Assert.Equal(first.Select(c => (c.Id, c.Revision)), (await ListAsync()).Select(c => (c.Id, c.Revision)));

        async Task<IReadOnlyList<RentalContractDto>> ListAsync() => (await demo.AsAsync(admin, sp => sp.GetRequiredService<RentalContractService>().ListAsync(ListRequest.Default))).Items;
    }

    private Task<TileDto?> TileAsync(BizActor actor) => app.AsAsync(actor, async sp => (await sp.GetRequiredService<IHome>().LoadAsync()).Tiles.SingleOrDefault(t => t.Id == "rental.today"));

    private static async Task<HashSet<string?>> FeaturesAsync(HttpClient client) =>
        [.. (await client.GetJsonAsync<JsonElement>("/api/apps/v1/me")).GetProperty("features").EnumerateArray().Select(f => f.GetString())];
}
