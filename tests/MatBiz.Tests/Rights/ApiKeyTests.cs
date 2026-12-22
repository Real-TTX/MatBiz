using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>The keys of other programs (K-04, port of generation 2's <c>PlatformTests</c> on API keys).</summary>
[Collection(AppCollection.Name)]
public sealed class ApiKeyTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_key_has_exactly_its_rights_and_a_revoked_key_nothing()
    {
        var company = await app.CreateCompanyAsync("Schluessel " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var created = await app.AsAsync(admin, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Shop", [SampleModule.NotesRead])));

        var identity = await Authenticate(created.Secret);
        Assert.NotNull(identity);
        Assert.Equal((created.Key.Id, company.Id, "Shop"), (identity.KeyId, identity.CompanyId, identity.Name));
        Assert.Equal([SampleModule.NotesRead], identity.Rights);

        // its actor: no person, never an administrator, the channel of keys, exactly its rights
        var actor = identity.ToActor("de", "c-1");
        Assert.Equal(((long?)null, false, BizChannel.Key, "API-Schl\u00fcssel Shop", (long?)company.Id), (actor.PersonId, actor.IsAdmin, actor.Channel, actor.DisplayName, actor.CompanyId));
        Assert.True(actor.Has(SampleModule.NotesRead));
        Assert.False(actor.Has(SampleModule.NotesWrite));
        Assert.False(actor.Has(KernelRights.RolesManage));

        // the key works through the API of the module, as K-16 will let it (the actor of the test door is the key's)
        var program = app.ClientAs(actor);
        Assert.Empty((await program.GetJsonAsync<PageResult<Contracts.Sample.SampleNoteDto>>("/api/apps/v1/sample/notes")).Items);

        // a key that is unknown, of another form or revoked is nobody
        Assert.Null(await Authenticate("mbk_" + new string('x', 32)));
        Assert.Null(await Authenticate("Bearer something"));
        Assert.Null(await Authenticate(null));
        var revoked = await app.AsAsync(admin, sp => RightsKit.Keys(sp).RevokeAsync(created.Key.Id));
        Assert.NotNull(revoked.RevokedDate);
        Assert.False(revoked.IsActive);
        Assert.Null(await Authenticate(created.Secret));

        // it stays in the list, revoked
        var listed = Assert.Single(await app.AsAsync(admin, sp => RightsKit.Keys(sp).ListAsync()));
        Assert.Equal((created.Key.Id, false), (listed.Id, listed.IsActive));
    }

    [DatabaseFact]
    public async Task A_key_never_gets_more_than_its_creator()
    {
        var company = await app.CreateCompanyAsync("Hoechstens " + CompanyTests.Tag());
        var creator = TestActors.Person(company.Id, KernelRights.ApiKeysManage, SampleModule.NotesRead);

        var refused = await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(creator, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Mehr", [SampleModule.NotesRead, SampleModule.NotesWrite]))));
        Assert.Equal(("right_not_yours", nameof(ApiKeyInput.Rights)), (refused.Code, refused.Field));
        Assert.Equal("unknown_right", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(creator, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Fremd", ["nothing.at.all"]))))).Code);
        Assert.Equal("required", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(creator, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput(" ", []))))).Code);

        var created = await app.AsAsync(creator, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Genug", [SampleModule.NotesRead])));
        Assert.Equal([SampleModule.NotesRead], created.Key.Rights);

        // without the right to manage keys nothing goes
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(TestActors.Person(company.Id, SampleModule.NotesRead), sp => RightsKit.Keys(sp).ListAsync()))).Code);

        // a right of a module that is off later is gone from the key
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().DisableAsync(Contracts.Modules.ModuleIds.Sample));
        Assert.Empty((await Authenticate(created.Secret))!.Rights);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().EnableAsync(Contracts.Modules.ModuleIds.Sample, false));
        Assert.Equal([SampleModule.NotesRead], (await Authenticate(created.Secret))!.Rights);
    }

    [DatabaseFact]
    public async Task Only_the_hash_is_stored_and_the_key_is_shown_once()
    {
        var company = await app.CreateCompanyAsync("Hash " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var created = await app.AsAsync(admin, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Lager", [])));
        Assert.StartsWith(ApiKeyService.Prefix, created.Secret, StringComparison.Ordinal);
        Assert.Equal(ApiKeyService.Prefix.Length + ApiKeyService.RandomLength, created.Secret.Length);
        Assert.Matches("^mbk_[A-Za-z0-9]{32}$", created.Secret);
        Assert.Equal(created.Secret[..12], created.Key.Prefix);

        var row = await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<ApiKey>().AsNoTracking().SingleAsync());
        Assert.Equal(ApiKeyService.Hash(created.Secret), row.KeyHash);
        Assert.Equal(64, row.KeyHash.Length);
        Assert.Equal(created.Secret[..12], row.Prefix);
        Assert.DoesNotContain(created.Secret, string.Join("|", row.Name, row.Prefix, row.KeyHash, row.Rights), StringComparison.Ordinal);

        // the list never carries the key itself, nor does the audit log carry the hash
        Assert.DoesNotContain(typeof(ApiKeyDto).GetProperties(), p => p.Name is "Secret" or "KeyHash");
        var audit = await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<Kernel.Audit.AuditLog>().AsNoTracking()
            .Where(a => a.RecordId == created.Key.Id).Select(a => a.Changes).ToListAsync());
        Assert.NotEmpty(audit);
        Assert.All(audit, changes => Assert.DoesNotContain(row.KeyHash, changes ?? string.Empty, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task An_expired_key_and_a_key_of_a_deactivated_company_are_refused()
    {
        // an app of its own: the test moves its clock
        await using var own = new BizFactory();
        var company = await own.CreateCompanyAsync("Ablauf " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var now = own.Clock.GetUtcNow().UtcDateTime;
        Assert.Equal("expired", (await Assert.ThrowsAnyAsync<BizException>(() =>
            own.AsAsync(admin, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Gestern", [], now.AddDays(-1)))))).Code);

        var expiring = await own.AsAsync(admin, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Morgen", [], now.AddDays(1))));
        var lasting = await own.AsAsync(admin, sp => RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Immer", [])));
        Assert.NotNull(await Authenticate(own, expiring.Secret));

        // the last use is written, at most once a minute
        var used = (await own.AsAsync(admin, sp => RightsKit.Keys(sp).ListAsync())).Single(k => k.Id == expiring.Key.Id);
        Assert.Equal(now, used.LastUsedDate);
        own.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.NotNull(await Authenticate(own, expiring.Secret));
        Assert.Equal(now, (await own.AsAsync(admin, sp => RightsKit.Keys(sp).ListAsync())).Single(k => k.Id == expiring.Key.Id).LastUsedDate);

        own.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Null(await Authenticate(own, expiring.Secret));
        Assert.False((await own.AsAsync(admin, sp => RightsKit.Keys(sp).ListAsync())).Single(k => k.Id == expiring.Key.Id).IsActive);
        Assert.NotNull(await Authenticate(own, lasting.Secret));

        // a company out of use: none of its keys works
        await own.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().SetActiveAsync(company.AppId, false));
        Assert.Null(await Authenticate(own, lasting.Secret));
    }

    private Task<ApiKeyIdentity?> Authenticate(string? key) => Authenticate(app, key);

    private static Task<ApiKeyIdentity?> Authenticate(BizFactory factory, string? key) =>
        factory.InScopeAsync(sp => RightsKit.Keys(sp).AuthenticateAsync(key));
}
