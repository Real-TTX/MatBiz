using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Data;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace MatBiz.Tests.Identity;

/// <summary>
/// The app with <c>MATIDENTITY_AUTHORITY</c> of a MatIdentity that does not need to run (C-02): a fixed OpenID configuration in the process (endpoints and
/// the signing key of <see cref="Credentials"/>), so the tests look at the redirects and post logout tokens; the callback is run by
/// <see cref="IdentityBrowser"/>. Never a real MatIdentity.
/// </summary>
public class IdentityFactory : BizFactory
{
    /// <summary>The address of the imagined MatIdentity.</summary>
    public const string Authority = "http://identity.test";

    /// <summary>The key the imagined MatIdentity signs with (in the fixed configuration): for the logout tokens of the tests.</summary>
    public static readonly SigningCredentials Credentials = new(
        new RsaSecurityKey(System.Security.Cryptography.RSA.Create(2048)) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);

    public IdentityFactory()
        : this(null)
    {
    }

    /// <param name="services">Changes to the services after the app registered its own.</param>
    protected IdentityFactory(Action<IServiceCollection>? services)
        : base(services)
    {
    }

    protected override IReadOnlyDictionary<string, string?> StartVariables { get; } = new Dictionary<string, string?>
    {
        [MatPlatformSettings.AuthorityVariable] = Authority,
        [MatPlatformSettings.ClientSecretVariable] = "test-secret",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.ConfigureWebHost(builder);
        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = Authority,
            AuthorizationEndpoint = Authority + "/connect/authorize",
            TokenEndpoint = Authority + "/connect/token",
            EndSessionEndpoint = Authority + "/connect/logout",
        };
        configuration.SigningKeys.Add(Credentials.Key);
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<OpenIdConnectOptions>(MatIdentitySignIn.Scheme, o =>
            {
                o.Configuration = configuration;
                o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
            services.PostConfigure<JwtBearerOptions>(MatApiAccess.BearerScheme, o =>
            {
                o.Configuration = configuration;
                o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }

    /// <summary>
    /// A logout token as MatIdentity writes it (signed with <see cref="Credentials"/> unless <paramref name="credentials"/> says otherwise). Its
    /// <c>iat</c> is the app's clock; it has no <c>exp</c> (the library checks that against the wall clock, the window of <c>iat</c> suffices).
    /// </summary>
    public string LogoutToken(string? subject, string? sessionId, SigningCredentials? credentials = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Authority,
            ["aud"] = "matbiz",
            ["iat"] = Clock.GetUtcNow().ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["events"] = new Dictionary<string, object> { [MatIdentityLogoutToken.EventType] = new Dictionary<string, object>() },
        };
        if (subject is not null)
        {
            claims["sub"] = subject;
        }

        if (sessionId is not null)
        {
            claims["sid"] = sessionId;
        }

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Claims = claims,
            TokenType = MatIdentityLogoutToken.TokenType,
            SigningCredentials = credentials ?? Credentials,
        });
    }

    /// <summary>Posts a logout token to <c>/signout-backchannel</c> as MatIdentity does (server to server, no cookie).</summary>
    public async Task<HttpResponseMessage> PostLogoutTokenAsync(string token)
    {
        using var client = CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["logout_token"] = token });
        return await client.PostAsync(new Uri("/signout-backchannel", UriKind.Relative), form);
    }

    // ------------------------------------------------------------------------------------------------------------- looking into the host

    /// <summary>The account row (deleted ones too).</summary>
    internal Task<Account> AccountAsync(long personId) =>
        InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().Account.IgnoreQueryFilters().AsNoTracking().SingleAsync(a => a.Id == personId));

    /// <summary>The account row of a subject; null for none.</summary>
    internal Task<Account?> AccountOfAsync(string subject) =>
        InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().Account.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(a => a.IdentitySubject == subject));

    /// <summary>The sessions of an account.</summary>
    internal Task<List<AccountSession>> SessionsAsync(long personId) =>
        InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().AccountSession.AsNoTracking().Where(s => s.AccountId == personId).ToListAsync());

    /// <summary>What <see cref="IExternalSignIn.ResolveAsync"/> answers for <paramref name="person"/>.</summary>
    public Task<ExternalSignInResult> ResolveAsync(ExternalPerson person) =>
        InScopeAsync(sp => sp.GetRequiredService<IExternalSignIn>().ResolveAsync(person));

    /// <summary>A new subject.</summary>
    public static string Subject() => "sub-" + Guid.NewGuid().ToString("N")[..10];
}

/// <summary>The app with MatIdentity but without <see cref="IMatIdentityAccountLinks"/>: an account with the same address is linked only after its password.</summary>
public sealed class PasswordLinkFactory() : IdentityFactory(services => services.RemoveAll<IMatIdentityAccountLinks>());

/// <summary>The test classes that share one <see cref="IdentityFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class IdentityCollection : ICollectionFixture<IdentityFactory>
{
    public const string Name = "identity";
}

/// <summary>The test classes that share one <see cref="PasswordLinkFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class PasswordLinkCollection : ICollectionFixture<PasswordLinkFactory>
{
    public const string Name = "identity-password";
}

/// <summary>
/// A browser with its own cookies. The callback of MatIdentity (<c>/signin-oidc</c>) is run in the app's services through
/// <see cref="MatIdentitySignIn.CompleteSignInAsync"/> (what the callback does once MatIdentity signed the person in), and the cookies it sets go into
/// this browser.
/// </summary>
public sealed class IdentityBrowser
{
    private static readonly Uri Base = new("http://localhost");
    private readonly BizFactory _app;
    private readonly CookieContainer _cookies = new();

    public IdentityBrowser(BizFactory app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        Client = app.CreateDefaultClient(Base, new CookieContainerHandler(_cookies));
    }

    /// <summary>The browser: cookies kept, no redirects followed.</summary>
    public HttpClient Client { get; }

    public bool HasPendingLink => _cookies.GetCookies(Base)[MatIdentityPendingLink.CookieName] is { Expired: false } cookie && cookie.Value.Length > 0;

    public bool HasSession => _cookies.GetCookies(Base)[Host.Accounts.Web.SessionCookie.CookieName] is { Expired: false } cookie && cookie.Value.Length > 0;

    public void SetPendingLink(string value) => _cookies.Add(Base, new Cookie(MatIdentityPendingLink.CookieName, value, "/"));

    /// <summary>What <c>/signin-oidc</c> does after MatIdentity signed the person in; returns where the browser goes.</summary>
    public async Task<string> SignInThroughIdentityAsync(MatIdentityPerson person, string? returnUrl = null)
    {
        ArgumentNullException.ThrowIfNull(person);
        await using var scope = _app.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "http";
        http.Request.Host = new HostString("localhost");
        foreach (Cookie cookie in _cookies.GetCookies(Base))
        {
            http.Request.Headers.Append(HeaderNames.Cookie, cookie.Name + "=" + cookie.Value);
        }

        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            var target = await MatIdentitySignIn.CompleteSignInAsync(http, person, returnUrl);
            foreach (var cookie in SetCookieHeaderValue.ParseList(http.Response.Headers.SetCookie.Select(x => x ?? string.Empty).ToList()))
            {
                // a deleted cookie expires in 1970
                var expired = cookie.Expires is { } expires && expires.Year < 2000;
                _cookies.Add(Base, new Cookie(cookie.Name.Value!, expired ? string.Empty : cookie.Value.Value, "/") { Expired = expired });
            }

            return target;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    /// <summary>Posts the local form of <c>/Account/Login?local=1</c>.</summary>
    public Task<HttpResponseMessage> SignInLocallyAsync(string email, string password = BizFactory.TestPassword) =>
        Client.PostFormAsync("/Account/Login?local=1", new Dictionary<string, string> { ["Email"] = email, ["Password"] = password }, "/Account/Login");

    /// <summary>The status of <paramref name="url"/> and where it leads.</summary>
    public async Task<(HttpStatusCode Status, string? Location)> VisitAsync(string url)
    {
        using var response = await Client.GetAsync(new Uri(url, UriKind.Relative));
        return (response.StatusCode, response.Headers.Location?.OriginalString);
    }
}
