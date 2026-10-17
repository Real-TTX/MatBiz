using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Notifications.Data;

/// <summary>A message to one person in one tenant: what happened, and where to look. Not audited (there are many, and they are only hints).</summary>
public class Notification : TenantEntity, INotAudited
{
    /// <summary>Who it is for.</summary>
    public long UserId { get; set; }

    public string Title { get; set; } = "";

    public string? Body { get; set; }

    /// <summary>The page of the record it is about, when its module declares one.</summary>
    public string? Href { get; set; }

    public string Icon { get; set; } = "bell";

    /// <summary>Why: <c>subscription</c> (the person asked for this kind of event) or <c>assigned</c> (a task was given to them).</summary>
    public string Reason { get; set; } = "";

    public string EventType { get; set; } = "";

    /// <summary>The event it came from: a second delivery tells nobody twice.</summary>
    public Guid EventId { get; set; }

    public string? RecordType { get; set; }

    public long? RecordId { get; set; }

    public DateTime? ReadDate { get; set; }
}

/// <summary>A person wants to be told about one kind of event in the tenant.</summary>
public class NotificationSubscription : TenantEntity
{
    public long UserId { get; set; }

    public string EventType { get; set; } = "";
}

/// <summary>The database of the notification module: the schema <c>notifications</c>, owned by this module alone.</summary>
public class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "notifications";

    public override string Schema => SchemaName;

    protected override string Source => NotificationsModule.ModuleId;

    public DbSet<Notification> Notification => Set<Notification>();

    public DbSet<NotificationSubscription> NotificationSubscription => Set<NotificationSubscription>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Notification>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.EventId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserId, x.ReadDate });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(500);
            e.Property(x => x.Href).HasMaxLength(300);
            e.Property(x => x.Icon).HasMaxLength(50);
            e.Property(x => x.Reason).HasMaxLength(30);
            e.Property(x => x.EventType).HasMaxLength(100);
            e.Property(x => x.RecordType).HasMaxLength(100);
        });
        b.Entity<NotificationSubscription>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.EventType });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.EventType }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.EventType).HasMaxLength(100);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class NotificationsDesignFactory() : ModuleDesignTimeFactory<NotificationsDbContext>(NotificationsDbContext.SchemaName);
