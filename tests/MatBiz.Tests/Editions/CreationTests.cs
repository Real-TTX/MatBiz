using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>
/// The app of the creation tests (K-22): the usual test modules (alpha core, beta an extension that requires alpha, gamma an extension), the
/// sample module (core), and the test industry <c>werkstatt</c> that switches beta on.
/// </summary>
public sealed class CreationFactory : BizFactory
{
    /// <summary>The test industry: beta, and with it alpha.</summary>
    public const string Werkstatt = """
        {
          "id": "werkstatt",
          "version": 2,
          "icon": "wrench",
          "order": 50,
          "modules": { "on": ["beta"] }
        }
        """;

    static CreationFactory() => TextCatalog.AddSource(typeof(CreationFactory).Assembly);

    public CreationFactory()
        : this(new ModuleProbe())
    {
    }

    private CreationFactory(ModuleProbe probe)
        : base(services =>
        {
            services.AddSingleton(probe);
            foreach (var module in ModuleFactory.Usual)
            {
                services.AddBizModule(module);
            }

            services.AddSingleton(new EditionSource("werkstatt.json", Werkstatt));
        })
    {
        Probe = probe;
    }

    /// <summary>What the test modules saw.</summary>
    public ModuleProbe Probe { get; }

    /// <summary>The register.</summary>
    public IModules Modules => Services.GetRequiredService<IModules>();

    /// <summary>Creates a company with <paramref name="edition"/> as the system; returns what was done and the company's key.</summary>
    public Task<(CompanyCreatedDto Created, long Id)> CreateAsync(string name, string? edition) =>
        AsAsync(TestActors.System(null), async sp =>
        {
            var created = await sp.GetRequiredService<CompanyCreationService>().CreateAsync(new CompanyInput { Name = name + " " + Tag() }, edition);
            var id = await sp.GetRequiredService<CompanyService>().IdOfAsync(created.CompanyId) ?? throw new InvalidOperationException("The company is gone.");
            return (created, id);
        });

    /// <summary>The industry <paramref name="company"/> chose.</summary>
    public Task<CompanyEditionDto?> EditionOfAsync(long company) =>
        AsAsync(TestActors.System(company), sp => sp.GetRequiredService<EditionService>().CurrentAsync());

    /// <summary>The modules that are on in <paramref name="company"/>.</summary>
    public IReadOnlyList<string> On(long company) => [.. Modules.On(company).Select(m => m.Id)];

    public static string Tag() => Guid.NewGuid().ToString("N")[..6];
}

/// <summary>Creating a company with its industry (K-22): no module before it, the industry's modules, own choice, an unknown one, a failure.</summary>
public sealed class CreationTests(CreationFactory app) : IClassFixture<CreationFactory>
{
    [DatabaseFact]
    public async Task A_new_company_has_no_module_before_its_edition_is_applied()
    {
        var made = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().CreateAsync(new CompanyInput { Name = "Ohne " + CreationFactory.Tag() }));
        var id = (await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().IdOfAsync(made.Id)))!.Value;

        Assert.Empty(app.On(id));
        foreach (var module in new[] { "alpha", "beta", "gamma", "sample" })
        {
            Assert.False(app.Modules.IsOn(module, id), module + " is off");
        }

        Assert.DoesNotContain(app.Probe.Enables, e => e.Company == id);
        Assert.Null(await app.EditionOfAsync(id));
        using var none = await app.ClientAs(TestActors.Admin(id)).GetAsync(new Uri("/api/apps/v1/editions/current", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
    }

    [DatabaseFact]
    public async Task An_edition_switches_on_its_modules_with_their_requirements()
    {
        var (created, id) = await app.CreateAsync("Werkstatt", "werkstatt");

        Assert.True(created.Edition.Succeeded, string.Join(" ", created.Edition.Problems.Select(p => p.Message)));
        Assert.Equal(("werkstatt", 2), (created.Edition.Id, created.Edition.Version));
        Assert.Equal(["alpha", "beta"], app.On(id));
        Assert.Equal(["alpha", "beta"], app.Probe.Enables.Where(e => e.Company == id).Select(e => e.Module));
        Assert.All(app.Probe.Enables.Where(e => e.Company == id), e => Assert.True(e.FirstTime));
        var edition = await app.EditionOfAsync(id);
        Assert.Equal(("werkstatt", false), (edition!.Id, edition.IsOwnChoice));
    }

    [DatabaseFact]
    public async Task Own_choice_switches_on_every_core_module_and_no_extension()
    {
        foreach (var own in new[] { null, string.Empty })
        {
            var (created, id) = await app.CreateAsync("Eigene", own);

            Assert.True(created.Edition.Succeeded, string.Join(" ", created.Edition.Problems.Select(p => p.Message)));
            Assert.Equal(["alpha", "sample"], ProductModules.Without(app.On(id)));
            Assert.False(app.Modules.IsOn("beta", id));
            Assert.False(app.Modules.IsOn("gamma", id));
            var edition = await app.EditionOfAsync(id);
            Assert.NotNull(edition);
            Assert.Equal((string.Empty, true), (edition.Id, edition.IsOwnChoice));
        }
    }

    [DatabaseFact]
    public async Task An_unknown_edition_is_refused_at_its_field_and_no_company_is_made()
    {
        var name = "Unbekannt " + CreationFactory.Tag();
        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.System(null), sp =>
            sp.GetRequiredService<CompanyCreationService>().CreateAsync(new CompanyInput { Name = name }, "gibtsnicht")));

        Assert.Equal(("edition_unknown", "edition"), (refused.Code, refused.Field));
        var found = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().ListAsync(new CompanyQuery(name)));
        Assert.Equal(0, found.Matching);
    }

    [DatabaseFact]
    public async Task A_failing_OnEnabledAsync_keeps_the_company_and_names_the_module()
    {
        app.Probe.Failing["alpha"] = true;
        (CompanyCreatedDto Created, long Id) made;
        try
        {
            made = await app.CreateAsync("Kaputt", "werkstatt");
        }
        finally
        {
            app.Probe.Failing.TryRemove("alpha", out _);
        }

        var (created, id) = made;
        Assert.False(created.Edition.Succeeded);
        var problem = created.Edition.Problems.First(p => p.Key == "alpha");
        Assert.Equal(EditionRules.Modules, problem.Section);
        Assert.Contains("alpha fails on purpose.", problem.Message, StringComparison.Ordinal);
        Assert.Empty(app.On(id));

        // the company stays, its industry is noted: applying again on the page "Module" catches up
        var company = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().GetAsync(created.CompanyId));
        Assert.NotNull(company);
        Assert.Equal("werkstatt", (await app.EditionOfAsync(id))!.Id);
        var again = await app.AsAsync(TestActors.System(id), sp => sp.GetRequiredService<EditionService>().ApplyAsync("werkstatt"));
        Assert.True(again.Succeeded);
        Assert.Equal(["alpha", "beta"], app.On(id));
    }

    [DatabaseFact]
    public async Task The_choices_are_the_editions_and_last_own_choice_with_their_modules()
    {
        var choices = await app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyCreationService>().ChoicesAsync());

        Assert.Equal(["dienstleistung", "handwerk", "produktion", "gastronomie", "grosshandel", "werkstatt", "muster", string.Empty], choices.Select(c => c.Id));
        var werkstatt = choices[5];
        Assert.Equal(2, werkstatt.ModuleCount);
        var own = choices[^1];
        Assert.True(own.IsOwnChoice);
        Assert.Equal(("Eigene Auswahl", 2 + ProductModules.Core.Count), (own.Name, own.ModuleCount));
        Assert.Equal(1, choices[6].ModuleCount); // muster: sample; the other id it names is never a module
    }

    [DatabaseFact]
    public async Task The_page_of_a_new_company_asks_for_the_edition_and_applies_it()
    {
        var admin = app.ClientAs(TestActors.Administrator());
        var page = await admin.AssertPageAsync("/Settings/Companies/Edit");
        Assert.Contains("data-edition=\"werkstatt\"", page, StringComparison.Ordinal);
        Assert.Matches("<input type=\"radio\" id=\"edition-own\" name=\"Edition\" value=\"\" checked=\"checked\"", page);
        Assert.Contains($"Eigene Auswahl schaltet {2 + ProductModules.Core.Count} Module ein:", WebUtility.HtmlDecode(page), StringComparison.Ordinal);

        var tag = CreationFactory.Tag();
        using (var unknown = await admin.PostFormAsync("/Settings/Companies/Edit", new Dictionary<string, string> { ["Name"] = "Seite " + tag, ["Country"] = "DE", ["Edition"] = "gibtsnicht" }))
        {
            Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
            Assert.Contains("Die Branche \u201egibtsnicht\u201c gibt es nicht.", WebUtility.HtmlDecode(await unknown.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var created = await admin.PostFormAsync("/Settings/Companies/Edit", new Dictionary<string, string> { ["Name"] = "Seite " + tag, ["Country"] = "DE", ["Edition"] = "werkstatt" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.Equal("/Settings/Companies", created.Headers.Location?.OriginalString);
        }

        var company = await app.AsAsync(TestActors.System(null), async sp => (await sp.GetRequiredService<CompanyService>().ListAsync(new CompanyQuery("Seite " + tag))).Items.Single());
        var id = (await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().IdOfAsync(company.Id)))!.Value;
        Assert.Equal(["alpha", "beta"], app.On(id));

        // an existing company changes its industry on the page "Module", not here
        Assert.DoesNotContain("id=\"edition-choice\"", await admin.AssertPageAsync($"/Settings/Companies/Edit?id={company.Id}"), StringComparison.Ordinal);

        // a failure keeps the company and leads to the page "Module" of it
        app.Probe.Failing["alpha"] = true;
        try
        {
            using var failed = await admin.PostFormAsync("/Settings/Companies/Edit", new Dictionary<string, string> { ["Name"] = "Halb " + tag, ["Country"] = "DE", ["Edition"] = "werkstatt" });
            Assert.Equal(HttpStatusCode.Redirect, failed.StatusCode);
            Assert.Equal("/Settings/Modules", failed.Headers.Location?.OriginalString);
            Assert.Contains(failed.Headers.GetValues("Set-Cookie"), c => c.StartsWith(CompanyResolver.CookieName + "=", StringComparison.Ordinal));
        }
        finally
        {
            app.Probe.Failing.TryRemove("alpha", out _);
        }

        Assert.Single((await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().ListAsync(new CompanyQuery("Halb " + tag)))).Items);
    }
}
