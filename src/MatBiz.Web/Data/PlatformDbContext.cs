using MatBiz.Sdk.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Data;

/// <summary>
/// The database of the platform core (schema <c>platform</c>): people, sessions, tenants, rights, modules, plugins, API keys, webhooks, share links, the
/// audit log and backup. It is a <see cref="ModuleDbContext"/> like every module's: the same conventions, the same audit, the same outbox.
/// </summary>
public class PlatformDbContext(DbContextOptions<PlatformDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "platform";

    public override string Schema => SchemaName;

    public DbSet<User> User => Set<User>();

    public DbSet<UserTotp> UserTotp => Set<UserTotp>();

    public DbSet<UserRecoveryCode> UserRecoveryCode => Set<UserRecoveryCode>();

    public DbSet<UserSession> UserSession => Set<UserSession>();

    public DbSet<Tenant> Tenant => Set<Tenant>();

    public DbSet<TenantMember> TenantMember => Set<TenantMember>();

    public DbSet<ModuleState> ModuleState => Set<ModuleState>();

    public DbSet<RolePermission> RolePermission => Set<RolePermission>();

    public DbSet<ApiKey> ApiKey => Set<ApiKey>();

    public DbSet<WebhookSubscription> WebhookSubscription => Set<WebhookSubscription>();

    public DbSet<WebhookDelivery> WebhookDelivery => Set<WebhookDelivery>();

    public DbSet<ShareLink> ShareLink => Set<ShareLink>();

    public DbSet<AuditLog> AuditLog => Set<AuditLog>();

    public DbSet<Plugin> Plugin => Set<Plugin>();

    public DbSet<BackupTarget> BackupTarget => Set<BackupTarget>();

    public DbSet<BackupPlan> BackupPlan => Set<BackupPlan>();

    public DbSet<BackupRun> BackupRun => Set<BackupRun>();

    public DbSet<LookupEntry> LookupEntry => Set<LookupEntry>();

    public DbSet<CustomField> CustomField => Set<CustomField>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => x.ExternalSubject).IsUnique().HasFilter("\"ExternalSubject\" IS NOT NULL");
            e.HasOne(x => x.Totp).WithOne(x => x.User).HasForeignKey<UserTotp>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.Initials);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.DisplayName).HasMaxLength(200);
        });
        b.Entity<UserTotp>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<UserRecoveryCode>().HasOne(x => x.UserTotp).WithMany(x => x.RecoveryCodes).HasForeignKey(x => x.UserTotpId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserSession>(e =>
        {
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Tenant>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Slug).HasMaxLength(60);
        });
        b.Entity<TenantMember>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany(x => x.Members).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany(x => x.Memberships).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ModuleState>().HasIndex(x => new { x.TenantId, x.ModuleId }).IsUnique();
        b.Entity<RolePermission>().HasIndex(x => new { x.Role, x.Permission }).IsUnique();
        b.Entity<ApiKey>(e =>
        {
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.HasIndex(x => x.Prefix);
        });
        b.Entity<WebhookSubscription>().Property(x => x.Url).HasMaxLength(2000);
        b.Entity<WebhookDelivery>(e =>
        {
            e.HasIndex(x => new { x.State, x.NextAttemptDate });
            e.HasIndex(x => new { x.SubscriptionId, x.EventId }).IsUnique();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ShareLink>(e =>
        {
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => new { x.ResourceType, x.ResourceId });
        });
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.OccurredDate);
            e.HasIndex(x => new { x.TenantId, x.OccurredDate });
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.Property(x => x.Changes).HasColumnType("jsonb");
        });
        b.Entity<Plugin>(e =>
        {
            e.HasIndex(x => x.PluginId).IsUnique();
            e.Property(x => x.Manifest).HasColumnType("jsonb");
        });
        b.Entity<BackupPlan>().HasOne(x => x.Target).WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LookupEntry>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ListKey, x.Key }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.ListKey).HasMaxLength(100);
            e.Property(x => x.Key).HasMaxLength(60);
            e.Property(x => x.Label).HasMaxLength(200);
            e.Property(x => x.Color).HasMaxLength(20);
        });
        b.Entity<CustomField>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.Key }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.RecordType).HasMaxLength(100);
            e.Property(x => x.Key).HasMaxLength(60);
            e.Property(x => x.Label).HasMaxLength(200);
            e.Property(x => x.Section).HasMaxLength(100);
            e.Property(x => x.LookupKey).HasMaxLength(100);
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.Hint).HasMaxLength(300);
        });
        b.Entity<BackupRun>().HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.SetNull);
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class PlatformDesignFactory() : ModuleDesignTimeFactory<PlatformDbContext>(PlatformDbContext.SchemaName);
