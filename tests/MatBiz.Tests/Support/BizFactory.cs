using System.Collections.Concurrent;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace MatBiz.Tests.Support;

/// <summary>
/// The whole app in memory against a real PostgreSQL: a database of its own (<see cref="TestDb"/> on <c>MATBIZ_TEST_DB</c>, created by the
/// app's start) and a data folder of its own, both removed at the end. The start sees <c>MATBIZ__Database__*</c>, <c>MATBIZ_DATA</c>,
/// <c>Modules:Sample=true</c>, the environment <c>Development</c> and none of the platform's variables (<c>MAT_*</c>, <c>MATIDENTITY_*</c>,
/// <c>MATSMTP_*</c>). No background work (<see cref="IHostedService"/> is removed), the clock is <see cref="Clock"/>, and the test door
/// (<see cref="TestBizHost"/>) lets <see cref="ClientAs"/> act as anyone.
/// </summary>
/// <remarks>
/// Share one per test class with <c>[Collection(AppCollection.Name)]</c>, or make one in a test (<c>await using var app = new BizFactory()</c>)
/// when the test needs an app of its own or extra services. <c>Program</c> reads the environment while it starts, so the variables are set
/// for the start only and the tests of this assembly run one after the other (<c>AssemblyInfo.cs</c>). Tests that use it are
/// <see cref="DatabaseFactAttribute"/>: without <c>MATBIZ_TEST_DB</c> they are skipped.
/// </remarks>
public class BizFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Where <see cref="Clock"/> starts: a Monday morning in June 2026 (UTC).</summary>
    public static readonly DateTimeOffset Start = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

    private static readonly string[] PlatformPrefixes = ["MAT_", "MATIDENTITY_", "MATSMTP_"];

    private readonly Action<IServiceCollection>? _services;
    private readonly ConcurrentDictionary<string, BizActor> _actors = new(StringComparer.Ordinal);
    private readonly TestDb? _db;
    private readonly bool _ownsDb = true;
    private bool _cleaned;

    /// <summary>The app as it is.</summary>
    public BizFactory()
        : this(null)
    {
    }

    /// <param name="services">Changes to the services after the app registered its own (extra seeders, fakes).</param>
    protected BizFactory(Action<IServiceCollection>? services)
    {
        _services = services;
        _db = TestDb.Available ? TestDb.Reserve() : null;
    }

    /// <param name="services">Changes to the services after the app registered its own.</param>
    /// <param name="database">A database the test owns: the app uses it and leaves it behind (a second start on the same data).</param>
    protected BizFactory(Action<IServiceCollection>? services, TestDb database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _services = services;
        _db = database;
        _ownsDb = false;
    }

    /// <summary>An app of its own with changes to the services after the app registered its own (extra seeders, fakes).</summary>
    public static BizFactory With(Action<IServiceCollection> services) => new(services);

    /// <summary>The database of this app.</summary>
    public TestDb Database => _db ?? throw NoDatabase();

    /// <summary>The data folder of this app (<c>MATBIZ_DATA</c>).</summary>
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "mbz-fx-" + Guid.NewGuid().ToString("N")[..8]);

    /// <summary>The app's clock (<see cref="TimeProvider"/>): starts at <see cref="Start"/> and moves only when a test moves it.</summary>
    public FakeTimeProvider Clock { get; } = new(Start);

    // ------------------------------------------------------------------------------------------------------------- acting as someone

    /// <summary>Runs <paramref name="action"/> in a scope of its own as <paramref name="actor"/> (<see cref="IBizHost.RunAs"/>).</summary>
    public async Task<T> AsAsync<T>(BizActor actor, Func<IServiceProvider, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = Services.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor))
        {
            return await action(scope.ServiceProvider);
        }
    }

    /// <summary>Runs <paramref name="action"/> in a scope of its own as <paramref name="actor"/> (<see cref="IBizHost.RunAs"/>).</summary>
    public Task AsAsync(BizActor actor, Func<IServiceProvider, Task> action) => AsAsync(actor, async sp =>
    {
        await action(sp);
        return true;
    });

    /// <summary>Runs <paramref name="action"/> in a scope of its own without an actor of its own (<see cref="BizActor.Nobody"/>).</summary>
    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>
    /// A browser (cookies kept) whose requests run as <paramref name="actor"/>: beside the real sign-in (LoginAsync), the test door looks the actor up by
    /// a random value in the header <see cref="TestBizHost.Header"/>.
    /// </summary>
    public HttpClient ClientAs(BizActor actor, bool followRedirects = false)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var token = Guid.NewGuid().ToString("N");
        _actors[token] = actor;
        var client = NewClient(followRedirects);
        client.DefaultRequestHeaders.Add(TestBizHost.Header, token);
        return client;
    }

    // ------------------------------------------------------------------------------------------------------------- companies

    /// <summary>
    /// Creates a company named <paramref name="name"/> with "own choice" (every core module on; K-22) and returns its key for
    /// <see cref="TestActors"/> and its id; <paramref name="members"/> become its members.
    /// </summary>
    public Task<TestCompany> CreateCompanyAsync(string name, params long[] members) => CreateCompanyAsync(name, string.Empty, members);

    /// <summary>
    /// Creates a company named <paramref name="name"/> through <see cref="CompanyCreationService"/> as the system (with every setup step) with
    /// the industry <paramref name="edition"/> (empty: "own choice", every core module) and returns its key for <see cref="TestActors"/> and its
    /// id; <paramref name="members"/> become its members.
    /// </summary>
    public async Task<TestCompany> CreateCompanyAsync(string name, string edition, params long[] members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return await AsAsync(TestActors.System(null), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var created = await sp.GetRequiredService<CompanyCreationService>().CreateAsync(new CompanyInput { Name = name }, edition);
            if (members.Length > 0)
            {
                await sp.GetRequiredService<CompanyMemberService>().SetMembersAsync(created.CompanyId, members);
            }

            var company = await companies.GetAsync(created.CompanyId) ?? throw new InvalidOperationException("The company is gone.");
            var id = await companies.IdOfAsync(company.Id) ?? throw new InvalidOperationException("The company is gone.");
            return new TestCompany(id, company.Id, company.Slug);
        });
    }

    // ------------------------------------------------------------------------------------------------------------- accounts (K-03)

    /// <summary>The password of the accounts of the tests (the test password of every Mat app).</summary>
    public const string TestPassword = AccountDemo.DefaultPassword;

    /// <summary>
    /// Creates an account through the host's account service as the system: a new address (<c>p-&lt;random&gt;@example.test</c>) unless one is
    /// given, <see cref="TestPassword"/>, the role, and the memberships of <paramref name="companies"/>. A real person, unlike <see cref="TestActors"/>.
    /// </summary>
    public async Task<TestAccount> CreateAccountAsync(string? email = null, AccountRole role = AccountRole.User, string password = TestPassword, params TestCompany[] companies)
    {
        email ??= "p-" + Guid.NewGuid().ToString("N")[..10] + "@example.test";
        return await AsAsync(TestActors.System(null), async sp =>
        {
            var account = await sp.GetRequiredService<AccountService>().CreateWithPasswordAsync(
                new AccountInput { Name = "Person " + email[..email.IndexOf('@', StringComparison.Ordinal)], Email = email, Role = role }, password);
            if (companies.Length > 0)
            {
                await sp.GetRequiredService<CompanyMemberService>().SetCompaniesAsync(account.PersonId, [.. companies.Select(c => c.AppId)]);
            }

            return new TestAccount(account.PersonId, account.Id, account.Email, password);
        });
    }

    /// <summary>
    /// Creates an account (<see cref="CreateAccountAsync"/>) and makes it a member of the company <paramref name="companyId"/> through the persons of
    /// the company (K-04) with the roles of the keys <paramref name="roles"/> (<c>viewer</c>, <c>staff</c>, <c>manager</c> or a role of the company's
    /// own); without roles it gets the role of a new member.
    /// </summary>
    public async Task<TestAccount> CreatePersonAsync(long companyId, params string[] roles)
    {
        var account = await CreateAccountAsync();
        await AsAsync(TestActors.System(companyId), async sp =>
        {
            List<Guid>? roleIds = null;
            if (roles.Length > 0)
            {
                var all = await sp.GetRequiredService<RoleService>().ListAsync();
                roleIds = [.. roles.Select(key => all.FirstOrDefault(r => r.Key == key)?.Id ?? throw new InvalidOperationException($"The company has no role '{key}'."))];
            }

            await sp.GetRequiredService<PeopleService>().AddByEmailAsync(account.Email, roleIds);
        });
        return account;
    }

    /// <summary>
    /// A browser signed in through <c>/Account/Login</c> with <paramref name="email"/> and <paramref name="password"/> (no second step): it carries
    /// the session cookie like a real one. An installation without an administrator would show the setup, so the fixture makes one first.
    /// </summary>
    public async Task<HttpClient> LoginAsync(string email, string password = TestPassword)
    {
        await EnsureAdministratorAsync();
        var client = NewClient();
        // the local form (?local=1): with MatIdentity on, the plain sign-in page goes on to MatIdentity (C-02)
        using var response = await client.PostFormAsync("/Account/Login?local=1", new Dictionary<string, string> { ["Email"] = email, ["Password"] = password }, "/Account/Login");
        if (response.StatusCode != System.Net.HttpStatusCode.Redirect || !response.Headers.TryGetValues("Set-Cookie", out var cookies)
            || !cookies.Any(c => c.StartsWith(SessionCookie.CookieName + "=", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"The sign-in of {email} answered {(int)response.StatusCode} without a session.");
        }

        return client;
    }

    /// <summary>Makes sure the installation has an active administrator (else every page leads to the setup).</summary>
    public async Task EnsureAdministratorAsync()
    {
        var any = await InScopeAsync(sp => sp.GetRequiredService<IAccounts>().AnyAdministratorAsync());
        if (!any)
        {
            await CreateAccountAsync("fixture-admin-" + Guid.NewGuid().ToString("N")[..6] + "@example.test", AccountRole.Admin);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- clients

    /// <summary>A browser: cookies kept, redirects followed only when asked.</summary>
    public HttpClient NewClient(bool followRedirects = false) =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = followRedirects, HandleCookies = true });

    /// <summary>A client of the API (JSON, no redirects); K-16 adds the key in the header.</summary>
    public HttpClient ApiClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    // ------------------------------------------------------------------------------------------------------------- the start

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureTestServices(services =>
        {
            // no background work: the tests look at what they put in
            foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                services.Remove(worker);
            }

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            TestBizHost.Install(services, _actors);
            services.AddSingleton<IStartupFilter, ActorProbe.Endpoint>();
            _services?.Invoke(services);
        });
    }

    /// <summary>Variables a derived fixture starts the app with on purpose, after the platform's variables of this machine were taken away.</summary>
    protected virtual IReadOnlyDictionary<string, string?> StartVariables { get; } = new Dictionary<string, string?>();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var db = _db ?? throw NoDatabase();
        var variables = new Dictionary<string, string?>(db.AppVariables)
        {
            ["MATBIZ_DATA"] = DataDirectory,
            ["MATBIZ__Modules__Sample"] = "true",
        };

        // the platform's variables of this machine must not reach the app (a MatIdentity, a MatSMTP of the developer)
        foreach (var name in Environment.GetEnvironmentVariables().Keys.OfType<string>())
        {
            if (PlatformPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                variables[name] = null;
            }
        }

        // what a fixture of its own sets on purpose (C-02: MATIDENTITY_* of a MatIdentity that does not need to run)
        foreach (var (name, value) in StartVariables)
        {
            variables[name] = value;
        }

        var before = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        foreach (var (name, value) in variables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        try
        {
            return base.CreateHost(builder);
        }
        finally
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the end

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    /// <summary>Stops the app, drops its database and removes its data folder.</summary>
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_cleaned)
        {
            return;
        }

        _cleaned = true;
        if (_db is not null && _ownsDb)
        {
            await _db.DisposeAsync();
        }

        try
        {
            if (Directory.Exists(DataDirectory))
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temporary folder that stays behind is not worth failing a test
        }
    }

    private static InvalidOperationException NoDatabase() =>
        new($"{TestDb.Variable} is not set: the app of BizFactory needs a PostgreSQL. Mark the test [DatabaseFact].");
}

/// <summary>A company of a test (<see cref="BizFactory.CreateCompanyAsync"/>).</summary>
/// <param name="Id">Its key: what <see cref="BizActor.CompanyId"/> carries.</param>
/// <param name="AppId">Its id outside the database.</param>
/// <param name="Slug">Its short name.</param>
public sealed record TestCompany(long Id, Guid AppId, string Slug);

/// <summary>An account of a test (<see cref="BizFactory.CreateAccountAsync"/>).</summary>
/// <param name="PersonId">The person's key (<c>BizActor.PersonId</c>).</param>
/// <param name="AppId">The account's id outside the database.</param>
/// <param name="Email">The address.</param>
/// <param name="Password">The password.</param>
public sealed record TestAccount(long PersonId, Guid AppId, string Email, string Password);

/// <summary>The test classes that share one <see cref="BizFactory"/>: <c>[Collection(AppCollection.Name)]</c>.</summary>
[CollectionDefinition(Name)]
public sealed class AppCollection : ICollectionFixture<BizFactory>
{
    public const string Name = "app";
}
