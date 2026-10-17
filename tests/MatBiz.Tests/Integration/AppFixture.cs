using System.Text.RegularExpressions;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using MatPlatform;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Npgsql;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The running application in memory. With <c>MATBIZ_TEST_DB</c> (a connection string such as <c>Host=localhost;Port=5432;Username=postgres;Password=…</c>)
/// it runs against a real PostgreSQL: a database of its own, made and dropped here, and a data folder of its own. Without it the application starts
/// without a database (<c>MATBIZ_SKIP_DATABASE</c>): enough for the contract of the API; the tests that need data skip themselves.
/// </summary>
public class AppFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Variable = "MATBIZ_TEST_DB";

    /// <summary>The address of MatIdentity (<c>MATIDENTITY_AUTHORITY</c>) the application starts with; null = without MatIdentity.</summary>
    protected virtual string? IdentityAuthority => null;

    public static bool Available => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable));

    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "mb-it-" + Guid.NewGuid().ToString("N")[..8]);

    public string DatabaseName { get; } = "mb_it_" + Guid.NewGuid().ToString("N")[..10];

    // The application reads where it lives from the environment while it starts. The test classes share one collection, so they start one after the other.
    protected override IHost CreateHost(IHostBuilder builder)
    {
        Directory.CreateDirectory(DataDir);
        Environment.SetEnvironmentVariable("MATBIZ_DATA", DataDir);
        if (Available)
        {
            var b = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(Variable));
            Environment.SetEnvironmentVariable("MATBIZ_SKIP_DATABASE", null);
            Environment.SetEnvironmentVariable("MATBIZ__Database__Host", b.Host);
            Environment.SetEnvironmentVariable("MATBIZ__Database__Port", b.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable("MATBIZ__Database__Username", b.Username);
            Environment.SetEnvironmentVariable("MATBIZ__Database__Password", b.Password);
            Environment.SetEnvironmentVariable("MATBIZ__Database__Database", DatabaseName);
        }
        else
        {
            Environment.SetEnvironmentVariable("MATBIZ_SKIP_DATABASE", "1");
        }

        Environment.SetEnvironmentVariable(MatPlatformSettings.AuthorityVariable, IdentityAuthority);
        Environment.SetEnvironmentVariable(MatPlatformSettings.ClientIdVariable, null);
        Environment.SetEnvironmentVariable(MatPlatformSettings.ClientSecretVariable, IdentityAuthority is null ? null : "test-secret");
        Environment.SetEnvironmentVariable(MatPlatformSettings.InternalUrlVariable, null);
        try
        {
            return base.CreateHost(builder);
        }
        finally
        {
            // Read once while the application starts: the next fixture starts without MatIdentity unless it says otherwise.
            Environment.SetEnvironmentVariable(MatPlatformSettings.AuthorityVariable, null);
            Environment.SetEnvironmentVariable(MatPlatformSettings.ClientSecretVariable, null);
        }
    }

    // With MatIdentity: a fixed OpenID configuration, so that no MatIdentity has to run (the tests look at the redirects only).
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        if (IdentityAuthority is not { } authority)
        {
            return;
        }

        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = authority,
            AuthorizationEndpoint = authority + "/connect/authorize",
            TokenEndpoint = authority + "/connect/token",
            EndSessionEndpoint = authority + "/connect/logout",
        };
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<OpenIdConnectOptions>(MatIdentitySignIn.Scheme, options =>
            {
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
            services.PostConfigure<JwtBearerOptions>(MatApiAccess.BearerScheme, options =>
            {
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            if (Available)
            {
                var b = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(Variable)) { Database = "postgres", Pooling = false };
                await using var connection = new NpgsqlConnection(b.ConnectionString);
                await connection.OpenAsync();
                await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", connection);
                await drop.ExecuteNonQueryAsync();
            }

            Directory.Delete(DataDir, recursive: true);
        }
        catch (Exception ex) when (ex is NpgsqlException or IOException or UnauthorizedAccessException)
        {
            // a temporary database or folder that stays behind is not worth failing a test run
        }
    }

    // ------------------------------------------------------------------------------------------------ what the tests start from

    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    public Task WithScopeAsync(Func<IServiceProvider, Task> action) => WithScopeAsync<int>(async sp =>
    {
        await action(sp);
        return 0;
    });

    /// <summary>Runs something as an administrator in a tenant (the services see that tenant, as in a request of a person who works there).</summary>
    public Task<T> AsAdminInAsync<T>(long? tenantId, Func<IServiceProvider, Task<T>> action) => WithScopeAsync(async sp =>
    {
        using var actor = sp.GetRequiredService<IPlatformContext>().RunAs(null, tenantId, "Test");
        return await action(sp);
    });

    public const string AdminEmail = "admin@example.test";

    public const string AdminPassword = "Admin-Passwort-2026";

    /// <summary>The first tenant and the first administrator, once per run.</summary>
    public async Task<long> EnsureSetupAsync()
    {
        return await AsAdminInAsync<long>(null, async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            if (await db.Tenant.OrderBy(t => t.Id).FirstOrDefaultAsync() is { } existing)
            {
                return existing.Id;
            }

            var tenant = await sp.GetRequiredService<TenantService>().CreateAsync("Erster Mandant", "erster", null);
            var admin = await sp.GetRequiredService<UserService>().CreateAsync(AdminEmail, "Test Admin", PlatformRole.Admin, AdminPassword);
            await sp.GetRequiredService<TenantService>().SetTenantsAsync(admin.Id, [tenant.Id]);
            return tenant.Id;
        });
    }

    /// <summary>One more tenant. The first tenant and administrator come first, whatever test runs first: a tenant without them would send the application into setup.</summary>
    public async Task<long> CreateTenantAsync(string name)
    {
        await EnsureSetupAsync();
        return await AsAdminInAsync(null, async sp =>
            (await sp.GetRequiredService<TenantService>().CreateAsync(name, TenantSlug.From(name) + "-" + Guid.NewGuid().ToString("N")[..6], null)).Id);
    }

    /// <summary>An API key of a tenant with the given rights.</summary>
    public Task<string> CreateKeyAsync(long tenantId, params string[] permissions) => AsAdminInAsync(tenantId, async sp =>
        (await sp.GetRequiredService<ApiKeyService>().CreateAsync("Test", permissions, null, tenantId: tenantId)).Plain);

    public HttpClient ApiClient(string key)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    // ------------------------------------------------------------------------------------------------ talking to the pages

    public HttpClient NewClient(bool followRedirects = false)
        => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = followRedirects, HandleCookies = true });

    private static readonly Regex Token = new("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.Compiled);

    public static async Task<string> TokenAsync(HttpClient client, string url)
    {
        var html = await client.GetStringAsync(url);
        return Token.Match(html) is { Success: true } m ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : throw new InvalidOperationException("No form on " + url);
    }

    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string pageUrl, IDictionary<string, string> fields, string? postUrl = null)
    {
        var token = await TokenAsync(client, pageUrl);
        var body = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        return await client.PostAsync(postUrl ?? pageUrl, new FormUrlEncodedContent(body));
    }

    public static async Task<string> TextAsync(HttpClient client, string url) => System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(url));

    public static async Task LoginAsync(HttpClient client, string email, string password)
    {
        // ?local=1: the local form also when the application signs in through MatIdentity.
        var response = await PostFormAsync(client, "/Account/Login?local=1", new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password });
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
    }
}

/// <summary>The application with <c>MATIDENTITY_AUTHORITY</c> (a MatIdentity that does not need to run), on a database and data folder of its own.</summary>
public sealed class IdentityAppFixture : AppFixture
{
    public const string Authority = "http://identity.test";

    protected override string? IdentityAuthority => Authority;
}

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<AppFixture>, ICollectionFixture<IdentityAppFixture>
{
    public const string Name = "integration";
}

/// <summary>A test that needs the PostgreSQL of <see cref="AppFixture.Variable"/>; without it the test is skipped (and says so).</summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (!AppFixture.Available)
        {
            Skip = $"{AppFixture.Variable} is not set: no PostgreSQL to run the application against.";
        }
    }
}
