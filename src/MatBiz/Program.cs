using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using MatBiz.Host;
using MatBiz.Host.Accounts;
using MatBiz.Host.Backup;
using MatBiz.Host.Connections;
using MatBiz.Host.Devices;
using MatBiz.Host.Devices.Web;
using MatBiz.Host.Platform;
using MatBiz.Host.Shell;
using MatBiz.Kernel;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Api;
using MatBiz.Web.Hosting;
using MatPlatform;
using MatUi.Razor;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.WebEncoders;

// The image checks itself (HEALTHCHECK in the Dockerfile): it needs no curl.
if (args.Contains("--healthcheck"))
{
    return await HealthCheck.RunAsync();
}

// MatBiz starts itself with this one argument to read the PDF of a stranger (W-04): nothing below runs, so there is no server, no database and no data folder.
if (args is [InvoiceReaderProcess.Verb])
{
    return InvoiceReaderProcess.Run();
}

// dotnet MatBiz.dll --demo: database, then the demo data of every module (IDemoData), then exit. Without it there is never demo data.
var demo = args.Contains("--demo");
var builder = WebApplication.CreateBuilder([.. args.Where(a => a != "--demo")]);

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
builder.Services.AddScoped<RequestCompany>();
builder.Services.AddScoped<IBizHost, StandaloneBizHost>();

// MatSMTP of the platform (MATSMTP_*): when it is set, every mail goes through it (K-20)
builder.Services.AddSingleton(PlatformMail.From(builder.Configuration));

// the documents of a company without stationery of its own take the accent of MatBiz (V-07)
builder.Services.AddSingleton(new MatBiz.Kernel.Documents.Output.StationeryDefaults { AccentColor = AppPlatform.Accent });
builder.Services.AddMatBizKernel(builder.Configuration);
if (InvoiceReaderProgram.Of(typeof(HostSettings).Assembly) is { } reader)
{
    builder.Services.AddSingleton(reader);
}

builder.Services.AddMatBizWeb();

// Accounts, sessions, the second step and the first start (K-03): the host's database (schema host), the session cookie, the gate of every page.
builder.Services.AddMatBizAccounts();

// Backup and restore of the installation (K-19): targets, plans, the scheduler, the pages under /Settings/Backup.
builder.Services.AddMatBizBackup(builder.Configuration);

// Devices of the client API (K-16): the sign-in of a device, its key mbz_… and the scheme that reads it (and the keys mbk_… of K-04)
builder.Services.AddMatBizDevices();

// The account of MatCloud the installation is connected with and its card on the page "Verbindungen" (C-04)
builder.Services.AddMatBizConnections(settings, builder.Configuration);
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

// Razor writes letters such as ä as they are, not as &#xE4;.
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

// MatUi from its package: its files under /_content/MatUi/ also when started without a launch profile (dotnet run --no-launch-profile); a
// published app has them in wwwroot and no manifest, so this changes nothing there.
builder.WebHost.UseStaticWebAssets();
builder.Services.AddSingleton<Assets>();
builder.Services.AddSingleton<ShellRoot>();

// The frame of every page (K-11): the menu of the modules, "New", the company, the person; a kernel entry shows only while its page exists.
builder.Services.AddMatBizShell();

// The Mat platform contract (MatDesign docs/PLATFORM.md, contract 2) from the copy of MatPlatform: /api, /api/health, /api/state, /api/connections with
// MAT_API_KEY (or later a token of MatIdentity), the Connections area for administrators, MAT_FRAME_ANCESTORS. AppPlatform describes MatBiz from the
// modules that are on somewhere (C-01, PlatformDescription); before the app is built (the check at the start) it describes the host alone.
IServiceProvider? built = null;
builder.Services.AddSingleton<PlatformDescription>();
var platform = builder.AddMatPlatform<AppPlatform>(o => AppPlatform.Describe(o, built?.GetService<PlatformDescription>()), o =>
{
    o.DataDirectory = settings.DataDirectory;
    o.DefaultLanguage = BizLanguages.Default;
    o.ConnectionsAccess = http => Task.FromResult(http.RequestServices.GetRequiredService<IBizHost>().Actor.IsAdmin);
});

// The sign-in through MatIdentity beside the local one (C-02), on only with MATIDENTITY_AUTHORITY; MapMatPlatform maps its back-channel logout.
builder.Services.AddMatBizIdentity(platform);

builder.Services.AddRazorPages();

// every form carries the company it was drawn for, in its antiforgery token (D-04)
builder.Services.AddFormCompany();

var app = builder.Build();
built = app.Services;

// UiDates writes times without a person (lists of the installation, the backups) in the zone the plans of the backup run in; without it they are UTC
UiDates.Zone = app.Services.GetRequiredService<BackupOptions>().Zone;

// Wait for PostgreSQL, create the database when it is missing, then bring every schema up to date: the kernel, then every module.
if (settings.Database.EnsureOnStart)
{
    await BizDatabase.EnsureDatabaseAsync(settings.Database, app.Logger);
    await app.Services.GetRequiredService<BizMigrator>().MigrateAllAsync();

    // the modules of every company: a core module that came with an update is prepared in every active company (K-05)
    await app.Services.GetRequiredService<ModuleStartup>().PrepareAsync();

    // the default roles of every company that lacks them (K-04)
    await app.Services.GetRequiredService<MatBiz.Kernel.Rights.RoleStartup>().PrepareAsync();

    // a start without a screen: the first administrator from MATBIZ_ADMIN_EMAIL / MATBIZ_ADMIN_PASSWORD while there is no account
    await app.Services.SeedAdministratorAsync(app.Configuration, app.Logger);
}

if (demo)
{
    await app.Services.GetRequiredService<DemoSeeder>().RunAsync();
    return 0;
}

app.UseMiddleware<SecurityHeaders>();
app.UseForwardedHeaders();

// The installable app (K-23): the manifest with its own type; the browser never keeps the worker or the manifest, or an update would wait for days.
// Static files come before the sign-in and the first setup, so both answer to anybody.
app.UseStaticFiles(PwaFiles.Options());

// the session of the cookie (K-03) before the language: a signed-in person reads the pages in the language of its account
app.UseAuthentication();
app.UseRequestLocalization();

// a query with the character NUL answers 400: PostgreSQL stores no text with one (D-04)
app.UseNulGuard();

// The company of the request (K-02): the cookie matbiz.company, checked against the memberships on every request.
app.UseMiddleware<RequestCompanyMiddleware>();

// whoever changed something sees the counts of the menu as they are now (K-11)
app.UseMiddleware<BadgeFreshness>();

// a call of the client API that names a company its key may not work in answers 403 company_forbidden (K-16)
app.UseMiddleware<ClientApiGate>();

// the terms of the company's industry lie over the texts of the request (K-06)
app.UseEditionTerms();
app.UseRouting();

// the edge of the client API: every answer of /api/apps/v1 is JSON, nothing cached, bodies up to 4 MB (K-16)
app.UseClientApi();
app.UseRateLimiter();

// a form drawn for another company than the one the browser works in now is refused, before a lock or a page answers for the wrong one (D-04)
app.UseMiddleware<FormCompanyGuard>();

// a page or endpoint of a module that is off in the company of the request answers 404 (K-05); K-03 puts the sign-in before it
app.UseModuleGuard();

// a page or endpoint that names a right answers 403 without it, nobody goes to the sign-in (K-04)
app.UseRightGuard();

app.MapMatPlatform();
// the client API /api/apps/v1 (K-16): the sign-in of devices without a key, everything else behind the key; its OpenAPI document
app.MapMatBizWeb(ClientApiGuard.Require, api => api.MapDeviceSignIn());
app.MapOpenApi(ClientApiDocument.Path);
app.MapRazorPages();

await app.RunAsync();
return 0;

/// <summary>Makes the entry point visible to the tests (<c>WebApplicationFactory&lt;Program&gt;</c>).</summary>
public partial class Program;
