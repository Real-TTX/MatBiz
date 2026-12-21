using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Smoke;

/// <summary>The sample module: page and API through the same service, in German and English, and gone while the module is off.</summary>
public sealed class SampleTests
{
    [Fact]
    public async Task The_page_shows_both_notes_in_german()
    {
        await using var app = new TestApp(db: null, sample: true);

        var html = await app.CreateClient().GetStringAsync(new Uri("/sample", UriKind.Relative));

        Assert.Contains("Beispielnotizen", html, StringComparison.Ordinal);
        Assert.Contains("Erste Notiz", html, StringComparison.Ordinal);
        Assert.Contains("Zweite Notiz", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_page_speaks_english_when_asked()
    {
        await using var app = new TestApp(db: null, sample: true);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var html = await client.GetStringAsync(new Uri("/sample", UriKind.Relative));

        Assert.Contains("Sample notes", html, StringComparison.Ordinal);
        Assert.Contains("First note", html, StringComparison.Ordinal);
        Assert.Contains("Second note", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Erste Notiz", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_api_returns_the_notes()
    {
        await using var app = new TestApp(db: null, sample: true);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var notes = await client.GetFromJsonAsync<List<SampleNoteDto>>(new Uri("/api/apps/v1/sample/notes", UriKind.Relative));

        Assert.NotNull(notes);
        Assert.Equal(["First note", "Second note"], notes.Select(n => n.Title));
    }

    [Fact]
    public async Task Without_the_module_page_and_api_answer_404()
    {
        await using var app = new TestApp(db: null, sample: false);
        var client = app.CreateClient();

        using var page = await client.GetAsync(new Uri("/sample", UriKind.Relative));
        using var api = await client.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
    }
}
