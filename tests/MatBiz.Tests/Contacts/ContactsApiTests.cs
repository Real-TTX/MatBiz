using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contacts;
using MatBiz.Contacts.Data;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>The API of contacts by the rules of every module (K-16): revision and 409, rights, a module that is off, the change stream, a chosen id.</summary>
[Collection(AppCollection.Name)]
public sealed class ContactsApiTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_put_with_an_old_revision_answers_409_with_the_current_state()
    {
        var company = await app.CreateCompanyAsync("Revision " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var created = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Erst", isCustomer = true });
        Assert.Equal(1, created.Revision);

        using (var changed = await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Zweit", isCustomer = true, revision = 1 }))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Equal(2, (await changed.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Revision);
        }

        using var stale = await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Dritt", revision = 1 });
        var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
        Assert.Equal(2, problem.GetProperty("currentRevision").GetInt64());
        Assert.Equal("Zweit", problem.GetProperty("current").GetProperty("name").GetString());
        Assert.Equal("Zweit", (await client.GetJsonAsync<ContactDto>($"{ContactKit.Api}/{created.Id}")).Name);

        // a create sent again with the id the client chose answers the record that exists
        var id = Guid.NewGuid();
        using (var first = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Mit eigener Id" }))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using (var again = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Mit eigener Id" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal(id, (await again.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Id);
        }

        // a rule answers 422 with its code and field
        using var invalid = await client.PostJsonAsync(ContactKit.Api, new { name = "Falsch", email = "kein-mail" });
        var rule = await invalid.ProblemAsync(HttpStatusCode.UnprocessableEntity, "invalid");
        Assert.Equal("Email", rule.GetProperty("field").GetString());
    }

    [DatabaseFact]
    public async Task A_missing_tag_is_left_out()
    {
        var company = await app.CreateCompanyAsync("Marken " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        using var created = await client.PostJsonAsync(ContactKit.Api, new { kind = "Company", name = "Null-Tag GmbH", tags = new[] { null, " vip " } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(["vip"], (await created.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.Tags);
    }

    [DatabaseFact]
    public async Task The_id_of_a_deleted_contact_is_taken()
    {
        var company = await app.CreateCompanyAsync("Kontakt Id " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.NewGuid();
        await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { id, name = "Einmal" });
        using (var deleted = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        // also with a number of one's own: the id is taken, not the number
        foreach (var number in new[] { null, "X-77" })
        {
            using var again = await client.PostJsonAsync(ContactKit.Api, new { id, name = "Noch einmal", number });
            var problem = await again.ProblemAsync(HttpStatusCode.Conflict, "id_taken");
            Assert.Equal("Id", problem.GetProperty("field").GetString());
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_403_and_with_the_module_off_404_module_off()
    {
        var company = await app.CreateCompanyAsync("Rechte " + ContactKit.Tag());
        var reader = app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read));
        var nobody = app.ClientAs(TestActors.Person(company.Id));

        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(new Uri(ContactKit.Api, UriKind.Relative))).StatusCode);
        using (var write = await reader.PostJsonAsync(ContactKit.Api, new { name = "Ohne Recht" }))
        {
            await write.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }

        using (var read = await nobody.GetAsync(new Uri(ContactKit.Api, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        }

        using (var page = await reader.GetAsync(new Uri("/contacts/Edit", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        await app.SwitchOffAsync(TestActors.Admin(company.Id), ModuleIds.Contacts);
        using var off = await reader.GetAsync(new Uri(ContactKit.Api, UriKind.Relative));
        await off.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
        using var offPage = await reader.GetAsync(new Uri("/contacts", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, offPage.StatusCode);
    }

    [DatabaseFact]
    public async Task Get_changes_names_the_changed_contact()
    {
        var company = await app.CreateCompanyAsync("Aenderungen " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var start = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;

        var created = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Im Strom", isCustomer = true });
        using (await client.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Im Strom geaendert", isCustomer = true, revision = created.Revision }))
        {
        }

        var page = (await client.JsonAsync(ClientKit.Api + "changes?since=" + Uri.EscapeDataString(start.Cursor))).Deserialize<ChangesDto>(PageKit.Json)!;
        var change = Assert.Single(page.Changes, c => c.Id == created.Id);
        Assert.Equal((ContactsModule.ContactType, 2L), (change.Type, change.Revision));
        Assert.Equal("Im Strom geaendert", change.Record!.Value.GetProperty("name").GetString());
    }

    [DatabaseFact]
    public async Task Who_may_write_contacts_reads_the_country_a_new_one_starts_with()
    {
        var company = await app.CreateCompanyAsync("Vorgaben " + ContactKit.Tag());
        var writer = app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read, ContactsModule.Write));
        Assert.Equal("DE", (await writer.GetJsonAsync<ContactDefaultsDto>(ContactKit.Api + "/defaults")).Country);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
            ModuleIds.Contacts, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [ContactsModule.DefaultCountry] = "AT" })));
        Assert.Equal("AT", (await writer.GetJsonAsync<ContactDefaultsDto>(ContactKit.Api + "/defaults")).Country);
        Assert.Equal("AT", (await writer.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Studio Wien" })).Country);
        using var nobody = await app.ClientAs(TestActors.Person(company.Id)).GetAsync(new Uri(ContactKit.Api + "/defaults", UriKind.Relative));
        await nobody.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
    }

    [DatabaseFact]
    public async Task A_link_brings_both_sides_into_the_stream_and_keeps_their_revisions()
    {
        var company = await app.CreateCompanyAsync("Hauptkontakt " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var hotel = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Hotel Hafenblick" });
        var miriam = await PersonAsync("Miriam", "Petersen");
        var ines = await PersonAsync("Ines", "Brandt");
        Assert.Null(hotel.MainContactId);
        var cursor = (await ChangesAsync(null)).Cursor;

        // the only one is the main one, without being named so
        await LinkAsync(miriam, isPrimary: false);
        var seen = await NextAsync();
        Assert.Equal([hotel.Id, miriam.Id], seen.Keys.Order());
        Assert.Equal((miriam.Id, "Miriam Petersen", hotel.Revision), Main(seen[hotel.Id]));
        Assert.Equal((hotel.Id, "Hotel Hafenblick", miriam.Revision), Main(seen[miriam.Id]));

        // whoever has the company open saves without a conflict
        using (var saved = await client.PutJsonAsync($"{ContactKit.Api}/{hotel.Id}", new { name = "Hotel Hafenblick KG", revision = hotel.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.Equal(miriam.Id, (await saved.Content.ReadFromJsonAsync<ContactDto>(PageKit.Json))!.MainContactId);
        }

        // its new name shows with the person, though nobody touched the person
        seen = await NextAsync();
        Assert.Equal((hotel.Id, "Hotel Hafenblick KG", miriam.Revision), Main(seen[miriam.Id]));

        // a new main contact replaces the old one, whose own line comes too
        await LinkAsync(miriam, isPrimary: true);
        await NextAsync();
        await LinkAsync(ines, isPrimary: true);
        seen = await NextAsync();
        Assert.Equal([hotel.Id, miriam.Id, ines.Id], seen.Keys.Order());
        Assert.Equal(ines.Id, Main(seen[hotel.Id]).Id);

        // ending the link, and deleting the person
        using (var ended = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{hotel.Id}/persons/{ines.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        }

        seen = await NextAsync();
        Assert.Equal((miriam.Id, null), (Main(seen[hotel.Id]).Id, Main(seen[ines.Id]).Id));
        using (var deleted = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{miriam.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        seen = await NextAsync();
        Assert.Null(Main(seen[hotel.Id]).Id);

        Task<ContactDto> PersonAsync(string first, string last) => client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { kind = "Person", firstName = first, lastName = last });
        Task LinkAsync(ContactDto person, bool isPrimary) => client.PostJsonAsync<object, ContactLinkDto>($"{ContactKit.Api}/{hotel.Id}/persons", new { personId = person.Id, isPrimary });
        static (Guid? Id, string? Name, long Revision) Main(ContactDto contact) => (contact.MainContactId, contact.MainContactName, contact.Revision);
        async Task<ChangesDto> ChangesAsync(string? since) =>
            (await client.JsonAsync(ClientKit.Api + "changes" + (since is null ? string.Empty : "?since=" + Uri.EscapeDataString(since)))).Deserialize<ChangesDto>(PageKit.Json)!;

        async Task<Dictionary<Guid, ContactDto>> NextAsync()
        {
            var changes = await ChangesAsync(cursor);
            Assert.False(changes.Full);
            cursor = changes.Cursor;
            return changes.Changes.Where(c => c is { Type: ContactsModule.ContactType, Record: not null }).ToDictionary(c => c.Id, c => c.Record!.Value.Deserialize<ContactDto>(PageKit.Json)!);
        }
    }

    [DatabaseFact]
    public async Task A_contact_shown_anew_by_somebody_who_read_it_earlier_has_the_revision_of_its_content()
    {
        var company = await app.CreateCompanyAsync("Zugleich " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var person = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { kind = "Person", lastName = "Petersen" });
        var hotel = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Hotel" });
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            // one person links the contact and has read it, another one saves it before the link is written
            var db = sp.GetRequiredService<ContactsDbContext>();
            var early = await db.Contact.SingleAsync(c => c.AppId == person.Id);
            using (var saved = await client.PutJsonAsync($"{ContactKit.Api}/{person.Id}", new { kind = "Person", lastName = "Petersen-Brandt", revision = person.Revision }))
            {
                Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            }

            (await db.Contact.SingleAsync(c => c.AppId == hotel.Id)).Remarks = "Something the save changes";
            db.ShowAnew(early);
            await db.SaveChangesAsync();
        });

        var changes = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;
        var entry = Assert.Single(changes.Changes, c => c.Id == person.Id);
        var content = entry.Record!.Value.Deserialize<ContactDto>(PageKit.Json)!;
        Assert.Equal(("Petersen-Brandt", person.Revision + 1), (content.LastName, content.Revision));
        Assert.Equal(content.Revision, entry.Revision); // with the older one of the line, a client that has the newer would drop it for good
    }

    [DatabaseFact]
    public async Task The_history_says_who_wrote_an_entry()
    {
        var company = await app.CreateCompanyAsync("Verlauf " + ContactKit.Tag());
        var account = await app.CreatePersonAsync(company.Id, "staff");
        var contact = await app.ClientAs(TestActors.Admin(company.Id)).PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Hotel" });
        var name = await app.AsAsync(TestActors.System(null), async sp => (await sp.GetRequiredService<MatBiz.Kernel.Accounts.IAccounts>().FindAsync([account.PersonId])).Single().Name);
        var writer = new MatBiz.Kernel.Hosting.BizActor(account.PersonId, name, company.Id, new HashSet<string> { ContactsModule.Read, ContactsModule.Write }, false, "de", "Europe/Berlin", MatBiz.Kernel.Hosting.BizChannel.Browser, "note");
        await app.AsAsync(writer, sp => sp.GetRequiredService<MatBiz.Contacts.Business.ContactNoteService>().AddAsync(contact.Id, new NoteInput { Text = "Ruft zur\u00fcck" }));
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<MatBiz.Contacts.Business.ContactNoteService>().AddAsync(contact.Id, new NoteInput { Text = "Von selbst" }));

        var notes = await app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read)).GetJsonAsync<List<NoteDto>>($"{ContactKit.Api}/{contact.Id}/notes");
        Assert.Equal(name, notes.Single(n => n.Text == "Ruft zur\u00fcck").Author);
        Assert.Null(notes.Single(n => n.Text == "Von selbst").Author);
    }

    [DatabaseFact]
    public async Task An_address_and_a_note_sent_again_with_their_id_stay_one()
    {
        var company = await app.CreateCompanyAsync("Einmal " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read, ContactsModule.Write));
        var hotel = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Hotel" });
        var other = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Pension" });
        foreach (var (part, first, second) in new (string, Func<Guid, object>, Func<Guid, object>)[]
                 {
                     ("addresses", id => new { id, kind = "Shipping", city = "Kiel" }, id => new { id, kind = "Shipping", city = "Laboe" }),
                     ("notes", id => new { id, text = "Kiel" }, id => new { id, text = "Laboe" }),
                 })
        {
            var id = Guid.NewGuid();
            using (var made = await client.PostJsonAsync($"{ContactKit.Api}/{hotel.Id}/{part}", first(id)))
            {
                Assert.Equal((HttpStatusCode.Created, id), (made.StatusCode, (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid()));
            }

            using (var again = await client.PostJsonAsync($"{ContactKit.Api}/{hotel.Id}/{part}", second(id)))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
                Assert.Contains("Kiel", await again.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }

            Assert.Equal(1, (await client.JsonAsync($"{ContactKit.Api}/{hotel.Id}/{part}")).GetArrayLength());

            // the id of another contact's part is taken, and nothing of it is told
            using var foreign = await client.PostJsonAsync($"{ContactKit.Api}/{other.Id}/{part}", second(id));
            await foreign.ProblemAsync(HttpStatusCode.Conflict, "id_taken");
        }
    }
}
