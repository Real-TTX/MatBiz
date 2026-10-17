using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Plugins.Sample;

/// <summary>
/// The sample plugin "Hallo": every new customer of the CRM gets a greeting (an event handler writes it into the plugin's own schema); a page and an
/// API endpoint list the greetings; a tile counts them. It knows the CRM only by the contract of its event (crm.customer.created, version 1).
/// </summary>
public sealed class HelloModule : MatBizModule
{
    public const string ModuleId = "sample-hello";

    public const string ViewPermission = "sample-hello.view";

    public override string Id => ModuleId;

    public override string Name => "Hallo-Plugin";

    public override string Description => "Begrüßt jeden neuen Kunden (Beispiel für ein Plugin).";

    public override string Version => "1.0.1";

    public override string Icon => "sparkles";

    public override IReadOnlyList<string> DependsOn => ["crm"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(ViewPermission, "Begrüßungen ansehen", "Die Seite und die API des Hallo-Plugins.", PlatformRole.User)
            .Setting(new SettingDefinition("greeting", "Begrüßungstext", SettingType.Text) { Default = "Willkommen, {0}!", Max = 200, Hint = "{0} ist der Name des Kunden." })
            .Menu("Erweiterungen", 90, new MenuEntry("Begrüßungen", "/sample-hello", "sparkles", ViewPermission))
            .Database<HelloDbContext>(HelloDbContext.SchemaName)
            .DashboardTile<GreetingTile>()
            .On<CustomerGreeter>("crm.customer.created");
    }

    public override void MapApi(IEndpointRouteBuilder api)
    {
        api.MapGet("/greetings", async (HelloDbContext db, CancellationToken ct) =>
                TypedResults.Ok(await db.Greeting.AsNoTracking().OrderByDescending(g => g.Id).Take(100)
                    .Select(g => new GreetingDto(g.Id, g.CustomerId, g.CustomerName, g.Text, g.CreateDate)).ToListAsync(ct)))
            .RequirePermission(ViewPermission)
            .WithName("sample-hello.greetings.list")
            .WithSummary("Die letzten Begrüßungen.");
    }
}

public sealed record GreetingDto(long Id, long CustomerId, string CustomerName, string Text, DateTime CreateDate);

/// <summary>A greeting for a new customer.</summary>
public class Greeting : TenantEntity
{
    public long CustomerId { get; set; }

    public string CustomerName { get; set; } = "";

    public string Text { get; set; } = "";

    /// <summary>The event that caused it: a second delivery of the same event greets no one twice.</summary>
    public Guid EventId { get; set; }
}

public class HelloDbContext(DbContextOptions<HelloDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "sample_hello";

    public override string Schema => SchemaName;

    protected override string Source => HelloModule.ModuleId;

    public DbSet<Greeting> Greeting => Set<Greeting>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Greeting>().HasIndex(g => g.EventId).IsUnique();
}

public sealed class HelloDesignFactory() : ModuleDesignTimeFactory<HelloDbContext>(HelloDbContext.SchemaName);

/// <summary>Receives crm.customer.created (version 1) and writes the greeting, once per event.</summary>
public sealed class CustomerGreeter(HelloDbContext db, ISettings settings) : IEventHandler
{
    private sealed record CustomerCreated(long Id, string Number, string Name);

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || await db.Greeting.AnyAsync(g => g.EventId == envelope.Id, ct))
        {
            return;
        }

        var customer = envelope.DataAs<CustomerCreated>();
        var template = settings.Get(HelloModule.ModuleId, "greeting") ?? "Willkommen, {0}!";
        db.Greeting.Add(new Greeting
        {
            CustomerId = customer.Id,
            CustomerName = customer.Name,
            Text = template.Replace("{0}", customer.Name, StringComparison.Ordinal),
            EventId = envelope.Id,
        });
        await db.SaveChangesAsync(ct);
    }
}

public sealed class GreetingTile(HelloDbContext db) : IDashboardTile
{
    public string? Permission => HelloModule.ViewPermission;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var count = await db.Greeting.CountAsync(ct);
        return new DashboardTileValue("Begrüßte Kunden", count.ToString(System.Globalization.CultureInfo.GetCultureInfo("de-DE")), "aus dem Hallo-Plugin", "sparkles", "/sample-hello", Order: 90);
    }
}
