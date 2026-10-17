using System.Linq.Expressions;
using System.Text.Json;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;

namespace MatBiz.Sdk.Data;

/// <summary>State of a record that can be deleted "softly": the row stays, the application no longer sees it.</summary>
public enum UpdateState : short
{
    Deleted = 0,
    Created = 1,
    Updated = 2,
}

/// <summary>Every table has a bigint <c>Id</c> and the four audit columns, which <see cref="ModuleDbContext"/> fills on save.</summary>
public abstract class AuditedEntity
{
    public long Id { get; set; }

    public DateTime CreateDate { get; set; }

    public long? CreateUserId { get; set; }

    public DateTime UpdateDate { get; set; }

    public long? UpdateUserId { get; set; }
}

/// <summary>A record with <see cref="UpdateState"/>: a delete through the context only sets the state; a query filter hides deleted rows.</summary>
public interface ISoftDeletable
{
    UpdateState UpdateState { get; set; }
}

/// <summary>A record that belongs to one tenant. The context fills <see cref="TenantId"/> on insert and hides the rows of other tenants.</summary>
public interface ITenantOwned
{
    long TenantId { get; set; }
}

/// <summary>The usual business record: audited, soft-deletable, owned by a tenant.</summary>
public abstract class TenantEntity : AuditedEntity, ITenantOwned, ISoftDeletable
{
    public long TenantId { get; set; }

    public UpdateState UpdateState { get; set; } = UpdateState.Created;
}

/// <summary>A record whose changes are not written to the audit log (the log itself, sessions, deliveries): it would only be noise or a loop.</summary>
public interface INotAudited;

/// <summary>Marks a property whose value must not be written to the audit log (a secret, a hash, a large text).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NoAuditAttribute : Attribute;

/// <summary>An event waiting in the outbox of a module: stored with the change that caused it, delivered by the platform afterwards.</summary>
public class OutboxMessage : AuditedEntity
{
    public Guid EventId { get; set; } = Guid.NewGuid();

    public string Type { get; set; } = "";

    public int Version { get; set; } = 1;

    public string Payload { get; set; } = "{}";

    public long? TenantId { get; set; }

    public long? UserId { get; set; }

    public string? CorrelationId { get; set; }

    public DateTime OccurredDate { get; set; }

    public DateTime? ProcessedDate { get; set; }

    public int Attempts { get; set; }

    public DateTime? NextAttemptDate { get; set; }

    public string? LastError { get; set; }
}

/// <summary>A change of a record, as the audit log keeps it.</summary>
public sealed record AuditRecord(string Action, string EntityType, long? EntityId, IReadOnlyDictionary<string, string?> Changes);

/// <summary>Where a module context sends what changed after a successful save (the audit log of the platform).</summary>
public interface IAuditSink
{
    Task WriteAsync(string source, IReadOnlyList<AuditRecord> records, CancellationToken ct);
}

/// <summary>What every module context needs from the platform; registered by the host, so a module context has one constructor parameter besides its options.</summary>
public sealed record ModuleDbDependencies(IPlatformContext Platform, IAuditSink Audit, TimeProvider Clock)
{
    /// <summary>For <c>dotnet ef</c>: nobody acts, nothing is audited.</summary>
    public static ModuleDbDependencies DesignTime { get; } = new(new NobodyContext(), new NoAudit(), TimeProvider.System);

    private sealed class NoAudit : IAuditSink
    {
        public Task WriteAsync(string source, IReadOnlyList<AuditRecord> records, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class NobodyContext : IPlatformContext
    {
        public long? UserId => null;
        public string? UserName => null;
        public long? TenantId => null;
        public string? TenantName => null;
        public bool IsAuthenticated => false;
        public bool IsAdmin => false;
        public string CorrelationId => "design-time";
        public string? IpAddress => null;
        public bool Has(string permission) => false;
        public IDisposable RunAs(long? userId, long? tenantId, string name, bool isAdmin = true) => new Noop();

        private sealed class Noop : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}

/// <summary>
/// The base class of every module database. It keeps the conventions of MatBiz so that a module cannot forget them:
/// <list type="bullet">
/// <item>the module's own schema (data sovereignty), tables named like the entity (PascalCase), enums as text (except <see cref="UpdateState"/>), money with two decimals;</item>
/// <item>the audit columns, filled on every save; a delete of an <see cref="ISoftDeletable"/> only sets <see cref="UpdateState.Deleted"/>;</item>
/// <item>the tenant: rows of other tenants are invisible (query filter "Tenant"), a new row gets the active tenant, a change of another tenant's row is refused;</item>
/// <item>the outbox: <see cref="Publish"/> stores an event in the same transaction as the change;</item>
/// <item>the audit log: what changed is handed to the platform after a successful save.</item>
/// </list>
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, ModuleDbDependencies deps) : DbContext(options)
{
    public const string SoftDeleteFilter = "SoftDelete";

    public const string TenantFilter = "Tenant";

    private static readonly HashSet<string> AuditColumns =
        [nameof(AuditedEntity.Id), nameof(AuditedEntity.CreateDate), nameof(AuditedEntity.CreateUserId), nameof(AuditedEntity.UpdateDate), nameof(AuditedEntity.UpdateUserId)];

    /// <summary>The schema of the module (<c>crm</c>).</summary>
    public abstract string Schema { get; }

    /// <summary>The source written to the audit log and to events (the module id).</summary>
    protected virtual string Source => Schema;

    protected IPlatformContext Platform => deps.Platform;

    public DbSet<OutboxMessage> OutboxMessage => Set<OutboxMessage>();

    /// <summary>The tenant the query filter compares with; -1 (no tenant) shows nothing. EF reads it per query.</summary>
    public long CurrentTenantId => deps.Platform.TenantId ?? -1;

    /// <summary>The model of the module itself; the conventions are applied after it.</summary>
    protected abstract void OnModuleModelCreating(ModelBuilder modelBuilder);

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => new { x.ProcessedDate, x.NextAttemptDate });
            e.Property(x => x.Payload).HasColumnType("jsonb");
        });

        OnModuleModelCreating(modelBuilder);
        ApplyConventions(modelBuilder);
    }

    private void ApplyConventions(ModelBuilder b)
    {
        foreach (var entityType in b.Model.GetEntityTypes().Where(t => !t.IsOwned()))
        {
            entityType.SetTableName(entityType.ClrType.Name);
            foreach (var property in entityType.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type.IsEnum && type != typeof(UpdateState) && type != typeof(DayOfWeek))
                {
                    property.SetProviderClrType(typeof(string));
                    property.SetMaxLength(40);
                }
                else if (type == typeof(decimal) && property.GetColumnType() is null)
                {
                    property.SetColumnType("numeric(18,2)");
                }
            }

            var clr = entityType.ClrType;
            if (typeof(ISoftDeletable).IsAssignableFrom(clr))
            {
                b.Entity(clr).HasQueryFilter(SoftDeleteFilter, NotDeleted(clr));
            }

            if (typeof(ITenantOwned).IsAssignableFrom(clr))
            {
                b.Entity(clr).HasQueryFilter(TenantFilter, SameTenant(clr));
                b.Entity(clr).HasIndex(nameof(ITenantOwned.TenantId));
            }
        }
    }

    private static LambdaExpression NotDeleted(Type clrType)
    {
        var e = Expression.Parameter(clrType, "e");
        var body = Expression.NotEqual(Expression.Property(e, nameof(ISoftDeletable.UpdateState)), Expression.Constant(UpdateState.Deleted));
        return Expression.Lambda(body, e);
    }

    private LambdaExpression SameTenant(Type clrType)
    {
        // e => e.TenantId == this.CurrentTenantId: EF recognises the context instance and reads the property for every query.
        var e = Expression.Parameter(clrType, "e");
        var current = Expression.Property(Expression.Constant(this), nameof(CurrentTenantId));
        var body = Expression.Equal(Expression.Property(e, nameof(ITenantOwned.TenantId)), current);
        return Expression.Lambda(body, e);
    }

    /// <summary>Stores an event in the outbox of this module; it is saved with the next <c>SaveChanges</c>, together with the change it describes.</summary>
    public void Publish(string type, int version, object payload)
    {
        OutboxMessage.Add(new OutboxMessage
        {
            Type = type,
            Version = version,
            Payload = JsonSerializer.Serialize(payload, EventEnvelope.Json),
            TenantId = deps.Platform.TenantId,
            UserId = deps.Platform.UserId,
            CorrelationId = deps.Platform.CorrelationId,
            OccurredDate = deps.Clock.GetUtcNow().UtcDateTime,
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var pending = Stamp();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (pending.Count > 0)
        {
            var records = pending.Select(p => p.Complete()).ToList();
            await deps.Audit.WriteAsync(Source, records, cancellationToken);
        }

        return result;
    }

    private sealed class PendingAudit(string action, EntityEntry entry, Dictionary<string, string?> changes)
    {
        public AuditRecord Complete()
            => new(action, entry.Metadata.ClrType.Name, (entry.Entity as AuditedEntity)?.Id, changes);
    }

    /// <summary>Fills the audit columns and the tenant, turns deletes of soft-deletable records into a state change and collects what the audit log gets.</summary>
    private List<PendingAudit> Stamp()
    {
        var now = deps.Clock.GetUtcNow().UtcDateTime;
        var userId = deps.Platform.UserId;
        var tenantId = deps.Platform.TenantId;
        var audits = new List<PendingAudit>();

        foreach (var entry in ChangeTracker.Entries<AuditedEntity>().ToList())
        {
            if (entry.Entity is OutboxMessage)
            {
                if (entry.State == EntityState.Added && entry.Entity.CreateDate == default)
                {
                    entry.Entity.CreateDate = entry.Entity.UpdateDate = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Entity.UpdateDate = now;
                }

                continue;
            }

            var action = entry.State switch
            {
                EntityState.Added => "created",
                EntityState.Modified => "updated",
                EntityState.Deleted => "deleted",
                _ => null,
            };
            if (action is null)
            {
                continue;
            }

            GuardTenant(entry, tenantId, deps.Platform.IsAdmin);

            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable soft)
            {
                entry.State = EntityState.Modified;
                soft.UpdateState = UpdateState.Deleted;
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.CreateDate == default)
                    {
                        entry.Entity.CreateDate = now;
                    }

                    entry.Entity.CreateUserId ??= userId;
                    entry.Entity.UpdateDate = entry.Entity.CreateDate;
                    entry.Entity.UpdateUserId = entry.Entity.CreateUserId;
                    if (entry.Entity is ISoftDeletable added && added.UpdateState == UpdateState.Deleted)
                    {
                        added.UpdateState = UpdateState.Created;
                    }

                    break;
                case EntityState.Modified:
                    entry.Entity.UpdateDate = now;
                    entry.Entity.UpdateUserId = userId;
                    entry.Property(nameof(AuditedEntity.CreateDate)).IsModified = false;
                    entry.Property(nameof(AuditedEntity.CreateUserId)).IsModified = false;
                    if (entry.Entity is ISoftDeletable modified && modified.UpdateState == UpdateState.Created)
                    {
                        modified.UpdateState = UpdateState.Updated;
                    }

                    break;
            }

            if (entry.Entity is not INotAudited)
            {
                audits.Add(new PendingAudit(action, entry, Changes(entry, action)));
            }
        }

        return audits;
    }

    private static void GuardTenant(EntityEntry<AuditedEntity> entry, long? tenantId, bool isAdmin)
    {
        if (entry.Entity is not ITenantOwned owned)
        {
            return;
        }

        if (entry.State == EntityState.Added)
        {
            if (owned.TenantId == 0)
            {
                owned.TenantId = tenantId ?? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name}: Es ist kein Mandant aktiv, der Datensatz kann nicht angelegt werden.");
            }
        }

        // A record of another tenant is never changed through a context of this tenant (also not by a forged id in a form). Administrators work across
        // tenants on purpose (the platform pages that manage keys, webhooks and plugins of every tenant).
        if (isAdmin)
        {
            return;
        }

        var original = entry.State == EntityState.Added ? owned.TenantId : (long)entry.OriginalValues[nameof(ITenantOwned.TenantId)]!;
        if (tenantId is { } current && (original != current || owned.TenantId != current))
        {
            throw new InvalidOperationException($"{entry.Metadata.ClrType.Name}: Der Datensatz gehört zu einem anderen Mandanten.");
        }
    }

    private static Dictionary<string, string?> Changes(EntityEntry entry, string action)
    {
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (AuditColumns.Contains(name) || property.Metadata.PropertyInfo?.GetCustomAttributes(typeof(NoAuditAttribute), true).Length > 0)
            {
                continue;
            }

            if (action == "updated" && !property.IsModified)
            {
                continue;
            }

            var value = property.CurrentValue switch
            {
                null => null,
                DateTime d => d.ToString("O"),
                IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                var v => v.ToString(),
            };
            changes[name] = value is { Length: > 500 } ? value[..500] + "…" : value;
        }

        return changes;
    }
}

/// <summary>
/// Lets <c>dotnet ef migrations add</c> create a module context without starting the application:
/// <c>public sealed class CrmDesignFactory() : ModuleDesignTimeFactory&lt;CrmDbContext&gt;("crm");</c>
/// </summary>
public abstract class ModuleDesignTimeFactory<TContext>(string schema) : IDesignTimeDbContextFactory<TContext> where TContext : ModuleDbContext
{
    public TContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TContext>()
            .UseNpgsql("Host=localhost;Database=matbiz_design;Username=postgres;Password=postgres", o => o.MigrationsHistoryTable("__EFMigrationsHistory", schema))
            .Options;
        return (TContext)Activator.CreateInstance(typeof(TContext), options, ModuleDbDependencies.DesignTime)!;
    }
}
