using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Fields;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>
/// The pages of K-13: the note of the sample with the tab and the action of other modules, the page of the tab findone adds, the page
/// <c>/Search</c> with its answers for the header bar and the pickers, and the title a reference field gets from its record.
/// </summary>
[Collection(RecordsCollection.Name)]
public sealed class RecordPageTests(RecordsFactory app)
{
    [DatabaseFact]
    public async Task A_note_shows_the_tabs_and_actions_of_other_modules_and_their_tab_draws_its_head()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Lieferung Hafen", "Kai 4"), null));
        var client = app.ClientAs(admin);
        var noteHref = "/sample/Edit?id=" + note.Id.ToString("D");

        // the note: its own tab (active), then findone's (with its count) and findtwo's; findone's action posts with a question, findtwo's is a link
        var page = await client.AssertPageAsync(noteHref);
        var tabs = Between(page, "<nav class=\"mat-tabs\"", "</nav>");
        Assert.Contains($"href=\"{noteHref}\"", tabs, StringComparison.Ordinal);
        Assert.True(tabs.IndexOf(noteHref, StringComparison.Ordinal) < tabs.IndexOf("/findone/Tab?id=", StringComparison.Ordinal));
        Assert.True(tabs.IndexOf("/findone/Tab?id=", StringComparison.Ordinal) < tabs.IndexOf("/findtwo/Parts?note=", StringComparison.Ordinal));
        Assert.Matches("class=\"mat-tab is-active\"[^>]*href=\"/sample/Edit|href=\"/sample/Edit[^\"]*\"[^>]*class=\"mat-tab is-active\"", tabs);
        Assert.Contains("<span class=\"mat-badge mat-badge--soft\">3</span>", tabs, StringComparison.Ordinal);

        var actions = Between(page, "<div class=\"mat-btn-row mat-btn-row--plain\" data-record-actions>", "</div>");
        var form = Between(actions, "<form method=\"post\" action=\"/findone/Copy?id=" + note.Id, "</form>");
        Assert.Contains("name=\"__RequestVerificationToken\"", form, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-btn mat-btn--primary\" data-action=\"findone.copy\" data-confirm=\"Wirklich kopieren?\"", form, StringComparison.Ordinal);
        Assert.Contains($"<a class=\"mat-btn mat-btn--secondary\" href=\"/findtwo/Parts/New?note={note.Id}\" data-action=\"findtwo.part\">", actions, StringComparison.Ordinal);

        // the page of findone's tab: the note's title and kind, its tab bar with this tab marked and the way back to the note
        var tab = await client.AssertPageAsync("/findone/Tab?id=" + note.Id);
        Assert.Contains("<h1>Lieferung Hafen</h1>", tab, StringComparison.Ordinal);
        Assert.Contains("<p class=\"mat-page__sub\">Notiz · Kai 4</p>", tab, StringComparison.Ordinal);
        Assert.Contains("id=\"findone-tab\"", tab, StringComparison.Ordinal);
        var bar = Between(tab, "<nav class=\"mat-tabs\"", "</nav>");
        Assert.Contains($"href=\"{noteHref}\"", bar, StringComparison.Ordinal);
        Assert.Matches("class=\"mat-tab is-active\"[^>]*href=\"/findone/Tab|href=\"/findone/Tab[^\"]*\"[^>]*class=\"mat-tab is-active\"", bar);

        // a note that is not there, of another company, or a module that is off: 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/findone/Tab?id=" + Guid.NewGuid(), UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ClientAs(TestActors.Admin(RecordsFactory.NewCompany())).GetAsync(new Uri("/findone/Tab?id=" + note.Id, UriKind.Relative))).StatusCode);
        await app.WhileOffAsync(company, FindOneModule.ModuleKey, async () =>
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/findone/Tab?id=" + note.Id, UriKind.Relative))).StatusCode);
            Assert.DoesNotContain("/findone/", await client.AssertPageAsync(noteHref), StringComparison.Ordinal);
        });

        // a new note has neither
        var fresh = await client.AssertPageAsync("/sample/Edit");
        Assert.DoesNotContain("data-record-actions", fresh, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-tabs", fresh, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_search_page_shows_groups_and_answers_the_header_and_the_pickers()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var thing = app.Store.Add(company, FindOneModule.Type, "Leuchtturm", "rot-wei\u00df");
        app.Store.Add(company, FindTwoModule.Type, "Leuchte");
        var client = app.ClientAs(admin);

        // the start and the empty answer
        var start = await client.AssertPageAsync("/Search", "Suche");
        Assert.Contains("Wonach suchst du?", start, StringComparison.Ordinal);
        Assert.Contains("name=\"q\"", start, StringComparison.Ordinal);
        Assert.Contains("Wonach suchst du?", await client.AssertPageAsync("/Search?q=L"), StringComparison.Ordinal);
        Assert.Contains("Zu \u201eSegelboot\u201c gibt es keine Treffer.", await client.AssertPageAsync("/Search?q=Segelboot"), StringComparison.Ordinal);

        // a group per kind with icon, title, the line under it and the link
        var found = await client.AssertPageAsync("/Search?q=leucht");
        var things = Between(found, "data-search-group=\"findone.thing\"", "</section>");
        Assert.Contains($"href=\"/findone/Things?id={thing.Id}\"", things, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-item__title\">Leuchtturm</span>", things, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-item__text\">rot-wei\u00df</span>", things, StringComparison.Ordinal);
        Assert.Contains("href=\"#mat-i-box\"", things, StringComparison.Ordinal);
        Assert.True(found.IndexOf("data-search-group=\"findone.thing\"", StringComparison.Ordinal) < found.IndexOf("data-search-group=\"findtwo.part\"", StringComparison.Ordinal));

        // the suggestions of the header bar in MatUi's shape (FORM-23)
        var suggest = await client.GetJsonAsync<JsonElement>("/Search?handler=Suggest&q=leucht&limit=8");
        var groups = suggest.GetProperty("groups");
        Assert.Equal(2, groups.GetArrayLength());
        var first = groups[0].GetProperty("items")[0];
        Assert.Equal(("Leuchtturm", "rot-wei\u00df", "/findone/Things?id=" + thing.Id, "box", thing.Id.ToString("D")),
            (first.GetProperty("title").GetString(), first.GetProperty("text").GetString(), first.GetProperty("href").GetString(), first.GetProperty("icon").GetString(),
             first.GetProperty("id").GetString()));
        Assert.False(first.TryGetProperty("kind", out _)); // MatUi would print the name of the type behind the hit

        // the picker of a reference field (FORM-25): one kind
        var picker = await client.GetJsonAsync<JsonElement>("/Search?handler=Records&type=findone.thing&q=leucht&page=1");
        var item = Assert.Single(picker.GetProperty("items").EnumerateArray());
        Assert.Equal((thing.Id.ToString("D"), "Leuchtturm", "rot-wei\u00df"), (item.GetProperty("value").GetString(), item.GetProperty("name").GetString(), item.GetProperty("description").GetString()));
        Assert.False(picker.GetProperty("more").GetBoolean());
        Assert.Equal(0, (await client.GetJsonAsync<JsonElement>("/Search?handler=Records&type=nothing.here&q=leucht")).GetProperty("items").GetArrayLength());

        // nobody is sent to the sign-in
        using var nobody = await app.ClientAs(TestActors.Nobody).GetAsync(new Uri("/Search?q=leucht", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, nobody.StatusCode);
    }

    [DatabaseFact]
    public async Task A_reference_without_a_label_gets_the_title_of_its_record()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var thing = app.Store.Add(company, FindOneModule.Type, "Hafenkran");
        await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().SaveAsync(new CustomFieldInput
        {
            RecordType = FindTwoModule.Type,
            Label = "Kran",
            Key = "crane",
            Type = CustomFieldType.Reference,
            ReferenceType = FindOneModule.Type,
        }));

        // the picker posts only the id: the kernel adds the title; one that is not there keeps its empty label
        var checkedValues = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().ValidateAsync(
            FindTwoModule.Type, new Dictionary<string, string[]> { ["crane"] = [thing.Id.ToString("D")] }, null));
        Assert.True(checkedValues.Succeeded);
        Assert.Equal("Hafenkran", JsonDocument.Parse(checkedValues.Json!).RootElement.GetProperty("crane").GetProperty("label").GetString());

        var unknown = Guid.NewGuid();
        var missing = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().ValidateAsync(
            FindTwoModule.Type, new Dictionary<string, string[]> { ["crane"] = [unknown.ToString("D")] }, null));
        Assert.Equal(string.Empty, JsonDocument.Parse(missing.Json!).RootElement.GetProperty("crane").GetProperty("label").GetString());

        // a label that came along stays
        var labelled = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().ValidateAsync(
            FindTwoModule.Type, new Dictionary<string, string[]> { ["crane"] = [thing.Id.ToString("D")], ["crane.label"] = ["Der Kran"] }, null));
        Assert.Equal("Der Kran", JsonDocument.Parse(labelled.Json!).RootElement.GetProperty("crane").GetProperty("label").GetString());

        // its link comes from IRecordLinks
        var shown = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().DisplayAsync(FindTwoModule.Type, checkedValues.Json));
        Assert.Contains(shown, v => v.Text == "Hafenkran" && v.Href == "/findone/Things?id=" + thing.Id.ToString("D"));
    }

    private static string Between(string html, string start, string end)
    {
        var from = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "missing: " + start);
        var to = html.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? html[from..] : html[from..to];
    }
}
