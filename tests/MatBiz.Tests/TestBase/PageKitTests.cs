using System.Net;
using MatBiz.Contracts.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.TestBase;

/// <summary>The helpers for pages and the API, against the pages that exist so far.</summary>
[Collection(AppCollection.Name)]
public sealed class PageKitTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_pages_so_far_are_whole()
    {
        var client = app.NewClient();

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
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.NewClient().TokenAsync("/sample"));
    }

    [DatabaseFact]
    public async Task The_api_reads_as_json()
    {
        var client = app.ApiClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var notes = await client.GetJsonAsync<List<SampleNoteDto>>("/api/apps/v1/sample/notes");
        using var post = await client.PostJsonAsync("/api/apps/v1/sample/notes", new { title = "x" });

        Assert.Equal("First note", notes[0].Title);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
    }
}
