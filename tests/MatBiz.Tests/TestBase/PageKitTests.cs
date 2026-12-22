using System.Net;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sample;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.TestBase;

/// <summary>The helpers for pages and the API, against the pages that exist so far.</summary>
[Collection(AppCollection.Name)]
public sealed class PageKitTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_pages_so_far_are_whole()
    {
        // a person without a company: the pages need a sign-in (K-03) and the right of the sample (K-04)
        var client = app.ClientAs(TestActors.Member(7_778, SampleModule.NotesRead));

        await client.AssertPageAsync("/", "MatBiz");
        var sample = await client.AssertPageAsync("/sample");

        Assert.Contains("Beispielnotizen", sample, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_page_that_is_not_there_fails_the_check()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => app.NewClient().AssertPageAsync("/no-such-page"));
    }

    [DatabaseFact]
    public async Task A_page_without_a_form_has_no_token()
    {
        // every page in the frame carries the forms of the account block (K-11): an answer without the frame has none
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.ClientAs(TestActors.Member(7_779, SampleModule.NotesRead)).TokenAsync("/api/health"));
    }

    [DatabaseFact]
    public async Task The_api_reads_as_json()
    {
        var admin = TestActors.Admin(Random.Shared.NextInt64(1_000_000, long.MaxValue / 2));
        await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "First note", null), null));

        var notes = (await app.ClientAs(admin).GetJsonAsync<PageResult<SampleNoteDto>>("/api/apps/v1/sample/notes")).Items;
        using var post = await app.ApiClient().PostJsonAsync("/api/apps/v1/sample/notes", new { title = "x" });

        Assert.Equal("First note", Assert.Single(notes).Title);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
    }
}
