using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Lists;

/// <summary>Saved views (K-12): one person's in one company, one default per list, applied to the list of notes of the sample module.</summary>
public sealed partial class SavedViewTests(ListsFactory app) : IClassFixture<ListsFactory>
{
    [DatabaseFact]
    public async Task A_view_belongs_to_one_person_in_one_company()
    {
        var company = ListsFactory.NewCompany();
        var mine = TestActors.Admin(company);
        var view = await SaveAsync(mine, new SavedViewInput(null, SampleService.ListId, "Offen", Query("text", "with")));

        Assert.Equal("Offen", Assert.Single(await ViewsAsync(mine)).Name);

        // another person of the same company: sees nothing, cannot open, change or delete it
        var other = TestActors.Person(company);
        Assert.Empty(await ViewsAsync(other));
        Assert.Null(await app.AsAsync(other, sp => Views(sp).GetAsync(view.Id)));
        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(other, sp => Views(sp).DeleteAsync(view.Id)));
        Assert.Equal("not_found", refused.Code);
        await Assert.ThrowsAsync<BizException>(() => SaveAsync(other, new SavedViewInput(view.Id, SampleService.ListId, "Meins")));

        // the same person in another company: nothing either; the same name there is free
        var elsewhere = TestActors.Admin(ListsFactory.NewCompany());
        Assert.Empty(await ViewsAsync(elsewhere));
        await SaveAsync(elsewhere, new SavedViewInput(null, SampleService.ListId, "Offen"));

        // the name is once per person and list, without regard to case; the list's id is fixed
        var taken = await Assert.ThrowsAsync<BizException>(() => SaveAsync(mine, new SavedViewInput(null, SampleService.ListId, "offen")));
        Assert.Equal("name_taken", taken.Code);
        await SaveAsync(mine, new SavedViewInput(null, "sample.other", "Offen"));

        // without a person there are no views at all
        Assert.Empty(await ViewsAsync(TestActors.System(company)));
        var nobody = await Assert.ThrowsAsync<BizException>(() => SaveAsync(TestActors.System(company), new SavedViewInput(null, SampleService.ListId, "System")));
        Assert.Equal("no_person", nobody.Code);
    }

    [DatabaseFact]
    public async Task Only_one_view_per_list_is_the_default()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var first = await SaveAsync(admin, new SavedViewInput(null, SampleService.ListId, "Erste", IsDefault: true));
        var other = await SaveAsync(admin, new SavedViewInput(null, "sample.other", "Andere Liste", IsDefault: true));
        var second = await SaveAsync(admin, new SavedViewInput(null, SampleService.ListId, "Zweite", IsDefault: true));

        Assert.Equal(["Zweite"], (await ViewsAsync(admin)).Where(v => v.IsDefault).Select(v => v.Name));
        Assert.True((await app.AsAsync(admin, sp => Views(sp).GetAsync(other.Id)))!.IsDefault);

        await app.AsAsync(admin, sp => Views(sp).SetDefaultAsync(first.Id));
        var views = await ViewsAsync(admin);
        Assert.Equal(["Erste"], views.Where(v => v.IsDefault).Select(v => v.Name));
        Assert.Equal(["Erste", "Zweite"], views.Select(v => v.Name));
        Assert.Equal(first.Id, (await app.AsAsync(admin, sp => Views(sp).ResolveAsync(SampleService.ListId, null)))!.Id);
        Assert.Equal(second.Id, (await app.AsAsync(admin, sp => Views(sp).ResolveAsync(SampleService.ListId, second.Id)))!.Id);

        // switching the default off leaves the list without one
        await SaveAsync(admin, new SavedViewInput(first.Id, SampleService.ListId, "Erste", IsDefault: false));
        Assert.Null(await app.AsAsync(admin, sp => Views(sp).ResolveAsync(SampleService.ListId, null)));
    }

    [DatabaseFact]
    public async Task The_default_view_applies_when_the_address_says_nothing()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        await NotesAsync(admin, ("Einkauf", "Milch"), ("Idee", string.Empty), ("Anruf", string.Empty));
        await SaveAsync(admin, new SavedViewInput(null, SampleService.ListId, "Ohne Text", Query("text", "without", "sort", "title", "dir", "desc"), ["title"], IsDefault: true));
        var client = app.ClientAs(admin);

        // nothing in the address: the default view, its filter, its order and its one column
        var plain = await client.AssertPageAsync("/sample");
        Assert.Equal(["Idee", "Anruf"], Titles(plain));
        Assert.DoesNotContain("data-column=\"body\"", plain, StringComparison.Ordinal);
        Assert.Matches("class=\"mat-tab is-active\" href=\"/sample\\?view=[0-9a-f-]+\" aria-current=\"page\"", plain);

        // "Alle" (view=all) and every address the toolbar makes show the list without the view
        var all = await client.AssertPageAsync("/sample?view=all");
        Assert.Equal(["Anruf", "Einkauf", "Idee"], Titles(all));
        Assert.Contains("data-column=\"body\"", all, StringComparison.Ordinal);
        Assert.Equal(["Anruf", "Einkauf", "Idee"], Titles(await client.AssertPageAsync("/sample?sort=title")));

        // the service says the same
        var state = await app.AsAsync(admin, async sp =>
        {
            var definition = await Notes(sp).ListDefinitionAsync();
            return await Views(sp).ApplyAsync(ListRequest.Default, definition);
        });
        Assert.Equal("Ohne Text", state.Active?.Name);
        Assert.Equal("without", state.Request.Filters["text"]);
        Assert.True(state.Request.Descending);
    }

    [DatabaseFact]
    public async Task What_the_address_says_wins_over_the_view()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        await NotesAsync(admin, ("Brot backen", "Rezept"), ("Brot kaufen", string.Empty), ("Butter", "kalt"));
        var view = await SaveAsync(admin, new SavedViewInput(null, SampleService.ListId, "Mit Text", Query("text", "with", "sort", "title", "dir", "desc"), ["body", "title"]));
        var client = app.ClientAs(admin);

        // the view alone
        Assert.Equal(["Butter", "Brot backen"], Titles(await client.AssertPageAsync($"/sample?view={view.Id}")));

        // the address names a search and the other filter value: both win, the sort of the view stays
        var html = await client.AssertPageAsync($"/sample?view={view.Id}&q=Brot&text=without");
        Assert.Equal(["Brot kaufen"], Titles(html));
        var state = await app.AsAsync(admin, async sp =>
        {
            var definition = await Notes(sp).ListDefinitionAsync();
            return await Views(sp).ApplyAsync(new ListRequest { View = view.Id, Search = "Brot", Sort = "updated", Stated = true }, definition);
        });
        Assert.Equal(("Brot", "with", "updated", (bool?)null), (state.Request.Search, state.Request.Filters["text"], state.Request.Sort, state.Request.Descending));
        Assert.Null(state.Active);
        Assert.Equal(view.Id, state.Request.View);
    }

    [DatabaseFact]
    public async Task A_column_the_list_no_longer_has_is_dropped()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        await NotesAsync(admin, ("Spalten", "Text"));
        var view = await SaveAsync(admin, new SavedViewInput(null, SampleService.ListId, "Alte Spalten", Query("text", "with", "status", "old"), ["body", "price", "body"]));

        var state = await app.AsAsync(admin, async sp =>
        {
            var definition = await Notes(sp).ListDefinitionAsync();
            return await Views(sp).ApplyAsync(new ListRequest { View = view.Id, Stated = true }, definition);
        });

        // "price" is gone, "body" stays once, the fixed title comes along; the filter "status" the list never had is lost, the view stays valid
        Assert.Equal(["title", "body"], state.Request.Columns!);
        Assert.Equal(["text"], state.Request.Filters.Keys);
        Assert.Equal(view.Id, state.Active?.Id);

        var html = await app.ClientAs(admin).AssertPageAsync($"/sample?view={view.Id}");
        Assert.Equal(["Spalten"], Titles(html));
        Assert.DoesNotContain("data-column=\"updated\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("price", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_save_change_and_delete_a_view()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        await NotesAsync(admin, ("Seite", "Text"), ("Leer", string.Empty));
        var client = app.ClientAs(admin);

        // "Ansicht speichern" carries the state of the list to the page of a new view
        var list = await client.AssertPageAsync("/sample?view=all&q=&text=with&sort=updated&dir=desc");
        var save = SaveLink().Match(list).Groups["href"].Value.Replace("&amp;", "&", StringComparison.Ordinal);
        Assert.StartsWith("/Views/Edit?list=sample.notes", save, StringComparison.Ordinal);
        var form = await client.AssertPageAsync(save, "Neue Ansicht");
        Assert.Contains("name=\"Query[text]\" value=\"with\"", form, StringComparison.Ordinal);
        Assert.Contains("Mit Text", form, StringComparison.Ordinal);

        using (var created = await client.PostFormAsync(save, new Dictionary<string, string>
               {
                   ["list"] = "sample.notes", ["Name"] = "Mit Text", ["IsDefault"] = "true",
                   ["Query[text]"] = "with", ["Query[sort]"] = "updated", ["Query[dir]"] = "desc", ["Columns"] = "title",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.StartsWith("/sample?view=", created.Headers.Location?.OriginalString, StringComparison.Ordinal);
        }

        var view = Assert.Single(await ViewsAsync(admin));
        Assert.Equal((true, "with", (IReadOnlyList<string>)["title"]), (view.IsDefault, view.Query["text"], view.Columns));

        // the overview, the page of the view, a name that is required, the delete
        Assert.Contains("Mit Text", await client.AssertPageAsync("/Views", "Ansichten"), StringComparison.Ordinal);
        var edit = $"/Views/Edit?id={view.Id}";
        Assert.Contains("value=\"Mit Text\"", await client.AssertPageAsync(edit, "Mit Text"), StringComparison.Ordinal);
        using (var empty = await client.PostFormAsync(edit, new Dictionary<string, string> { ["Id"] = view.Id.ToString(), ["Name"] = " ", ["Columns"] = "title" }))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            Assert.Contains("Bitte einen Namen eingeben.", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var deleted = await client.PostFormAsync(edit, new Dictionary<string, string> { ["Id"] = view.Id.ToString() }, edit + "&handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        Assert.Empty(await ViewsAsync(admin));
        Assert.Contains("Noch keine Ansichten", await client.AssertPageAsync("/Views"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_api_keeps_the_views_of_the_caller()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var client = app.ClientAs(admin);

        var created = await client.PostJsonAsync<object, SavedViewDto>("/api/apps/v1/views", new { listId = SampleService.ListId, name = "API", query = new { q = "Brot" }, columns = new[] { "title" } });
        Assert.Equal(("API", "Brot"), (created.Name, created.Query["q"]));

        using (var twice = await client.PostJsonAsync("/api/apps/v1/views", new { listId = SampleService.ListId, name = "api" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        }

        using (var changed = await client.PutAsync(
                   new Uri($"/api/apps/v1/views/{created.Id}", UriKind.Relative),
                   System.Net.Http.Json.JsonContent.Create(new { listId = SampleService.ListId, name = "API 2", isDefault = true }, options: PageKit.Json)))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        var views = await client.GetJsonAsync<List<SavedViewDto>>("/api/apps/v1/views?list=" + SampleService.ListId);
        Assert.Equal(("API 2", true), (Assert.Single(views).Name, views[0].IsDefault));
        Assert.Single(await client.GetJsonAsync<List<SavedViewDto>>("/api/apps/v1/views"));
        Assert.Empty(await client.GetJsonAsync<List<SavedViewDto>>("/api/apps/v1/views?list=sample.other"));

        using (var deleted = await client.DeleteAsync(new Uri($"/api/apps/v1/views/{created.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var gone = await client.DeleteAsync(new Uri($"/api/apps/v1/views/{created.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    private static SavedViewService Views(IServiceProvider sp) => sp.GetRequiredService<SavedViewService>();

    private static SampleService Notes(IServiceProvider sp) => sp.GetRequiredService<SampleService>();

    private static Dictionary<string, string> Query(params string[] pairs) =>
        Enumerable.Range(0, pairs.Length / 2).ToDictionary(i => pairs[2 * i], i => pairs[(2 * i) + 1], StringComparer.Ordinal);

    private Task<SavedViewDto> SaveAsync(BizActor actor, SavedViewInput input) => app.AsAsync(actor, sp => Views(sp).SaveAsync(input));

    private Task<IReadOnlyList<SavedViewDto>> ViewsAsync(BizActor actor) => app.AsAsync(actor, sp => Views(sp).ListAsync(SampleService.ListId));

    private Task NotesAsync(BizActor actor, params (string Title, string Body)[] notes) => app.AsAsync(actor, async sp =>
    {
        foreach (var (title, body) in notes)
        {
            await Notes(sp).SaveAsync(new SampleNoteInput(null, title, body), revision: null);
        }
    });

    /// <summary>The titles of the rows of the list in a page, in their order.</summary>
    private static List<string> Titles(string html) =>
        [.. TitleCell().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["title"].Value))];

    [GeneratedRegex("data-column=\"title\"[^>]*><a href=\"/sample/Edit\\?id=[^\"]+\">(?<title>[^<]*)</a>")]
    private static partial Regex TitleCell();

    [GeneratedRegex("<a class=\"mat-tab\" href=\"(?<href>[^\"]+)\" data-view-save>")]
    private static partial Regex SaveLink();
}
