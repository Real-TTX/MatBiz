using System.Net;
using MatBiz.Contacts;
using MatBiz.Contacts.Data;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>
/// The contacts on the platform (ports of generation 2's <c>PlatformTests</c>, which ran over customers): one company never sees another's
/// contacts, a delete is soft, audited and published, and a contact a retained document names is locked instead of deleted.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class ContactPlatformTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_contacts_of_one_company_are_invisible_to_another()
    {
        var a = await app.CreateCompanyAsync("Firma A " + ContactKit.Tag());
        var b = await app.CreateCompanyAsync("Firma B " + ContactKit.Tag());
        var clientA = app.ClientAs(TestActors.Admin(a.Id));
        var clientB = app.ClientAs(TestActors.Admin(b.Id));

        var created = await clientA.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nur in A", city = "K\u00f6ln", isCustomer = true });
        Assert.Equal(HttpStatusCode.OK, (await clientA.GetAsync(new Uri($"{ContactKit.Api}/{created.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync(new Uri($"{ContactKit.Api}/{created.Id}", UriKind.Relative))).StatusCode);
        Assert.DoesNotContain((await clientB.GetJsonAsync<PageResult<ContactListItem>>(ContactKit.Api)).Items, c => c.Id == created.Id);
        using (var change = await clientB.PutJsonAsync($"{ContactKit.Api}/{created.Id}", new { name = "Von B" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, change.StatusCode);
        }

        Assert.Empty(await app.AsAsync(TestActors.Admin(b.Id), sp => sp.GetRequiredService<IContactReader>().SearchAsync("Nur in A")));
        Assert.Null(await app.AsAsync(TestActors.Admin(b.Id), sp => sp.GetRequiredService<IContactReader>().FindAsync(created.Id)));

        // every company counts its numbers from 1
        var inB = await clientB.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nur in B" });
        Assert.Equal(("K-00001", "K-00001"), (created.Number, inB.Number));
    }

    [DatabaseFact]
    public async Task A_delete_is_soft_audited_and_published()
    {
        var company = await app.CreateCompanyAsync("Loeschen " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        var created = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Wird gel\u00f6scht", isCustomer = true });
        await client.PostJsonAsync<object, AddressDto>($"{ContactKit.Api}/{created.Id}/addresses", new { kind = "Shipping", city = "Bremen" });

        // the revision the client saw: an old one is a conflict
        using (var stale = await client.DeleteJsonAsync($"{ContactKit.Api}/{created.Id}", new { revision = 0 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        using (var deleted = await client.DeleteJsonAsync($"{ContactKit.Api}/{created.Id}", new { revision = created.Revision }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"{ContactKit.Api}/{created.Id}", UriKind.Relative))).StatusCode);

        var (state, addressStates, events) = await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<ContactsDbContext>();
            var row = await db.Contact.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).SingleAsync(c => c.AppId == created.Id);
            var addresses = await db.ContactAddress.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).Where(x => x.ContactId == row.Id).Select(x => x.UpdateState).ToListAsync();
            var outbox = await db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id).OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync();
            return (row.UpdateState, addresses, outbox);
        });
        Assert.Equal(UpdateState.Deleted, state);
        Assert.All(addressStates, s => Assert.Equal(UpdateState.Deleted, s));
        Assert.Equal([ContactsModule.CreatedEvent, ContactsModule.UpdatedEvent, ContactsModule.DeletedEvent], events.Select(e => e.Type));
        Assert.Contains("Wird gel", events[^1].Payload, StringComparison.Ordinal);

        // the audit log has the creation with the name and the delete, both in the history of the contact
        var audit = await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Audit.AuditTrail>().HistoryAsync(new MatBiz.Contracts.Records.RecordRef(ContactsModule.ContactType, created.Id)));
        Assert.Contains(audit.Items, e => e.Action == "deleted" && e.Record?.Id == created.Id);
        Assert.Contains(audit.Items, e => e.Action == "created" && e.Record?.Id == created.Id && e.Changes.Any(c => c.Field == "Name" && c.New == "Wird gel\u00f6scht"));
        Assert.Contains(audit.Items, e => e.Record?.Type == "contacts.contactAddress");
    }

    [DatabaseFact]
    public async Task A_contact_used_by_a_retained_document_is_locked_not_deleted()
    {
        var usage = new FakeContactUsage();
        await using var own = BizFactory.With(services => services.AddSingleton<IContactUsage>(usage));
        var company = await own.CreateCompanyAsync("Sperre");
        var admin = TestActors.Admin(company.Id);
        var used = await own.CreateContactAsync(admin, ContactKit.Company("Mit Rechnung"));
        var old = await own.CreateContactAsync(admin, ContactKit.Company("Alte Rechnung"));
        var unused = await own.CreateContactAsync(admin, ContactKit.Company("Ohne Beleg"));

        // the clock stands at 15.06.2026: a document of 2025 is kept until the end of 2033, one of 2017 until the end of 2025
        usage.Dates[used.Id] = new DateOnly(2025, 3, 1);
        usage.Dates[old.Id] = new DateOnly(2017, 12, 31);

        Assert.Equal(ContactRemoval.Locked, await own.ContactsAsync(admin, c => c.DeleteAsync(used.Id)));
        Assert.Equal(ContactRemoval.Deleted, await own.ContactsAsync(admin, c => c.DeleteAsync(old.Id)));
        Assert.Equal(ContactRemoval.Deleted, await own.ContactsAsync(admin, c => c.DeleteAsync(unused.Id)));

        // locked: still readable, no longer changeable, offered nowhere, visible in its history
        var locked = await own.ContactsAsync(admin, c => c.GetAsync(used.Id));
        Assert.Equal(ContactStatus.Locked, locked?.Status);
        Assert.Equal(("locked", (string?)null), await ContactKit.RefusedAsync(() => own.ContactsAsync(admin, c => c.UpdateAsync(used.Id, ContactKit.Company("Neu"), null))));
        Assert.Empty(await own.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().SearchAsync("Mit Rechnung")));
        Assert.Empty(await own.ContactsAsync(admin, c => c.PickAsync("Mit Rechnung")));
        Assert.DoesNotContain((await own.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Records.ISearch>().SearchAsync("Mit Rechnung"))).Groups.SelectMany(g => g.Items), h => h.Record.Id == used.Id);
        var history = await own.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Audit.AuditTrail>().HistoryAsync(new MatBiz.Contracts.Records.RecordRef(ContactsModule.ContactType, used.Id)));
        Assert.Contains(history.Items, e => e.Action == "updated" && e.Changes.Any(c => c.Field == "Status" && c.New == "Locked"));
        Assert.Null(await own.ContactsAsync(admin, c => c.GetAsync(old.Id)));
    }

    /// <summary>The documents of a test: the date of the youngest document per contact.</summary>
    private sealed class FakeContactUsage : IContactUsage
    {
        public Dictionary<Guid, DateOnly> Dates { get; } = [];

        public Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default) =>
            Task.FromResult(Dates.TryGetValue(contactAppId, out var date) ? date : (DateOnly?)null);
    }
}
