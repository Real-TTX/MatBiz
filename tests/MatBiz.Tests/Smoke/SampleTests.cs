using System.Net;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Smoke;

/// <summary>The sample module: page and API through the same service, in German and English, and gone while the module is off.</summary>
public sealed class SampleTests
{
    [DatabaseFact]
    public async Task The_page_creates_changes_and_deletes_a_note()
    {
        await using var app = new BizFactory();
        var client = app.ClientAs(TestActors.Admin(41));

        // create
        using (var created = await client.PostFormAsync("/sample/Edit", new Dictionary<string, string> { ["Title"] = "Einkauf", ["Body"] = "Milch" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        }

        var note = Assert.Single((await client.GetJsonAsync<PageResult<SampleNoteDto>>("/api/apps/v1/sample/notes")).Items);
        Assert.Equal(("Einkauf", "Milch", 1L), (note.Title, note.Body, note.Revision));
        var list = await client.AssertPageAsync("/sample", "Beispielnotizen");
        Assert.Contains($"<a href=\"/sample/Edit?id={note.Id}\">Einkauf</a>", list, StringComparison.Ordinal);

        // change, with the revision the form showed
        var edit = $"/sample/Edit?id={note.Id}";
        var form = await client.TextAsync(edit);
        Assert.Contains("value=\"Einkauf\"", form, StringComparison.Ordinal);
        Assert.Contains("Milch</textarea>", form, StringComparison.Ordinal);
        using (var changed = await client.PostFormAsync(edit, Form(note.Id, "Einkauf am Samstag", "Brot", revision: 1)))
        {
            Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        }

        var after = await client.GetJsonAsync<SampleNoteDto>($"/api/apps/v1/sample/notes/{note.Id}");
        Assert.Equal(("Einkauf am Samstag", "Brot", 2L), (after.Title, after.Body, after.Revision));

        // an old revision is a conflict on the page, and an empty title says so at the field
        using (var stale = await client.PostFormAsync(edit, Form(note.Id, "Alt", "Alt", revision: 1)))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
            Assert.Contains("Jemand hat das inzwischen geändert.", WebUtility.HtmlDecode(await stale.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var empty = await client.PostFormAsync(edit, Form(note.Id, " ", "Alt", revision: 2)))
        {
            Assert.Contains("Bitte einen Titel eingeben.", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // delete
        using (var deleted = await client.PostFormAsync(edit, Form(note.Id, "Einkauf am Samstag", "Brot", revision: 2), edit + "&handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        Assert.Empty((await client.GetJsonAsync<PageResult<SampleNoteDto>>("/api/apps/v1/sample/notes")).Items);
        using var gone = await client.GetAsync(new Uri($"/api/apps/v1/sample/notes/{note.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Contains("Noch keine Notizen", await client.AssertPageAsync("/sample"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_pages_speak_english_when_asked()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        var client = admin.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var list = await client.GetStringAsync(new Uri("/sample", UriKind.Relative));
        var edit = await client.GetStringAsync(new Uri("/sample/Edit", UriKind.Relative));

        Assert.Contains("Sample notes", list, StringComparison.Ordinal);
        Assert.Contains("No notes yet", list, StringComparison.Ordinal);
        Assert.Contains("New note", edit, StringComparison.Ordinal);
        Assert.Contains("Create", edit, StringComparison.Ordinal);
        Assert.DoesNotContain("Beispielnotizen", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_company_there_are_no_notes_and_no_database_is_asked()
    {
        // an administrator without a company passes the sign-in and the right (K-04); the service answers nothing without asking the database
        await using var app = new TestApp(db: null, sample: true);

        var notes = await app.As(Acting.Admin).CreateClient().GetStringAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative));

        Assert.Equal("""{"items":[],"total":0,"matching":0,"page":1,"pageSize":20,"pages":1}""", notes);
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

    private static Dictionary<string, string> Form(Guid id, string title, string body, long revision) => new()
    {
        ["Id"] = id.ToString(),
        ["Title"] = title,
        ["Body"] = body,
        ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
