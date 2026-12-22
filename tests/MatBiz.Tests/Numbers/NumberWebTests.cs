using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Numbers;

/// <summary>The API (<see cref="NumbersApi"/>, mounted by <see cref="NumbersFactory"/> as K-16 will) and the pages <c>/Settings/Numbers</c>.</summary>
[Collection(NumbersCollection.Name)]
public sealed class NumberWebTests(NumbersFactory app)
{
    [Fact]
    public void The_api_maps_the_three_endpoints_and_none_that_hands_out_a_number()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<NumberRangeService>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        NumbersApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["GET /api/apps/v1/numbers", "GET /api/apps/v1/numbers/{key}", "PUT /api/apps/v1/numbers/{key}"], routes);
    }

    [DatabaseFact]
    public async Task The_api_answers_403_without_the_right_and_409_for_an_old_revision()
    {
        var company = NumbersFactory.NewCompany();
        var client = app.ClientAs(TestActors.Person(company, KernelRights.NumbersManage));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        var list = await client.GetJsonAsync<List<NumberRangeDto>>("/api/apps/v1/numbers");
        Assert.Contains(list, r => r.Key == TallyModule.Slip && r.Next == "T-2026-0001");
        Assert.Equal("P-00001", (await client.GetJsonAsync<NumberRangeDto>("/api/apps/v1/numbers/tally.plain")).Next);
        using (var missing = await client.GetAsync(new Uri("/api/apps/v1/numbers/tally.nothing", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        // a member without the right reads, but does not change
        var reader = app.ClientAs(TestActors.Person(company));
        Assert.NotEmpty(await reader.GetJsonAsync<List<NumberRangeDto>>("/api/apps/v1/numbers"));
        using (var forbidden = await reader.PutAsJsonAsync(Url(TallyModule.Slip), new NumberRangeInput("X-{NNNN}"), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal("forbidden", (await forbidden.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        using (var first = await client.PutAsJsonAsync(Url(TallyModule.Slip), new NumberRangeInput("X-{YYYY}-{NNNN}"), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(1L, (await first.Content.ReadFromJsonAsync<NumberRangeDto>(PageKit.Json))!.Revision);
        }

        using (var second = await client.PutAsJsonAsync(Url(TallyModule.Slip, 1), new NumberRangeInput("Y-{YYYY}-{NNNN}", 7), PageKit.Json))
        {
            var range = (await second.Content.ReadFromJsonAsync<NumberRangeDto>(PageKit.Json))!;
            Assert.Equal((2L, "Y-2026-0007"), (range.Revision!.Value, range.Next));
        }

        using (var stale = await client.PutAsJsonAsync(Url(TallyModule.Slip, 1), new NumberRangeInput("Z-{YYYY}-{NNNN}"), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var problem = await stale.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("conflict", 2L), (problem.GetProperty("code").GetString(), problem.GetProperty("currentRevision").GetInt64()));
        }

        using (var bad = await client.PutAsJsonAsync(Url(TallyModule.Slip, 2), new NumberRangeInput("Z-{Q}-{NNNN}"), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
            var problem = await bad.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("invalid", "Pattern"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }
    }

    [DatabaseFact]
    public async Task The_pages_list_the_ranges_show_an_example_and_save_a_pattern()
    {
        var company = await app.CreateCompanyAsync("Nummern " + Guid.NewGuid().ToString("N")[..6]);
        var person = TestActors.Person(company.Id, KernelRights.NumbersManage);
        await app.TakeAsync(person, TallyModule.Slip, new DateOnly(2026, 6, 15));
        var client = app.ClientAs(person);

        // the list: name, module, pattern and next number, with a label on every cell for the phone
        var list = await client.AssertPageAsync("/Settings/Numbers", "Nummernkreise");
        Assert.Contains("T-{YYYY}-{NNNN}", list, StringComparison.Ordinal);
        Assert.Contains("T-2026-0002", list, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Numbers/Edit?key=tally.slip\"", list, StringComparison.Ordinal);
        foreach (var label in new[] { "Name", "Modul", "Muster", "N\u00e4chste Nummer" })
        {
            Assert.Contains($"data-label=\"{label}\"", list, StringComparison.Ordinal);
        }

        // the form: the example of today, the script that follows the typing, "go on at"
        var edit = await client.AssertPageAsync("/Settings/Numbers/Edit?key=tally.slip");
        Assert.Contains("Beispiel f\u00fcr heute", edit, StringComparison.Ordinal);
        Assert.Contains("data-number-example=\"/Settings/Numbers/Edit?handler=Example&key=tally.slip\"", edit, StringComparison.Ordinal);
        Assert.Contains("/_content/MatBiz.Web/js/numbers.js", edit, StringComparison.Ordinal);
        Assert.Contains("name=\"Next\"", edit, StringComparison.Ordinal);
        using (var script = await app.NewClient().GetAsync(new Uri("/_content/MatBiz.Web/js/numbers.js", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        }

        var example = await client.GetJsonAsync<NumberExampleDto>("/Settings/Numbers/Edit?handler=Example&key=tally.slip&pattern=" + Uri.EscapeDataString("R-{NNN}"));
        Assert.Equal(new NumberExampleDto("R-001", null, true), example);
        var wrong = await client.GetJsonAsync<NumberExampleDto>("/Settings/Numbers/Edit?handler=Example&key=tally.slip&pattern=" + Uri.EscapeDataString("R-{Q}-{NNN}"));
        Assert.Equal((null, "Unbekannter Platzhalter. Erlaubt sind {YYYY}, {YY}, {MM} und {NNNN}."), (wrong.Example, wrong.Problem));

        // a wrong pattern says so at the field, a good one is saved
        using (var bad = await client.PostFormAsync("/Settings/Numbers/Edit?key=tally.slip", new Dictionary<string, string> { ["Key"] = "tally.slip", ["Pattern"] = "R-{YYYY}" }))
        {
            Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
            Assert.Contains("Das Muster braucht genau einen Z\u00e4hler", WebUtility.HtmlDecode(await bad.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync("/Settings/Numbers/Edit?key=tally.slip", new Dictionary<string, string> { ["Key"] = "tally.slip", ["Pattern"] = "R-{YYYY}-{NNN}" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal("/Settings/Numbers", saved.Headers.Location?.OriginalString);
        }

        // a pattern of another period stays on the page; "go on at" continues it
        using (var period = await client.PostFormAsync("/Settings/Numbers/Edit?key=tally.slip", new Dictionary<string, string> { ["Key"] = "tally.slip", ["Pattern"] = "R-{NNNNN}", ["Revision"] = "1" }))
        {
            Assert.Equal("/Settings/Numbers/Edit?key=tally.slip", period.Headers.Location?.OriginalString);
        }

        using (var next = await client.PostFormAsync("/Settings/Numbers/Edit?key=tally.slip", new Dictionary<string, string> { ["Key"] = "tally.slip", ["Pattern"] = "R-{NNNNN}", ["Next"] = "500", ["Revision"] = "2" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
        }

        Assert.Contains("R-00500", await client.TextAsync("/Settings/Numbers"), StringComparison.Ordinal);

        // the way back to the default
        Assert.Contains("Standard wiederherstellen", await client.TextAsync("/Settings/Numbers/Edit?key=tally.slip"), StringComparison.Ordinal);
        using (var reset = await client.PostFormAsync("/Settings/Numbers/Edit?key=tally.slip", new Dictionary<string, string> { ["Key"] = "tally.slip", ["Revision"] = "2" }, "/Settings/Numbers/Edit?handler=Reset&key=tally.slip"))
        {
            Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        }

        Assert.Contains("T-2026-0002", await client.TextAsync("/Settings/Numbers"), StringComparison.Ordinal);

        // without the right 403, an unknown range 404
        using (var forbidden = await app.ClientAs(TestActors.Person(company.Id)).GetAsync(new Uri("/Settings/Numbers", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var unknown = await client.GetAsync(new Uri("/Settings/Numbers/Edit?key=tally.nothing", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
    }

    private static Uri Url(string key, long? revision = null) =>
        new($"/api/apps/v1/numbers/{key}" + (revision is { } r ? $"?revision={r}" : string.Empty), UriKind.Relative);
}
