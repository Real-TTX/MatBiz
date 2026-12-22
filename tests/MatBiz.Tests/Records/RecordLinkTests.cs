using System.Net;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Records;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>Links to records of any module (K-13): the address from the kind, modules that are off, <c>/Open/{type}/{id}</c>, other companies.</summary>
[Collection(RecordsCollection.Name)]
public sealed class RecordLinkTests(RecordsFactory app)
{
    [DatabaseFact]
    public async Task The_address_of_a_record_comes_from_its_type()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var thing = app.Store.Add(company, FindOneModule.Type, "Anker", "ein Ding");
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Notiz am Anker", "Text"), null));

        await app.AsAsync(admin, async sp =>
        {
            var links = sp.GetRequiredService<IRecordLinks>();
            Assert.Equal("/findone/Things?id=" + thing.Id.ToString("D"), links.HrefOf(thing));
            Assert.Equal("/findtwo/Parts/" + thing.Id.ToString("D"), links.HrefOf(thing with { Type = FindTwoModule.Type }));
            Assert.Equal("/sample/Edit?id=" + note.Id.ToString("D"), links.HrefOf(new RecordRef(SampleModule.NoteType, note.Id)));

            var found = await links.FindAsync(thing);
            Assert.Equal(new RecordSummaryDto(thing, "Anker", "ein Ding", "box", "/findone/Things?id=" + thing.Id.ToString("D")), found);
            var sample = await links.FindAsync(new RecordRef(SampleModule.NoteType, note.Id));
            Assert.Equal(("Notiz am Anker", "Text", "/sample/Edit?id=" + note.Id.ToString("D")), (sample?.Title, sample?.Subtitle, sample?.Href));

            // the kinds of the kernel (a task of K-17) and of the modules that are on, in their order and language
            var types = links.Types();
            Assert.Equal(["kernel.todo", FindOneModule.Type, FindTwoModule.Type, SampleModule.NoteType], ProductModules.Without(types.Select(t => t.Type)));
            Assert.Equal(new RecordTypeDto(SampleModule.NoteType, "Notiz", "file-text", "sample"), types.Where(t => !ProductModules.Owns(t.Type)).ElementAt(3));
            Assert.Null(links.TypeOf("nothing.here"));
            Assert.Null(links.HrefOf(new RecordRef("nothing.here", thing.Id)));
            Assert.Null(await links.FindAsync(new RecordRef("nothing.here", thing.Id)));

            // a record that is not there has an address (by its kind), but nothing is found
            Assert.Null(await links.FindAsync(thing with { Id = Guid.NewGuid() }));
        });

        // the kind keeps its right: a person without it finds nothing, the address stays
        await app.AsAsync(TestActors.Person(company), async sp =>
        {
            var links = sp.GetRequiredService<IRecordLinks>();
            Assert.NotNull(links.HrefOf(thing));
            Assert.Null(await links.FindAsync(thing));
        });
    }

    [DatabaseFact]
    public async Task A_type_of_a_module_that_is_off_has_no_address()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var part = app.Store.Add(company, FindTwoModule.Type, "Mast");

        await app.WhileOffAsync(company, FindTwoModule.ModuleKey, () => app.AsAsync(admin, async sp =>
        {
            var links = sp.GetRequiredService<IRecordLinks>();
            Assert.Null(links.HrefOf(part));
            Assert.Null(await links.FindAsync(part));
            Assert.Null(links.TypeOf(FindTwoModule.Type));
            Assert.DoesNotContain(links.Types(), t => t.Type == FindTwoModule.Type);
            Assert.Equal(HttpStatusCode.NotFound, (await app.ClientAs(admin).GetAsync(new Uri($"/Open/{part.Type}/{part.Id}", UriKind.Relative))).StatusCode);
        }));

        // on again: there it is
        Assert.Equal("Mast", (await app.AsAsync(admin, sp => sp.GetRequiredService<IRecordLinks>().FindAsync(part)))?.Title);
    }

    [DatabaseFact]
    public async Task Open_redirects_to_the_record_or_answers_404()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var thing = app.Store.Add(company, FindOneModule.Type, "Anker");
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Offen", null), null));
        var client = app.ClientAs(admin);

        using (var open = await client.GetAsync(new Uri($"/Open/{thing.Type}/{thing.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
            Assert.Equal("/findone/Things?id=" + thing.Id.ToString("D"), open.Headers.Location?.OriginalString);
        }

        using (var open = await client.GetAsync(new Uri($"/Open/sample.note/{note.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
            Assert.Equal("/sample/Edit?id=" + note.Id.ToString("D"), open.Headers.Location?.OriginalString);
        }

        // a record that is not there, a kind nobody knows, an id that is none, a kind the person may not read
        foreach (var url in new[] { $"/Open/{thing.Type}/{Guid.NewGuid()}", $"/Open/nothing.here/{thing.Id}", $"/Open/{thing.Type}/42" })
        {
            using var missing = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using var forbidden = await app.ClientAs(TestActors.Person(company)).GetAsync(new Uri($"/Open/{thing.Type}/{thing.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }

    [DatabaseFact]
    public async Task A_record_of_another_company_is_not_found()
    {
        var company = RecordsFactory.NewCompany();
        var other = TestActors.Admin(RecordsFactory.NewCompany());
        var thing = app.Store.Add(company, FindOneModule.Type, "Anker");
        var note = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Fremd", null), null));
        var noteRef = new RecordRef(SampleModule.NoteType, note.Id);

        await app.AsAsync(other, async sp =>
        {
            var links = sp.GetRequiredService<IRecordLinks>();
            Assert.Null(await links.FindAsync(thing));
            Assert.Null(await links.FindAsync(noteRef));
        });

        var client = app.ClientAs(other);
        foreach (var record in new[] { thing, noteRef })
        {
            using var open = await client.GetAsync(new Uri($"/Open/{record.Type}/{record.Id}", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, open.StatusCode);
        }
    }
}
