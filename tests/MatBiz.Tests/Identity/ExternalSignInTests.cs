using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Data;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Identity;

/// <summary>How a person signed in by MatIdentity becomes an account (<see cref="IExternalSignIn"/>, C-02; port of generation 2).</summary>
[Collection(IdentityCollection.Name)]
public sealed class ExternalSignInTests(IdentityFactory app)
{
    [DatabaseFact]
    public async Task A_new_person_becomes_a_user_with_the_role_of_the_claim()
    {
        var subject = IdentityFactory.Subject();

        var result = await app.ResolveAsync(new ExternalPerson(subject, "Neu." + subject + "@Example.test", true, "Nora Neu", "nora", "admin"));

        Assert.Equal(ExternalSignInOutcome.Created, result.Outcome);
        var account = await app.AccountAsync(result.Person!.Id);
        Assert.Equal(subject, account.IdentitySubject);
        Assert.Equal("Nora Neu", account.DisplayName);
        Assert.Equal(("neu." + subject + "@example.test").ToLowerInvariant(), account.Email);
        Assert.Equal(AccountRole.Admin, account.Role);
        Assert.Null(account.PasswordHash);
        Assert.NotNull(account.IdentityLinkedAt);

        // the second time the same account, found by sub (another address changes nothing)
        var again = await app.ResolveAsync(new ExternalPerson(subject, "other@example.test", true, "Other", null, "admin"));
        Assert.Equal(ExternalSignInOutcome.SignedIn, again.Outcome);
        Assert.Equal(account.Id, again.Person!.Id);
    }

    [DatabaseFact]
    public async Task Without_a_name_the_preferred_username_is_used_and_without_a_role_claim_the_account_is_a_user()
    {
        var subject = IdentityFactory.Subject();

        var result = await app.ResolveAsync(new ExternalPerson(subject, subject + "@example.test", false, null, "bert", null));

        var account = await app.AccountAsync(result.Person!.Id);
        Assert.Equal("bert", account.DisplayName);
        Assert.Equal(AccountRole.User, account.Role);

        // neither: the part of the address before the @
        var plain = IdentityFactory.Subject();
        var other = await app.ResolveAsync(new ExternalPerson(plain, "carla." + plain + "@example.test", false, " ", null, "something"));
        Assert.Equal("carla." + plain, (await app.AccountAsync(other.Person!.Id)).DisplayName);
        Assert.Equal(AccountRole.User, (await app.AccountAsync(other.Person!.Id)).Role);
    }

    [DatabaseFact]
    public async Task An_existing_account_with_the_same_email_is_not_entered_by_the_address()
    {
        var anna = await app.CreateAccountAsync();
        var count = await CountAsync();

        var result = await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), anna.Email.ToUpperInvariant(), true, "Anna", null, "admin"));

        Assert.Equal(ExternalSignInOutcome.LinkRequired, result.Outcome);
        Assert.Equal(anna.AppId, result.LinkAccountId);
        var stored = await app.AccountAsync(anna.PersonId);
        Assert.Null(stored.IdentitySubject);
        Assert.Equal(AccountRole.User, stored.Role);
        Assert.Equal(count, await CountAsync());
    }

    [DatabaseFact]
    public async Task A_match_that_is_linked_to_another_subject_switched_off_or_deleted_is_refused()
    {
        var linked = await app.CreateAccountAsync();
        var off = await app.CreateAccountAsync();
        var deleted = await app.CreateAccountAsync();
        await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            (await db.Account.SingleAsync(a => a.Id == linked.PersonId)).IdentitySubject = IdentityFactory.Subject();
            (await db.Account.SingleAsync(a => a.Id == off.PersonId)).IsActive = false;
            (await db.Account.SingleAsync(a => a.Id == deleted.PersonId)).UpdateState = UpdateState.Deleted;
            return await db.SaveChangesAsync();
        });
        var count = await CountAsync();

        foreach (var (match, reason) in new[] { (linked, ExternalSignInReasons.LinkedElsewhere), (off, ExternalSignInReasons.Inactive), (deleted, ExternalSignInReasons.Deleted) })
        {
            var result = await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), match.Email, true, "X", null, null));
            Assert.Equal(ExternalSignInOutcome.Refused, result.Outcome);
            Assert.Equal(reason, result.Reason);
        }

        Assert.Equal(count, await CountAsync());
    }

    [DatabaseFact]
    public async Task The_role_claim_wins_at_every_sign_in_and_without_it_the_local_role_stays()
    {
        var subject = IdentityFactory.Subject();
        var email = subject + "@example.test";
        async Task<AccountRole> RoleAfter(string? claim) =>
            (await app.AccountAsync((await app.ResolveAsync(new ExternalPerson(subject, email, true, "R", null, claim))).Person!.Id)).Role;

        Assert.Equal(AccountRole.User, await RoleAfter("user"));
        Assert.Equal(AccountRole.Admin, await RoleAfter("admin"));
        Assert.Equal(AccountRole.Admin, await RoleAfter(null));
        Assert.Equal(AccountRole.Admin, await RoleAfter("something-else"));
        Assert.Equal(AccountRole.User, await RoleAfter("user"));
    }

    [DatabaseFact]
    public async Task The_last_administrator_is_not_demoted_by_a_claim()
    {
        await using var own = new IdentityFactory();
        var subject = IdentityFactory.Subject();
        var admin = await own.ResolveAsync(new ExternalPerson(subject, subject + "@example.test", true, "Last", null, "admin"));

        // the only administrator of its own installation
        var demoted = await own.ResolveAsync(new ExternalPerson(subject, subject + "@example.test", true, "Last", null, "user"));

        Assert.Equal(admin.Person!.Id, demoted.Person!.Id);
        Assert.Equal(AccountRole.Admin, (await own.AccountAsync(admin.Person.Id)).Role);

        // with a second administrator the claim wins
        await own.CreateAccountAsync(role: AccountRole.Admin);
        await own.ResolveAsync(new ExternalPerson(subject, subject + "@example.test", true, "Last", null, "user"));
        Assert.Equal(AccountRole.User, (await own.AccountAsync(admin.Person.Id)).Role);
    }

    [DatabaseFact]
    public async Task A_switched_off_or_deleted_user_stays_out_and_no_subject_is_refused()
    {
        var off = IdentityFactory.Subject();
        var gone = IdentityFactory.Subject();
        var offId = (await app.ResolveAsync(new ExternalPerson(off, off + "@example.test", true, "Off", null, null))).Person!.Id;
        var goneId = (await app.ResolveAsync(new ExternalPerson(gone, gone + "@example.test", true, "Gone", null, null))).Person!.Id;
        await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            (await db.Account.SingleAsync(a => a.Id == offId)).IsActive = false;
            (await db.Account.SingleAsync(a => a.Id == goneId)).UpdateState = UpdateState.Deleted;
            return await db.SaveChangesAsync();
        });

        Assert.Equal(ExternalSignInReasons.Inactive, (await app.ResolveAsync(new ExternalPerson(off, null, true, "Off", null, "admin"))).Reason);
        Assert.Equal(ExternalSignInReasons.Deleted, (await app.ResolveAsync(new ExternalPerson(gone, null, true, "Gone", null, "admin"))).Reason);
        Assert.Equal(ExternalSignInReasons.NoSubject, (await app.ResolveAsync(new ExternalPerson(" ", "x@example.test", true, "X", null, null))).Reason);
        Assert.Equal(AccountRole.User, (await app.AccountAsync(offId)).Role);
    }

    [DatabaseFact]
    public async Task A_person_without_an_address_gets_no_account_and_neither_does_an_invalid_one()
    {
        var count = await CountAsync();

        Assert.Equal(ExternalSignInReasons.NoEmail, (await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), null, true, "N", "n", "admin"))).Reason);
        Assert.Equal(ExternalSignInReasons.NoEmail, (await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), "  ", true, "N", "n", null))).Reason);
        Assert.Equal(ExternalSignInReasons.InvalidEmail, (await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), "kein-at", true, "N", null, null))).Reason);
        Assert.Equal(count, await CountAsync());
    }

    [DatabaseFact]
    public async Task After_its_password_the_account_is_linked_once_and_a_taken_subject_is_not_linked_again()
    {
        var anna = await app.CreateAccountAsync();
        var bert = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();

        var (first, again, other) = await app.InScopeAsync(async sp =>
        {
            var external = sp.GetRequiredService<IExternalSignIn>();
            var first = await external.LinkAsync(anna.AppId, new ExternalPerson(subject, anna.Email, false, null, null, "admin"));
            var again = await external.LinkAsync(anna.AppId, new ExternalPerson(IdentityFactory.Subject(), anna.Email, false, null, null, null));
            var other = await external.LinkAsync(bert.AppId, new ExternalPerson(subject, bert.Email, false, null, null, null));
            return (first, again, other);
        });

        Assert.True(first.Succeeded);
        Assert.Equal(ExternalSignInReasons.LinkedElsewhere, again.Reason);
        Assert.Equal(ExternalSignInReasons.LinkedElsewhere, other.Reason);
        Assert.Equal(subject, (await app.AccountAsync(anna.PersonId)).IdentitySubject);
        Assert.Equal(AccountRole.Admin, (await app.AccountAsync(anna.PersonId)).Role);
        Assert.Null((await app.AccountAsync(bert.PersonId)).IdentitySubject);
        Assert.Equal(anna.PersonId, (await app.ResolveAsync(new ExternalPerson(subject, null, false, null, null, null))).Person!.Id);
    }

    [DatabaseFact]
    public async Task Only_an_administrator_unlinks_and_only_an_account_with_a_password()
    {
        var withPassword = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        await app.InScopeAsync(sp => sp.GetRequiredService<IExternalSignIn>().LinkAsync(withPassword.AppId, new ExternalPerson(subject, withPassword.Email, true, null, null, null)));
        var created = await app.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), IdentityFactory.Subject() + "@example.test", true, "Ohne", null, null));
        var withoutPassword = await app.AccountAsync(created.Person!.Id);

        var forbidden = await Assert.ThrowsAsync<Contracts.BizException>(() =>
            app.AsAsync(TestActors.Member(withPassword.PersonId), sp => sp.GetRequiredService<IExternalSignIn>().UnlinkAsync(withPassword.AppId)));
        Assert.Equal("forbidden", forbidden.Code);

        var noPassword = await Assert.ThrowsAsync<Contracts.BizException>(() =>
            app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IExternalSignIn>().UnlinkAsync(withoutPassword.AppId)));
        Assert.Equal("no_password", noPassword.Code);
        Assert.NotNull((await app.AccountAsync(withoutPassword.Id)).IdentitySubject);

        await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IExternalSignIn>().UnlinkAsync(withPassword.AppId));
        var unlinked = await app.AccountAsync(withPassword.PersonId);
        Assert.Null(unlinked.IdentitySubject);
        Assert.Null(unlinked.IdentityLinkedAt);
        Assert.True(await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<Kernel.Audit.AuditLog>()
            .AnyAsync(a => a.Action == "account.unlinked" && a.RecordId == withPassword.AppId)));
    }

    private Task<int> CountAsync() => app.InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().Account.IgnoreQueryFilters().CountAsync());
}
