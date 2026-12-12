using System.Globalization;
using System.Threading.RateLimiting;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using MatBiz.Web.Services.Backup;
using MatBiz.Web.Layout;
using MatPlatform;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// The image checks itself (HEALTHCHECK in the Dockerfile): it needs no curl.
if (args.Contains("--healthcheck"))
{
    return await HealthCheck.RunAsync();
}

var dataDir = Environment.GetEnvironmentVariable("MATBIZ_DATA") is { Length: > 0 } fromEnv
    ? fromEnv
    : Path.Combine(Directory.GetCurrentDirectory(), "data");
Directory.CreateDirectory(dataDir);
var config = new ConfigStore(dataDir);
Fmt.Configure(config.Current.Server.TimeZone);

var builder = WebApplication.CreateBuilder(args);

// Port 2501; ASPNETCORE_URLS still wins (tests, a reverse proxy on the same machine).
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://+:{Environment.GetEnvironmentVariable("MATBIZ_PORT") ?? "2501"}");
}

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 100L * 1024 * 1024);

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Logging: JSON lines in production (for a log collector), the last warnings and errors in memory for the system page.
// ---------------------------------------------------------------------------------------------------------------------------------------------
var recentLogs = new RecentLogs();
builder.Logging.AddProvider(recentLogs);
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole(o =>
    {
        o.IncludeScopes = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
        o.UseUtcTimestamp = true;
    });
}

using var startupLogs = LoggerFactory.Create(l => l.AddSimpleConsole().AddProvider(recentLogs));
var startupLogger = startupLogs.CreateLogger("MatBiz.Startup");

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Modules and plugins: the core, the built-in modules next to the application, the enabled assembly plugins of the data volume.
// ---------------------------------------------------------------------------------------------------------------------------------------------
var pluginPaths = new PluginPaths(dataDir);
var pluginResults = PluginLoader.LoadEnabled(pluginPaths, config.Current.Plugins.AllowAssemblyPlugins, startupLogger);
var candidates = new List<(IMatBizModule, bool, string?)> { (new PlatformCoreModule(), true, null) };
candidates.AddRange(ModuleRegistry.DiscoverBuiltIn(AppContext.BaseDirectory).Select(m => ((IMatBizModule)m, false, (string?)null)));
candidates.AddRange(pluginResults.Where(r => r.Error is null).SelectMany(r => r.Modules.Select(m => (m, false, (string?)r.Id))));
var registry = new ModuleRegistry(candidates);
foreach (var failure in registry.Failures)
{
    startupLogger.LogError("Module {Module} (plugin {Plugin}) was left out: {Message}", failure.Id, failure.PluginId, failure.Message);
}

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Services
// ---------------------------------------------------------------------------------------------------------------------------------------------
var services = builder.Services;
services.AddSingleton(config);
services.AddSingleton(registry);
services.AddSingleton<IEventCatalog>(new RegistryEventCatalog(registry));
services.AddSingleton(recentLogs);
services.AddSingleton(pluginPaths);
services.AddSingleton(new PluginStartup(pluginResults));
services.AddSingleton(TimeProvider.System);
services.AddHttpContextAccessor();
services.AddMemoryCache();
services.AddProblemDetails(o => o.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["correlationId"] = c.HttpContext.TraceIdentifier);
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// Sessions live in the database; the keys that protect the cookie (and secrets) live in the data volume, so a restart keeps everybody signed in.
services.AddDataProtection()
    .SetApplicationName("MatBiz")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));

// The platform core: its database is created by a factory (the audit log and the background services use contexts of their own).
services.AddDbContextFactory<PlatformDbContext>(options => options
    .UseNpgsql(config.ConnectionString(), npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformDbContext.SchemaName))
    .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<PlatformDbContext>>().CreateDbContext());

services.AddSingleton<PlatformContext>();
services.AddSingleton<IPlatformContext>(sp => sp.GetRequiredService<PlatformContext>());
services.AddSingleton<PermissionService>();
services.AddSingleton<AuditService>();
services.AddSingleton<IAuditSink>(sp => sp.GetRequiredService<AuditService>());
services.AddSingleton<IAuditLog>(sp => sp.GetRequiredService<AuditService>());
services.AddSingleton<ModuleDbDependencies>(sp => new ModuleDbDependencies(
    sp.GetRequiredService<IPlatformContext>(), sp.GetRequiredService<IAuditSink>(), sp.GetRequiredService<TimeProvider>()));
services.AddSingleton<SecretProtector>();
services.AddSingleton<SettingsService>();
services.AddSingleton<ISettings>(sp => sp.GetRequiredService<SettingsService>());
services.AddSingleton<UserDirectory>();
services.AddSingleton<IUserDirectory>(sp => sp.GetRequiredService<UserDirectory>());
services.AddSingleton<IRecordLinks, RecordLinks>();
services.AddSingleton<Lookups>();
services.AddSingleton<ILookups>(sp => sp.GetRequiredService<Lookups>());
services.AddSingleton<ICustomFields, CustomFields>();
services.AddSingleton<IPermissionDirectory, PermissionDirectory>();
services.AddSingleton<IModuleStatus, ModuleStatus>();
services.AddSingleton<IEventPublisher, PlatformEventPublisher>();
services.AddSingleton<SessionCache>();
services.AddSingleton<TwoFactorTicket>();
services.AddSingleton<SetupState>();
services.AddSingleton<IconSprite>();
services.AddScoped<SessionCookieEvents>();
services.AddScoped<SignInService>();
services.AddScoped<TwoFactorService>();
services.AddScoped<UserService>();
services.AddScoped<TenantService>();
services.AddScoped<ApiKeyService>();
services.AddScoped<PublicUrl>();
services.AddScoped<ShareService>();
services.AddScoped<PluginService>();
services.AddScoped<SystemService>();
services.AddScoped<ShellFactory>();
services.AddScoped<BackupStoreFactory>();
services.AddScoped<DatabaseArchive>();
services.AddScoped<BackupService>();
services.AddSingleton<EventDispatcher>();
services.AddHostedService(sp => sp.GetRequiredService<EventDispatcher>());
services.AddSingleton<IEventReplay, EventReplay>();
services.AddSingleton<WebhookSender>();
services.AddHostedService(sp => sp.GetRequiredService<WebhookSender>());
services.AddHostedService<BackupScheduler>();
services.AddHostedService<MaintenanceService>();
services.AddHttpClient(WebhookSender.ClientName, c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("MatBiz-Webhooks/" + PlatformInfo.ApiVersionText);
});

// The modules register their databases and services; a plugin that fails here is left out.
registry.RegisterServices(services, config.ConnectionString(), dataDir, builder.Configuration);

// The platform contract of the Mat family (/api, /api/health ...): MAT_API_KEY and the optional MATIDENTITY_* variables.
var platformSettings = builder.AddMatPlatform<MatBizPlatform>(MatBizPlatform.Describe);

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Sign-in: the cookie of a session, or an API key (Authorization: Bearer mbk_… / X-MatBiz-Key) — whichever the request carries.
// With MATIDENTITY_AUTHORITY the sign-in page goes on to MatIdentity (OpenID Connect); the callback opens a session like a local sign-in.
// ---------------------------------------------------------------------------------------------------------------------------------------------
services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");
services.AddAuthentication("mb-auth")
    .AddPolicyScheme("mb-auth", "Cookie oder API-Schlüssel", o => o.ForwardDefaultSelector = http =>
        ApiKeyAuthenticationHandler.KeyOf(http.Request) is not null ? ApiKeyAuthenticationHandler.SchemeName : SignInService.CookieScheme)
    .AddCookie(SignInService.CookieScheme, options =>
    {
        options.Cookie.Name = ".MatBiz";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = config.Current.Server.ForceSecureCookie ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.SlidingExpiration = false;
        options.EventsType = typeof(SessionCookieEvents);
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null)
    .AddMatIdentitySignIn<MatBizIdentityUsers>(platformSettings, o =>
    {
        o.CookieScheme = SignInService.CookieScheme;
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/AccessDenied";
    });

services.AddAuthorizationBuilder()
    // Everything needs a signed-in person (administrator or user) unless a page says otherwise: a new page is closed by default.
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder("mb-auth")
        .RequireAuthenticatedUser().RequireRole(nameof(PlatformRole.Admin), nameof(PlatformRole.User)).Build())
    .AddPolicy(PlatformPolicies.Admin, p => p.AddAuthenticationSchemes(SignInService.CookieScheme).RequireRole(nameof(PlatformRole.Admin)))
    .AddPolicy(PlatformPolicies.SignedIn, p => p.AddAuthenticationSchemes(SignInService.CookieScheme).RequireAuthenticatedUser())
    .AddPolicy(PlatformPolicies.Api, p => p.AddAuthenticationSchemes("mb-auth").RequireAuthenticatedUser());

services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Sign-in, second factor and share passwords: 30 posts a minute per address (an office behind one address signs in together), on top of the
    // lock-out per account after five wrong passwords. Showing the pages is not limited.
    limiter.AddPolicy("signin", http => HttpMethods.IsPost(http.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) })
        : RateLimitPartition.GetNoLimiter("view"));
});

var mvc = services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/Admin", PlatformPolicies.Admin);
    options.Conventions.AuthorizeFolder("/Account", PlatformPolicies.SignedIn);
    options.Conventions.AllowAnonymousToPage("/Account/Login");
    options.Conventions.AllowAnonymousToPage("/Account/TwoFactor");
    options.Conventions.AllowAnonymousToPage("/Account/Setup");
    options.Conventions.AllowAnonymousToPage("/Account/AccessDenied");
    options.Conventions.AllowAnonymousToFolder("/Share");
    options.Conventions.AllowAnonymousToPage("/Error");
    options.Conventions.Add(new ModulePageConvention(registry));
})
// A non-nullable string is not "required" by itself: the pages say what is required (the star, the message, the check).
.AddMvcOptions(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true);

// The pages of assembly plugins (a Razor class library) become part of the application.
mvc.ConfigureApplicationPartManager(parts =>
{
    foreach (var plugin in pluginResults.Where(r => r.Assembly is not null && registry.Modules.Any(m => m.PluginId == r.Id)))
    {
        parts.ApplicationParts.Add(new AssemblyPart(plugin.Assembly!));
        parts.ApplicationParts.Add(new CompiledRazorAssemblyPart(plugin.Assembly!));
    }
});

// Numbers in forms and in the query string are always written the invariant way ("12.5"); the pages show them German with Fmt.
services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture);
    options.SupportedCultures = [CultureInfo.InvariantCulture];
    options.SupportedUICultures = [CultureInfo.InvariantCulture];
});

services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// The OpenAPI document of the REST API (/openapi/v1.json): the contract that the contract test compares with tests/contracts.
services.AddOpenApi("v1", o =>
{
    o.ShouldInclude = d => d.RelativePath?.StartsWith("api/v1/", StringComparison.Ordinal) == true;

    // Sales has a DocumentDto, DocumentPage and DocumentInput of its own beside those of the documents module. By the bare type name both met under one
    // schema, and every operation of /api/v1/sales pointed to the file schema (no customerId, customerName, lines …). Sales gets its own names; the
    // documents module keeps the names of the accepted contract.
    o.CreateSchemaReferenceId = t =>
    {
        var id = Microsoft.AspNetCore.OpenApi.OpenApiOptions.CreateDefaultSchemaReferenceId(t);
        return id is not null && id.StartsWith("Document", StringComparison.Ordinal)
            && t.Type.Namespace?.StartsWith("MatBiz.Modules.Sales", StringComparison.Ordinal) == true ? "Sales" + id : id;
    };
    o.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "MatBiz API";
        document.Info.Version = "v1";
        document.Info.Description = "REST-API von MatBiz. Anmeldung: Authorization: Bearer mbk_… (API-Schlüssel) oder die Sitzung des Browsers.";
        return Task.CompletedTask;
    });
});

// Traces and metrics only when a collector is named (OTEL_EXPORTER_OTLP_ENDPOINT); without it nothing is exported.
if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
{
    services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService("matbiz", serviceVersion: AppVersion.Current))
        .WithTracing(t => t.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddOtlpExporter())
        .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentationIfAvailable().AddOtlpExporter());
}

var app = builder.Build();
var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MatBiz.Startup");

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Database: wait for Postgres, migrate the platform and every module (in the order of their dependencies), load what is kept in memory.
// ---------------------------------------------------------------------------------------------------------------------------------------------
if (!args.Contains("--no-database") && Environment.GetEnvironmentVariable("MATBIZ_SKIP_DATABASE") != "1")
{
    await DatabaseInitializer.EnsureDatabaseAsync(config, logger);
    await DatabaseInitializer.MigratePlatformAsync(app.Services);
    await registry.MigrateAsync(app.Services, logger);
    var factory = app.Services.GetRequiredService<IDbContextFactory<PlatformDbContext>>();
    await registry.LoadStatesAsync(factory);
    await app.Services.GetRequiredService<PermissionService>().ReloadAsync();
    using (var scope = app.Services.CreateScope())
    {
        await scope.ServiceProvider.GetRequiredService<PluginService>().SyncStartupAsync();
    }
}

logger.LogInformation("MatBiz {Version} (platform API {Api}) with {Count} modules: {Modules}", AppVersion.Current, PlatformInfo.ApiVersionText,
    registry.Modules.Count, string.Join(", ", registry.Modules.Select(m => $"{m.Id} {m.Module.Version}")));

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------------------------------------------------------------------------
app.UseForwardedHeaders();
app.UseCorrelationId();
app.UseRequestLocalization();

static bool IsApi(HttpContext http) => http.Request.Path.StartsWithSegments("/api");

// The API answers problem details (with the correlation id); a page shows the error page with the id, so that a report can be found in the log.
// A request the server cannot read (a broken form, an upload beyond the limit) is the client's mistake: 400/413, not 500.
app.UseWhen(IsApi, branch => branch.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = ex => ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
}));
if (!app.Environment.IsDevelopment())
{
    app.UseWhen(http => !IsApi(http), branch => branch.UseExceptionHandler("/Error"));
}

// A page that is not there (or not for you) is an empty 404/403 for the pipeline; the Error page says it in words.
app.UseWhen(http => !IsApi(http), branch => branch.UseStatusCodePagesWithReExecute("/Error", "?code={0}"));

app.UseSecurityHeaders();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();

// While there is no administrator the only page is the one that makes the first one.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    var open = path.StartsWithSegments("/Account/Setup") || path.StartsWithSegments("/api") || path.StartsWithSegments("/health")
        || path.StartsWithSegments("/css") || path.StartsWithSegments("/js") || path.StartsWithSegments("/ui") || path.StartsWithSegments("/openapi")
        || path.Value!.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
    if (!open && !await context.RequestServices.GetRequiredService<SetupState>().HasAdminAsync(context.RequestServices))
    {
        context.Response.Redirect("/Account/Setup");
        return;
    }

    await next();
});

app.UseAuthorization();

// The policy of the second factor: whoever has to have one is sent to the security page until it is set up (signing out stays possible).
app.Use(async (context, next) =>
{
    var user = context.User;
    var path = context.Request.Path;
    if (user.Identity is { IsAuthenticated: true, AuthenticationType: SignInService.CookieScheme } && !user.HasClaim(PlatformClaims.Totp, "1")
        && Enum.TryParse<PlatformRole>(user.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value, out var role)
        && SignInService.MustEnrollTotp(config.Current.Security, role, hasTotp: false)
        && !path.StartsWithSegments("/Account/Security") && !path.StartsWithSegments("/Account/Logout") && !path.StartsWithSegments("/account/theme")
        && !path.StartsWithSegments("/Error") && !path.StartsWithSegments("/api/health"))
    {
        context.Response.Redirect("/Account/Security?required=1");
        return;
    }

    await next();
});

app.UsePlatformGuard();

app.MapGet("/health", () => Results.Text("ok")).AllowAnonymous();
app.MapMatPlatform();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
registry.MapApis(app);

// The theme button of the menu saves the choice of the person (MatUi data-theme-save-url).
app.MapPost("/account/theme", async (HttpContext http, IAntiforgery antiforgery, PlatformDbContext db, SignInService signIn, IPlatformContext platform) =>
{
    await antiforgery.ValidateRequestAsync(http);
    var theme = http.Request.Form["theme"].ToString();
    if (theme is not ("system" or "light" or "dark") || platform.UserId is not { } id)
    {
        return Results.BadRequest();
    }

    var user = await db.User.FirstAsync(u => u.Id == id);
    user.Theme = theme;
    await db.SaveChangesAsync();
    await signIn.RefreshAsync(http, user);
    return Results.NoContent();
}).RequireAuthorization(PlatformPolicies.SignedIn);

app.MapRazorPages();

await app.RunAsync();
return 0;

/// <summary>The command <c>dotnet MatBiz.Web.dll --healthcheck</c>: asks the running site; exit code 0 means healthy (ok or degraded).</summary>
public static class HealthCheck
{
    public static async Task<int> RunAsync()
    {
        var port = Environment.GetEnvironmentVariable("MATBIZ_PORT") ?? "2501";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var response = await client.GetAsync($"http://localhost:{port}/api/health");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }
}

/// <summary>Makes the entry point visible to the tests (<c>WebApplicationFactory&lt;Program&gt;</c>).</summary>
public partial class Program;

internal static class MeterExtensions
{
    /// <summary>The runtime metrics need their own package; without it the builder stays as it is.</summary>
    public static MeterProviderBuilder AddRuntimeInstrumentationIfAvailable(this MeterProviderBuilder builder) => builder.AddMeter("System.Runtime");
}
