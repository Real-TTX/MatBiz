using System.Net;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sample;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>The search and the records in the client API (K-13, <c>RecordsApi</c>): the same services as the pages.</summary>
[Collection(RecordsCollection.Name)]
public sealed class RecordsApiTests(RecordsFactory app)
{
    [DatabaseFact]
    public async Task The_api_searches_names_the_kinds_and_tells_about_a_record()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var thing = app.Store.Add(company, FindOneModule.Type, "Poller", "am Kai");
        app.Store.Add(company, FindTwoModule.Type, "Pollerkette");
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Poller streichen", null), null));
        var client = app.ClientAs(admin);

        var search = await client.GetJsonAsync<SearchResultDto>("/api/apps/v1/search?q=poller");
        Assert.Equal([FindOneModule.Type, FindTwoModule.Type, SampleModule.NoteType], search.Groups.Select(g => g.Type));
        Assert.Equal(thing, search.Groups[0].Items[0].Record);
        Assert.Empty((await client.GetJsonAsync<SearchResultDto>("/api/apps/v1/search?q=p")).Groups);

        var types = await client.GetJsonAsync<List<RecordTypeDto>>("/api/apps/v1/records");
        // the kernel's kind of K-17 (a task) comes first
        Assert.Equal(["kernel.todo", FindOneModule.Type, FindTwoModule.Type, SampleModule.NoteType], ProductModules.Without(types.Select(t => t.Type)));

        var parts = await client.GetJsonAsync<List<RecordSummaryDto>>("/api/apps/v1/records/findtwo.part?q=pol&max=5");
        Assert.Equal("Pollerkette", Assert.Single(parts).Title);

        var one = await client.GetJsonAsync<RecordSummaryDto>($"/api/apps/v1/records/findone.thing/{thing.Id}");
        Assert.Equal(new RecordSummaryDto(thing, "Poller", "am Kai", "box", "/findone/Things?id=" + thing.Id.ToString("D")), one);

        var tabs = await client.GetJsonAsync<List<RecordTabDto>>($"/api/apps/v1/records/sample.note/{note.Id}/tabs");
        Assert.Equal([FindOneModule.TabKey, "findtwo.parts"], tabs.Select(t => t.Key));
        var actions = await client.GetJsonAsync<List<RecordActionDto>>($"/api/apps/v1/records/sample.note/{note.Id}/actions");
        Assert.Equal(["findone.copy", "findtwo.part"], actions.Select(a => a.Key));

        // a kind nobody knows, a record that is not there or of another company: 404
        foreach (var url in new[]
                 {
                     "/api/apps/v1/records/nothing.here?q=pol",
                     $"/api/apps/v1/records/findone.thing/{Guid.NewGuid()}",
                     $"/api/apps/v1/records/sample.note/{Guid.NewGuid()}/tabs",
                 })
        {
            using var missing = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using var foreign = await app.ClientAs(TestActors.Admin(RecordsFactory.NewCompany())).GetAsync(new Uri($"/api/apps/v1/records/findone.thing/{thing.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [DatabaseFact]
    public async Task Without_a_sign_in_the_search_answers_401()
    {
        using var nobody = app.ApiClient();
        foreach (var url in new[] { "/api/apps/v1/search?q=poller", "/api/apps/v1/records" })
        {
            using var call = await nobody.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Unauthorized, call.StatusCode);
        }
    }
}
