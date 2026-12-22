using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>The tests of K-13 share one app with the two test modules.</summary>
[CollectionDefinition(Name)]
public sealed class RecordsCollection : ICollectionFixture<RecordsFactory>
{
    public const string Name = "records";
}

/// <summary>The search over every module (K-13): the modules that are on, the kinds the person may read, two characters, a broken source.</summary>
[Collection(RecordsCollection.Name)]
public sealed class SearchTests(RecordsFactory app)
{
    [DatabaseFact]
    public async Task Search_asks_only_modules_that_are_on_and_types_the_person_may_read()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        app.Store.Add(company, FindOneModule.Type, "Anker Alpha", "ein Ding");
        app.Store.Add(company, FindTwoModule.Type, "Anker Beta");
        app.Store.Add(company, FindTwoModule.Type, "Boje");
        await NoteAsync(admin, "Anker Gamma", "Erste Zeile\nzweite Zeile");

        // the administrator reads every kind: a group per kind, in the order of the modules (findone 10, findtwo 20, sample 900)
        var all = await SearchAsync(admin, "anker");
        Assert.Equal([FindOneModule.Type, FindTwoModule.Type, SampleModule.NoteType], all.Groups.Select(g => g.Type));
        Assert.Equal("anker", all.Text);
        var thing = Assert.Single(all.Groups[0].Items);
        Assert.Equal(("Anker Alpha", "ein Ding", "box"), (thing.Title, thing.Subtitle, thing.Icon));
        Assert.Equal("/findone/Things?id=" + thing.Record.Id, thing.Href);
        var note = Assert.Single(all.Groups[2].Items);
        Assert.Equal(("Anker Gamma", "Erste Zeile", "file-text"), (note.Title, note.Subtitle, note.Icon));
        Assert.StartsWith("/sample/Edit?id=", note.Href, StringComparison.Ordinal);
        Assert.Equal("Notizen", all.Groups[2].Title);

        // a person without the rights of findone and the sample finds only the parts, which every member may read
        var person = await SearchAsync(TestActors.Person(company), "anker");
        Assert.Equal([FindTwoModule.Type], person.Groups.Select(g => g.Type));
        var withNotes = await SearchAsync(TestActors.Person(company, SampleModule.NotesRead), "anker");
        Assert.Equal([FindTwoModule.Type, SampleModule.NoteType], withNotes.Groups.Select(g => g.Type));

        // a module that is off is not asked at all
        await app.WhileOffAsync(company, FindTwoModule.ModuleKey, async () =>
        {
            var asked = app.Probe.Searches.GetValueOrDefault(FindTwoModule.Type);
            var off = await SearchAsync(admin, "anker");
            Assert.Equal([FindOneModule.Type, SampleModule.NoteType], off.Groups.Select(g => g.Type));
            Assert.Equal(asked, app.Probe.Searches.GetValueOrDefault(FindTwoModule.Type));
        });

        // another company finds nothing of these
        Assert.Empty((await SearchAsync(TestActors.Admin(RecordsFactory.NewCompany()), "anker")).Groups);
    }

    [DatabaseFact]
    public async Task A_text_shorter_than_two_characters_finds_nothing()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        app.Store.Add(company, FindTwoModule.Type, "A");
        var asked = app.Probe.Searches.GetValueOrDefault(FindTwoModule.Type);

        foreach (var text in new[] { "A", " a ", string.Empty, null })
        {
            var result = await SearchAsync(admin, text);
            Assert.Empty(result.Groups);
            Assert.Equal(string.Empty, result.Text);
            Assert.Empty((await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SuggestAsync(text))).Groups);
            Assert.Empty(await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().InTypeAsync(FindTwoModule.Type, text)));
        }

        // no source was even asked; two characters are enough
        Assert.Equal(asked, app.Probe.Searches.GetValueOrDefault(FindTwoModule.Type));
        app.Store.Add(company, FindTwoModule.Type, "Ab");
        Assert.Single((await SearchAsync(admin, "ab")).Groups);
    }

    [DatabaseFact]
    public async Task A_source_that_fails_is_skipped_and_the_rest_answers()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        app.Store.Add(company, FindOneModule.Type, "Kabel lang");
        app.Store.Add(company, FindTwoModule.Type, "Kabel kurz");

        app.Probe.FailingSources[FindOneModule.Type] = true;
        try
        {
            var result = await SearchAsync(admin, "kabel");
            var group = Assert.Single(result.Groups);
            Assert.Equal(FindTwoModule.Type, group.Type);
            Assert.Equal("Kabel kurz", Assert.Single(group.Items).Title);
            Assert.Empty(await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().InTypeAsync(FindOneModule.Type, "kabel")));
        }
        finally
        {
            app.Probe.FailingSources.TryRemove(FindOneModule.Type, out _);
        }

        Assert.Equal(2, (await SearchAsync(admin, "kabel")).Groups.Count);
    }

    [DatabaseFact]
    public async Task The_header_gets_at_most_eight_suggestions_shared_among_the_kinds()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        for (var i = 0; i < 9; i++)
        {
            app.Store.Add(company, FindOneModule.Type, "Regal " + i);
        }

        app.Store.Add(company, FindTwoModule.Type, "Regalboden");
        app.Store.Add(company, FindTwoModule.Type, "Regalwand");

        var suggestions = await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SuggestAsync("regal"));
        Assert.Equal(RecordSearch.Suggestions, suggestions.Count);
        Assert.Equal([6, 2], suggestions.Groups.Select(g => g.Items.Count));

        // the page asks for ten of each kind
        var page = await SearchAsync(admin, "regal");
        Assert.Equal([9, 2], page.Groups.Select(g => g.Items.Count));

        // a reference field asks one kind
        var parts = await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().InTypeAsync(FindTwoModule.Type, "regal", 1));
        Assert.Equal("Regalboden", Assert.Single(parts).Title);
    }

    private Task<SearchResultDto> SearchAsync(BizActor actor, string? text) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text));

    private Task<SampleNoteDto> NoteAsync(BizActor actor, string title, string body = "") =>
        app.AsAsync(actor, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, title, body), null));
}
