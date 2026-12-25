using System.Globalization;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary><c>GET changes</c> (K-16): the one stream for the cache of a client, with the test modules alpha and beta.</summary>
[Collection(ClientCollection.Name)]
public sealed class ChangesTests(ClientFactory app)
{
    [DatabaseFact]
    public async Task The_feed_names_what_changed_and_what_was_deleted()
    {
        var company = await app.CreateCompanyAsync("Strom");
        var admin = TestActors.Admin(company.Id);
        var ids = await app.AddThingsAsync(admin, 2);
        await app.RenameAsync(admin, ids[0], "Neu");
        await app.DeleteAsync(admin, ids[1]);
        var client = app.ClientAs(admin);

        var first = await ChangesAsync(client, null);
        Assert.True(first.Full);
        Assert.False(first.HasMore);
        var changed = Assert.Single(first.Changes, c => c.Id == ids[0]);
        Assert.Equal(("alpha", "alpha.thing", false, 2L), (changed.Module, changed.Type, changed.Deleted, changed.Revision));
        Assert.Equal("Neu", changed.Record!.Value.GetProperty("title").GetString());
        var deleted = Assert.Single(first.Changes, c => c.Id == ids[1]);
        Assert.True(deleted.Deleted);
        Assert.Null(deleted.Record);

        var none = await ChangesAsync(client, first.Cursor);
        Assert.False(none.Full);
        Assert.Empty(none.Changes);

        var more = await app.AddThingsAsync(admin, 1);
        var next = await ChangesAsync(client, none.Cursor);
        Assert.False(next.Full);
        Assert.Equal(more, next.Changes.Select(c => c.Id));
    }

    [DatabaseFact]
    public async Task The_feed_pages_at_2000_and_loses_no_entry()
    {
        var company = await app.CreateCompanyAsync("Seiten");
        var admin = TestActors.Admin(company.Id);
        var ids = await app.AddThingsAsync(admin, 2500);
        var client = app.ClientAs(admin);

        // a page reads 2000 lines of the log: the company's own records and then the things; a record changed twice in it is one entry
        // (K-22: the modules of a new company are written off, then its choice switches them on: at most one line more for each of them)
        var page = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;
        Assert.InRange(page.Changes.Count, 2000 - app.Services.GetRequiredService<IModules>().All.Count, 2000);
        var first = await ChangesAsync(client, null);
        Assert.True(first.HasMore);
        var second = await ChangesAsync(client, first.Cursor);
        Assert.Equal(2500, first.Changes.Count + second.Changes.Count);
        Assert.False(second.HasMore);
        Assert.False(second.Full);

        Assert.Equal(ids.Order(), first.Changes.Concat(second.Changes).Select(c => c.Id).Order());
    }

    [DatabaseFact]
    public async Task A_transaction_that_commits_late_is_not_skipped()
    {
        var company = await app.CreateCompanyAsync("Spaet");
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        var start = await ChangesAsync(client, null);

        var cursor = start.Cursor;
        var seen = new List<Guid>();
        Guid late = Guid.Empty;
        List<Guid> early = [];
        await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<AlphaDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var thing = new Thing { Title = "Spaet" };
            db.Thing.Add(thing);
            await db.SaveChangesAsync();
            late = thing.AppId;

            // another transaction commits while this one is still open: the stream waits for the open one
            early = await app.AddThingsAsync(admin, 1, title: "Frueh");
            var meanwhile = await ChangesAsync(client, cursor);
            seen.AddRange(meanwhile.Changes.Select(c => c.Id));
            cursor = meanwhile.Cursor;
            await transaction.CommitAsync();
        });

        var after = await ChangesAsync(client, cursor);
        seen.AddRange(after.Changes.Select(c => c.Id));
        Assert.Contains(late, seen);
        Assert.Contains(early[0], seen);
    }

    [DatabaseFact]
    public async Task A_cursor_of_another_company_answers_full()
    {
        var one = await app.CreateCompanyAsync("Eins");
        var two = await app.CreateCompanyAsync("Zwei");
        await app.AddThingsAsync(TestActors.Admin(one.Id), 1);
        await app.AddThingsAsync(TestActors.Admin(two.Id), 1);
        var cursor = (await ChangesAsync(app.ClientAs(TestActors.Admin(one.Id)), null)).Cursor;

        var other = await ChangesAsync(app.ClientAs(TestActors.Admin(two.Id)), cursor);
        Assert.True(other.Full);
        Assert.Single(other.Changes);

        var nonsense = await ChangesAsync(app.ClientAs(TestActors.Admin(two.Id)), "not-a-cursor");
        Assert.True(nonsense.Full);
    }

    [DatabaseFact]
    public async Task Records_the_person_may_not_read_do_not_appear()
    {
        var company = await app.CreateCompanyAsync("Rechte");
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync("beta", withRequirements: true));
        var alpha = await app.AddThingsAsync(admin, 1);
        var beta = await app.AddThingsAsync(admin, 1, inBeta: true);

        var reader = await ChangesAsync(app.ClientAs(TestActors.Person(company.Id, AlphaModule.Read)), null);
        Assert.Equal(alpha, reader.Changes.Select(c => c.Id));

        var writer = await ChangesAsync(app.ClientAs(TestActors.Person(company.Id, AlphaModule.Read, BetaModule.Write)), null);
        Assert.Equal(alpha.Concat(beta).Order(), writer.Changes.Select(c => c.Id).Order());
        Assert.Equal("beta", Assert.Single(writer.Changes, c => c.Id == beta[0]).Module);
    }

    [DatabaseFact]
    public async Task Entries_of_a_module_that_is_off_are_left_out()
    {
        var company = await app.CreateCompanyAsync("Aus");
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync("beta", withRequirements: true));
        var alpha = await app.AddThingsAsync(admin, 1);
        var beta = await app.AddThingsAsync(admin, 1, inBeta: true);
        var client = app.ClientAs(admin);
        var on = await ChangesAsync(client, null);
        Assert.Equal(2, on.Changes.Count);

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync("beta"));
        var off = await ChangesAsync(client, on.Cursor);

        // what the client sees changed: it starts again, without beta
        Assert.True(off.Full);
        Assert.Equal(alpha, off.Changes.Select(c => c.Id));
        Assert.DoesNotContain(off.Changes, c => c.Id == beta[0]);
    }

    [DatabaseFact]
    public async Task A_cursor_whose_line_is_gone_or_is_another_one_answers_full()
    {
        var company = await app.CreateCompanyAsync("Zurueck");
        var admin = TestActors.Admin(company.Id);
        await app.AddThingsAsync(admin, 2);
        var client = app.ClientAs(admin);
        var start = await ChangesAsync(client, null);
        await app.AddThingsAsync(admin, 1);
        var seen = await ChangesAsync(client, start.Cursor);
        Assert.False(seen.Full);

        // the database goes back to an earlier state: the last line is not there any more …
        await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<ChangeLog>()
            .Where(l => l.CompanyId == company.Id && l.Seq == Position(seen.Cursor)).ExecuteDeleteAsync());
        Assert.True((await ChangesAsync(client, seen.Cursor)).Full);
        var good = await ChangesAsync(client, start.Cursor);
        Assert.False(good.Full);

        // … or its number was given out again, for another record
        await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<ChangeLog>()
            .Where(l => l.CompanyId == company.Id && l.Seq == Position(start.Cursor)).ExecuteUpdateAsync(u => u.SetProperty(l => l.AppId, Guid.NewGuid())));
        Assert.True((await ChangesAsync(client, start.Cursor)).Full);
    }

    [DatabaseFact]
    public async Task A_cursor_of_a_server_before_a_field_was_added_answers_full()
    {
        var company = await app.CreateCompanyAsync("Fassung");
        var admin = TestActors.Admin(company.Id);
        var ids = await app.AddThingsAsync(admin, 2);
        var client = app.ClientAs(admin);
        var start = await ChangesAsync(client, null);
        Assert.False((await ChangesAsync(client, start.Cursor)).Full);

        // version 2 did not know the main contact of a contact: such a cache has it nowhere, and no line of the log tells
        var parts = Parts(start.Cursor);
        parts[0] = "2";
        var old = Convert.ToBase64String(Encoding.ASCII.GetBytes(string.Join('.', parts))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var anew = await ChangesAsync(client, old);
        Assert.True(anew.Full);
        Assert.Equal(ids.Order(), anew.Changes.Select(c => c.Id).Order());
        Assert.False((await ChangesAsync(client, anew.Cursor)).Full); // once
    }

    // the place in the log a cursor stands at: opaque for a client, here the test plays the database
    private static long Position(string cursor) => long.Parse(Parts(cursor)[2], CultureInfo.InvariantCulture);

    private static string[] Parts(string cursor)
    {
        var text = cursor.Replace('-', '+').Replace('_', '/');
        return Encoding.ASCII.GetString(Convert.FromBase64String(text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '='))).Split('.');
    }

    // the kernel's own records (the company, its roles, the state of its modules) are in the stream too; these tests look at the things
    private static ChangesDto Things(ChangesDto changes) =>
        changes with { Changes = [.. changes.Changes.Where(c => c.Module is "alpha" or "beta")] };

    private static async Task<ChangesDto> ChangesAsync(HttpClient client, string? cursor)
    {
        var json = await client.JsonAsync(ClientKit.Api + "changes" + (cursor is null ? string.Empty : "?since=" + Uri.EscapeDataString(cursor)));
        return Things(json.Deserialize<ChangesDto>(PageKit.Json)!);
    }
}
