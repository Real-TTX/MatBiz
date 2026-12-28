using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Rental;
using MatBiz.Rental;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Rental;

/// <summary>The API of the module (E-12): revisions, rights, the module switched off, and a contract from the draft to the invoice.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalApiTests(RentalFactory app)
{
    private const string Units = RentalFactory.RentalApi + "units";

    private const string Contracts = RentalFactory.RentalApi + "contracts";

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_state()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        await CheckAsync(Units, "name", new() { ["dayPrice"] = 10 });
        await CheckAsync(Contracts, "notes", new() { ["contactId"] = contact, ["fromDate"] = "2026-06-20", ["toDate"] = "2026-06-22" });

        async Task CheckAsync(string url, string field, Dictionary<string, object> body)
        {
            var id = Guid.CreateVersion7();
            var input = new Dictionary<string, object>(body) { ["id"] = id, [field] = "Eins" };
            long revision;
            using (var post = await client.PostJsonAsync(url, input))
            {
                Assert.Equal(HttpStatusCode.Created, post.StatusCode);
                revision = (await post.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
            }

            using (var again = await client.PostJsonAsync(url, input))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            }

            using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{url}/{id}", new Dictionary<string, object>(body) { [field] = "Zwei", ["revision"] = revision }))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            }

            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Delete })
            {
                using var stale = await client.SendJsonAsync(method, $"{url}/{id}", new Dictionary<string, object>(body) { [field] = "Alt", ["revision"] = revision });
                Assert.Equal((method, HttpStatusCode.Conflict), (method, stale.StatusCode));
                Assert.Equal("Zwei", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetProperty(field).GetString());
            }
        }
    }

    [DatabaseFact]
    public async Task A_contract_goes_from_the_draft_to_the_invoice()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var unit = await app.UnitAsync(admin);
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        var id = Guid.CreateVersion7();
        using (var post = await client.PostJsonAsync(Contracts, new { id, contactId = contact, fromDate = "2026-06-15", toDate = "2026-06-16" }))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        }

        var line = await StepAsync("lines", new { unitId = unit.Id });
        var lineId = line.GetProperty("lines")[0].GetProperty("id").GetGuid();
        Assert.Equal("Reserved", (await StepAsync("reserve", new { revision = line.GetProperty("revision").GetInt64() })).GetProperty("status").GetString());
        Assert.Equal(0, (await client.GetJsonAsync<JsonElement>(RentalFactory.RentalApi + "availability?from=2026-06-16&to=2026-06-20")).GetProperty("units")[0].GetProperty("free").GetInt32());
        Assert.Equal(100m, (await StepAsync("deposits", new { kind = "Received", amount = 100 })).GetProperty("heldDeposit").GetDecimal());
        Assert.Equal("Out", (await StepAsync("hand-out", new { })).GetProperty("status").GetString());
        Assert.Equal((0, 0), await SummaryAsync());

        // two pages open: the other one sends the revision from before
        using (var stale = await client.PostJsonAsync($"{Contracts}/{id}/return", new { revision = 1 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        var back = await StepAsync("return", new { chargeUntil = "2026-06-15", lines = new[] { new { lineId, state = "Damaged", note = "Riss" } } });
        Assert.Equal(("Returned", 50m), (back.GetProperty("status").GetString(), back.GetProperty("rent").GetDecimal()));
        Assert.Equal((0, 1), await SummaryAsync());
        Assert.Equal(50m, (await client.GetJsonAsync<JsonElement>(RentalFactory.RentalApi + "due"))[0].GetProperty("amount").GetDecimal());
        foreach (var existing in new[] { false, true })
        {
            Assert.Equal(existing, (await StepAsync("bill", new { })).GetProperty("existing").GetBoolean());
        }

        await StepAsync("deposits", new { kind = "Refunded", amount = 100 });
        Assert.Equal("Closed", (await StepAsync("close", new { })).GetProperty("status").GetString());

        async Task<JsonElement> StepAsync(string step, object body)
        {
            using var response = await client.PostJsonAsync($"{Contracts}/{id}/{step}", body);
            Assert.True(response.StatusCode == HttpStatusCode.OK, step + ": " + await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        async Task<(int, int)> SummaryAsync()
        {
            var summary = await client.GetJsonAsync<JsonElement>(RentalFactory.RentalApi + "summary");
            return (summary.GetProperty("late").GetInt32(), summary.GetProperty("due").GetInt32());
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_nothing_changes()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var unit = await app.UnitAsync(admin);
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, unit);
        using var reader = app.ClientAs(TestActors.Person(company, RentalModule.Read));
        Assert.Equal(contract.Number, (await reader.GetJsonAsync<JsonElement>($"{Contracts}/{contract.Id}")).GetProperty("number").GetString());
        await RefusedAsync(reader, HttpMethod.Put, $"{Units}/{unit.Id}");
        await RefusedAsync(reader, HttpMethod.Delete, $"{Units}/{unit.Id}");
        await RefusedAsync(reader, HttpMethod.Put, $"{Contracts}/{contract.Id}");
        await RefusedAsync(reader, HttpMethod.Get, RentalFactory.RentalApi + "due");
        foreach (var step in new[] { "reserve", "hand-out", "return", "cancel", "close", "deposits", "bill", "lines" })
        {
            await RefusedAsync(reader, HttpMethod.Post, $"{Contracts}/{contract.Id}/{step}");
        }

        // whoever hands out sets no prices and writes no invoices
        using var writer = app.ClientAs(TestActors.Person(company, RentalModule.Read, RentalModule.Write));
        await RefusedAsync(writer, HttpMethod.Post, Units);
        await RefusedAsync(writer, HttpMethod.Post, $"{Contracts}/{contract.Id}/bill");
        using var stranger = app.ClientAs(TestActors.Person(company, "contacts.read"));
        foreach (var url in new[] { Units, Contracts, $"{Contracts}/{contract.Id}", RentalFactory.RentalApi + "summary", RentalFactory.RentalApi + "availability?from=2026-06-15&to=2026-06-16" })
        {
            await RefusedAsync(stranger, HttpMethod.Get, url);
        }

        Assert.Equal(contract.Revision, (await app.NowAsync(admin, contract)).Revision);

        // another company has neither
        var (_, other) = await app.RentalCompanyAsync();
        using var elsewhere = app.ClientAs(other);
        foreach (var url in new[] { $"{Units}/{unit.Id}", $"{Contracts}/{contract.Id}" })
        {
            using var hidden = await elsewhere.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        using var foreign = await elsewhere.PostJsonAsync($"{Contracts}/{contract.Id}/hand-out", new { });
        Assert.NotEqual(HttpStatusCode.OK, foreign.StatusCode);

        static async Task RefusedAsync(HttpClient client, HttpMethod method, string url)
        {
            using var response = method == HttpMethod.Get ? await client.GetAsync(new Uri(url, UriKind.Relative)) : await client.SendJsonAsync(method, url, new { });
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {url}: {response.StatusCode}");
        }
    }

    [DatabaseFact]
    public async Task With_the_module_off_the_api_says_so()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.SwitchAsync(company, ModuleIds.Rental, false);
        using var client = app.ClientAs(admin);
        foreach (var url in new[] { $"{Contracts}/{contract.Id}", Contracts, Units, RentalFactory.RentalApi + "summary" })
        {
            using var off = await client.GetAsync(new Uri(url, UriKind.Relative));
            await ClientKit.ProblemAsync(off, HttpStatusCode.NotFound, "module_off");
        }
    }
}
