using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Tests.Rights;

/// <summary>The seam to MatIdentity (K-04): without it the own roles decide; when it decides, its answer wins in every company.</summary>
public sealed class ExternalAccessTests
{
    [DatabaseFact]
    public async Task Without_MatIdentity_the_own_roles_decide()
    {
        await using var app = new BizFactory();
        var company = await app.CreateCompanyAsync("Ohne " + CompanyTests.Tag());
        var person = await app.CreatePersonAsync(company.Id, RoleRules.Viewer);

        // the standalone host asks MatAccess only for a person with a subject: until C-02 nobody has one
        Assert.IsType<PlatformAccess>(await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<IExternalAccess>())));
        Assert.False(await app.InScopeAsync(sp => sp.GetRequiredService<IExternalAccess>().IsDecidedAsync(person.PersonId)));
        Assert.Equal([SampleModule.NotesRead], await RightsKit.RightsAsync(app, person.PersonId, company.Id));

        var shown = await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.People(sp).GetAsync(person.PersonId));
        Assert.Equal((false, (string?)null), (shown!.IsDecidedElsewhere, shown.DecidedText));
    }

    [DatabaseFact]
    public async Task When_MatIdentity_decides_its_answer_wins()
    {
        var decides = new DecidingAccess();
        await using var app = BizFactory.With(services => services.Replace(ServiceDescriptor.Singleton<IExternalAccess>(decides)));
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync("Entscheidet A " + tag);
        var b = await app.CreateCompanyAsync("Entscheidet B " + tag);
        var person = await app.CreatePersonAsync(a.Id, RoleRules.Manager);
        await app.AsAsync(TestActors.System(b.Id), sp => RightsKit.People(sp).AddByEmailAsync(person.Email, null));
        var other = await app.CreatePersonAsync(a.Id, RoleRules.Viewer);

        // MatIdentity gives the person "write notes" only: in every company it is a member of, whatever its roles there say
        decides.Persons[person.PersonId] = [PlatformKeys.ToPlatform(SampleModule.NotesWrite)];

        // what MatIdentity says changes with a sign-in through it: C-02 forgets the person's rights then, as this does
        app.Services.GetRequiredService<RightsCache>().Forget(person.PersonId);
        Assert.Equal([SampleModule.NotesWrite], await RightsKit.RightsAsync(app, person.PersonId, a.Id));
        Assert.Equal([SampleModule.NotesWrite], await RightsKit.RightsAsync(app, person.PersonId, b.Id));

        // a person MatIdentity does not decide keeps its own roles
        Assert.Equal([SampleModule.NotesRead], await RightsKit.RightsAsync(app, other.PersonId, a.Id));

        // the page of the person says so
        var shown = await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).GetAsync(person.PersonId));
        Assert.True(shown!.IsDecidedElsewhere);
        Assert.Equal(DecidingAccess.Sentence, shown.DecidedText);
        Assert.Equal([SampleModule.NotesWrite], shown.Rights);
        var list = await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).ListAsync(new Contracts.People.PeopleQuery()));
        Assert.Equal([true, false], list.Items.OrderBy(p => p.PersonId != person.PersonId).Select(p => p.IsDecidedElsewhere));
    }

    [Fact]
    public void A_right_maps_to_its_platform_key_and_back()
    {
        Assert.Equal("contacts-read", PlatformKeys.ToPlatform("contacts.read"));
        Assert.Equal("contacts.read", PlatformKeys.FromPlatform("contacts-read"));
        Assert.Equal("kernel-roles-manage", PlatformKeys.ToPlatform(KernelRights.RolesManage));
        Assert.Equal(KernelRights.RolesManage, PlatformKeys.FromPlatform(PlatformKeys.ToPlatform(KernelRights.RolesManage)));

        // every platform key of a right is a key the platform contract allows
        Assert.True(MatPlatform.MatAccessClaims.IsKey(PlatformKeys.ToPlatform("sample.notes_long.read")));
    }

    /// <summary>A MatIdentity that decides the persons of <see cref="Persons"/>: they have exactly the platform keys listed.</summary>
    private sealed class DecidingAccess : IExternalAccess
    {
        public const string Sentence = "decided elsewhere";

        public System.Collections.Concurrent.ConcurrentDictionary<long, string[]> Persons { get; } = new();

        public Task<bool> HasAsync(long personId, string right, bool fallback, CancellationToken ct = default) =>
            Task.FromResult(Persons.TryGetValue(personId, out var keys) ? keys.Contains(PlatformKeys.ToPlatform(right)) : fallback);

        public Task<bool> IsDecidedAsync(long personId, CancellationToken ct = default) => Task.FromResult(Persons.ContainsKey(personId));

        public string? DecidedText(string language) => Sentence;
    }
}

/// <summary>The form of a right (K-04): <c>module.right</c>, lower case, no dash, at most 64 characters.</summary>
public sealed class RightKeyTests
{
    [Theory]
    [InlineData("contacts.read", true)]
    [InlineData("contacts.contact_list.read", true)]
    [InlineData("contacts-read", false)]
    [InlineData("contacts.contact-list.read", false)]
    [InlineData("Contacts.read", false)]
    [InlineData("contacts.Read", false)]
    [InlineData(".read", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_form_of_a_right(string? key, bool valid) => Assert.Equal(valid, RightKey.IsValid(key));

    [Fact]
    public void A_key_with_a_hyphen_capitals_or_more_than_64_characters_is_refused()
    {
        var longest = "kernel." + new string('a', 57);
        Assert.Equal(64, longest.Length);
        Assert.True(RightKey.IsValid(longest, "kernel"));
        Assert.False(RightKey.IsValid(longest + "a", "kernel"));
        Assert.False(RightKey.IsValid("kernel.roles-manage", "kernel"));
        Assert.False(RightKey.IsValid("kernel.Roles.manage", "kernel"));
        Assert.False(RightKey.IsValid("contacts.read", "kernel"));
        Assert.False(RightKey.IsValid("kernel.", "kernel"));

        // the kernel refuses such a right when it is declared, a module when the register is built
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() => services.AddKernelRight("kernel.roles-manage", "rights.Kernel.RolesManage", RightLevel.Manager));
        Assert.Throws<ArgumentException>(() => services.AddKernelRight("kernel.Roles", "rights.Kernel.RolesManage", RightLevel.Manager));
        Assert.Throws<ArgumentException>(() => services.AddKernelRight(longest + "a", "rights.Kernel.RolesManage", RightLevel.Manager));
        Assert.Throws<ArgumentException>(() => services.AddKernelRight("sample.read", "rights.Kernel.RolesManage", RightLevel.Manager));
        services.AddKernelRight("kernel.things.read", "rights.Kernel.RolesManage", RightLevel.Viewer);
        Assert.Single(services);
    }
}
