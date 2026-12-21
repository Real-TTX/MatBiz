using System.Globalization;
using MatBiz.Host;
using MatBiz.Host.Platform;
using MatBiz.Kernel;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;

// The image checks itself (HEALTHCHECK in the Dockerfile): it needs no curl.
if (args.Contains("--healthcheck"))
{
    return await HealthCheck.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

// appsettings.json, then the environment: MATBIZ__Database__Host is Database:Host.
builder.Configuration.AddEnvironmentVariables("MATBIZ__");

// Port 2501 (MATBIZ_PORT); ASPNETCORE_URLS still wins (dotnet run, a reverse proxy on the same machine).
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls($"http://+:{HostSettings.Port}");
}

var settings = new HostSettings(
    HostSettings.ResolveDataDirectory(),
    builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions());
Directory.CreateDirectory(settings.DataDirectory);
builder.Services.AddSingleton(settings);

// Who acts: the host's picture of the request, for every service (IBizHost); RunAs follows the asynchronous flow.
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ActorScope>();
builder.Services.AddScoped<IBizHost, StandaloneBizHost>();

builder.Services.AddMatBizKernel();
builder.Services.AddMatBizWeb(builder.Configuration);
TextCatalog.AddSource(typeof(Program).Assembly);

// The keys that protect cookies and secrets are in the volume: they survive a restart of the container.
var keys = Path.Combine(settings.DataDirectory, "keys");
Directory.CreateDirectory(keys);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys)).SetApplicationName("MatBiz");

// German and English; only the UI culture changes, the request culture stays invariant (numbers in forms read the same way everywhere).
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    o.DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo(BizLanguages.Default));
    o.SupportedCultures = [CultureInfo.InvariantCulture];
    o.SupportedUICultures = [.. BizLanguages.Codes.Select(CultureInfo.GetCultureInfo)];
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // behind a reverse proxy (Caddy, nginx, Traefik) the address and the scheme of the visitor are in the headers
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRazorPages();

var app = builder.Build();

// Wait for PostgreSQL and create the database when it is missing (the modules' schemas follow in K-01).
if (settings.Database.EnsureOnStart)
{
    await BizDatabase.EnsureDatabaseAsync(settings.Database, app.Logger);
}

app.UseForwardedHeaders();
app.UseRequestLocalization();
app.UseRouting();

app.MapHealth();
app.MapMatBizWeb();
app.MapRazorPages();

await app.RunAsync();
return 0;

/// <summary>Makes the entry point visible to the tests (<c>WebApplicationFactory&lt;Program&gt;</c>).</summary>
public partial class Program;
