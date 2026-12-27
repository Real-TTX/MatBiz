using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace MatBiz.Kernel.Data;

/// <summary>
/// The base class of every database of MatBiz (port of <c>ModuleDbContext</c> of generation 2). The kernel and every module share one
/// database, each with a schema and a migration history of its own, and this class keeps the rules of ARCHITECTURE 5.1 so that no module can
/// forget them:
/// <list type="bullet">
/// <item>the schema (with the host's prefix), tables named like the class, enums as text, <c>decimal</c> as <c>numeric(18,2)</c>;</item>
/// <item><see cref="BizEntity.AppId"/> unique and fixed, <see cref="BizEntity.Revision"/> +1 on every change and the concurrency token;</item>
/// <item>the company: rows of other companies are invisible (query filter <see cref="CompanyFilter"/>), a new row gets the company of the
/// one who acts, a row of another company is never changed or deleted;</item>
/// <item>soft delete (query filter <see cref="SoftDeleteFilter"/>) and the audit columns;</item>
/// <item>in one transaction with the change: a line per record in <c>kernel.ChangeLog</c>, the events of <see cref="Publish"/> in the
/// outbox of the schema and the audit records for <see cref="IAuditSink"/>.</item>
/// </list>
/// A module's context is internal, takes <c>DbContextOptions&lt;TContext&gt;</c> and <see cref="BizDbDependencies"/>, is registered with
/// <see cref="BizDataServices.AddBizDbContext{TContext}"/> and has a <see cref="BizDesignTimeFactory{TContext}"/> for <c>dotnet ef</c>.
/// </summary>
public abstract class BizDbContext : DbContext
{
    /// <summary>The query filter that hides deleted rows; a history of deleted records switches it off with <c>IgnoreQueryFilters([SoftDeleteFilter])</c>.</summary>
    public const string SoftDeleteFilter = "SoftDelete";

    /// <summary>The query filter that hides the rows of other companies. No module switches it off; whoever works across companies does so company by company with <see cref="IBizHost.RunAs"/>.</summary>
    public const string CompanyFilter = "Company";

    /// <summary>The name of the table of the migration history in every schema.</summary>
    public const string HistoryTable = "__EFMigrationsHistory";

    /// <summary>The schema of the change log (without prefix).</summary>
    public const string KernelSchema = "kernel";

    private const int AuditLength = 500;

    private const int ChangeLogBatch = 1000;

    private static readonly HashSet<string> CommonColumns =
    [
        nameof(BizEntity.Id), nameof(BizEntity.AppId), nameof(BizEntity.Revision), nameof(BizEntity.CreateDate), nameof(BizEntity.CreateUserId),
        nameof(BizEntity.UpdateDate), nameof(BizEntity.UpdateUserId), nameof(ICompanyOwned.CompanyId), nameof(ISoftDeletable.UpdateState),
    ];

    private readonly BizDbDependencies _deps;

    /// <param name="options">The options (a module passes its <c>DbContextOptions&lt;TContext&gt;</c>).</param>
    /// <param name="deps">What the context needs from MatBiz.</param>
    protected BizDbContext(DbContextOptions options, BizDbDependencies deps)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(deps);
        _deps = deps;
    }

    /// <summary>The schema of the module, without the host's prefix (<c>sample</c>): the module's id.</summary>
    public abstract string Schema { get; }

    /// <summary>The host's prefix of every schema (<see cref="BizDataOptions.SchemaPrefix"/>); empty by default.</summary>
    public string SchemaPrefix => _deps.Data.SchemaPrefix;

    /// <summary>The schema in the database: <see cref="SchemaPrefix"/> and <see cref="Schema"/> (<c>matbiz_sample</c>).</summary>
    public string DatabaseSchema => SchemaPrefix + Schema;

    /// <summary>The company the query filter compares with: the one of the actor, -1 (none, so nothing shows) without one. EF reads it per query.</summary>
    public long CurrentCompanyId => _deps.Host.Actor.CompanyId ?? -1;

    /// <summary>Who acts, the clock, the connection.</summary>
    protected IBizHost Host => _deps.Host;

    /// <summary>The outbox of this schema.</summary>
    internal DbSet<OutboxMessage> OutboxMessage => Set<OutboxMessage>();

    /// <summary>
    /// The name of a kind of record outside the database: <see cref="RecordTypeAttribute"/>, else the schema (without prefix), a dot and the
    /// class name with a small first letter (<c>sample.note</c>).
    /// </summary>
    public string RecordType(Type entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        if (entityType.GetCustomAttribute<RecordTypeAttribute>() is { } named)
        {
            return named.Name;
        }

        var name = entityType.Name;
        return Schema + "." + char.ToLowerInvariant(name[0]) + name[1..];
    }

    // ------------------------------------------------------------------------------------------------------------- configuration and model

    /// <summary>The model of the module itself; the conventions of MatBiz are applied after it.</summary>
    protected abstract void OnModuleModelCreating(ModelBuilder modelBuilder);

    protected sealed override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);

        // The connection comes from the host and the history lives in the schema of the module (a history of its own per schema).
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.UseNpgsql(Host.ConnectionString, o => o.MigrationsHistoryTable(HistoryTable, DatabaseSchema));
        }
        else
        {
            new NpgsqlDbContextOptionsBuilder(optionsBuilder).MigrationsHistoryTable(HistoryTable, DatabaseSchema);
        }

        // The model depends on the prefix (one model per context and schema), and so do the migrations, which were made without one.
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, BizModelCacheKeyFactory>();
        optionsBuilder.ReplaceService<IMigrationsSqlGenerator, BizMigrationsSqlGenerator>();
        if (SchemaPrefix.Length > 0)
        {
            // the snapshot of the migrations knows the schema without the prefix: that is no change of the model
            optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        }
    }

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(DatabaseSchema);

        // IAuditChild.AuditRoot is no column and RecordRef no table
        modelBuilder.Ignore<RecordRef>();
        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => new { x.ProcessedDate, x.NextAttemptDate });
            e.Property(x => x.Type).HasMaxLength(200);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.CorrelationId).HasMaxLength(100);
        });

        OnModuleModelCreating(modelBuilder);
        ApplyConventions(modelBuilder);
    }

    private void ApplyConventions(ModelBuilder b)
    {
        foreach (var entityType in b.Model.GetEntityTypes().Where(t => !t.IsOwned()).ToList())
        {
            var clr = entityType.ClrType;
            foreach (var property in entityType.GetDeclaredProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type.IsEnum && type != typeof(UpdateState) && property.GetProviderClrType() is null)
                {
                    property.SetProviderClrType(typeof(string));
                    property.SetMaxLength(40);
                }
                else if (type == typeof(decimal) && property.GetColumnType() is null)
                {
                    property.SetColumnType("numeric(18,2)");
                }
            }

            // table, indexes and filters belong to the root of a hierarchy
            if (entityType.BaseType is not null)
            {
                continue;
            }

            entityType.SetTableName(clr.Name);
            var entity = b.Entity(clr);
            if (typeof(BizEntity).IsAssignableFrom(clr))
            {
                entity.HasIndex(nameof(BizEntity.AppId)).IsUnique();
                entity.Property(nameof(BizEntity.Revision)).IsConcurrencyToken();
            }

            if (typeof(ICompanyOwned).IsAssignableFrom(clr))
            {
                entity.HasIndex(nameof(ICompanyOwned.CompanyId));

                // in the WHERE of every UPDATE and DELETE: a forged id of another company's row changes nothing
                entity.Property(nameof(ICompanyOwned.CompanyId)).IsConcurrencyToken();
                entity.HasQueryFilter(CompanyFilter, SameCompany(clr));
            }

            if (typeof(ISoftDeletable).IsAssignableFrom(clr))
            {
                entity.HasQueryFilter(SoftDeleteFilter, NotDeleted(clr));
            }
        }
    }

    private static LambdaExpression NotDeleted(Type clrType)
    {
        var e = Expression.Parameter(clrType, "e");
        var body = Expression.NotEqual(Expression.Property(e, nameof(ISoftDeletable.UpdateState)), Expression.Constant(UpdateState.Deleted));
        return Expression.Lambda(body, e);
    }

    private LambdaExpression SameCompany(Type clrType)
    {
        // e => e.CompanyId == this.CurrentCompanyId: EF recognises the context instance and reads the property for every query
        var e = Expression.Parameter(clrType, "e");
        var current = Expression.Property(Expression.Constant(this), nameof(CurrentCompanyId));
        var body = Expression.Equal(Expression.Property(e, nameof(ICompanyOwned.CompanyId)), current);
        return Expression.Lambda(body, e);
    }

    // ------------------------------------------------------------------------------------------------------------- what callers use

    /// <summary>
    /// Stores an event in the outbox of this schema; it is saved with the next <c>SaveChanges</c>, in the transaction of the change it
    /// describes. The payload is written with <see cref="BizJson.Options"/>.
    /// </summary>
    /// <param name="type">The type (<c>sample.note.saved</c>).</param>
    /// <param name="version">The version of the payload's contract.</param>
    /// <param name="payload">The payload (a record of the module or of the contracts).</param>
    public void Publish(string type, int version, object payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);
        var actor = Host.Actor;
        OutboxMessage.Add(new OutboxMessage
        {
            EventId = Guid.CreateVersion7(),
            Type = type,
            Version = version,
            Payload = JsonSerializer.Serialize(payload, payload.GetType(), BizJson.Options),
            CompanyId = actor.CompanyId,
            PersonId = actor.PersonId,
            CorrelationId = actor.CorrelationId is { Length: > 0 } correlation ? correlation : null,
            OccurredDate = Host.Clock.GetUtcNow().UtcDateTime,
        });
    }

    /// <summary>
    /// Says which revision the caller saw: when it names another one than the record has, a <see cref="BizConflictException"/> with the
    /// current revision. Null checks nothing (the concurrency token still guards against a change in between).
    /// </summary>
    /// <exception cref="BizConflictException">The record has another revision.</exception>
    public void ExpectRevision(BizEntity entity, long? revision)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (revision is null)
        {
            return;
        }

        var entry = Entry(entity);
        if (entry.State == EntityState.Added)
        {
            return;
        }

        var stored = (long)entry.Property(nameof(BizEntity.Revision)).OriginalValue!;
        if (stored != revision)
        {
            throw new BizConflictException(stored);
        }
    }

    /// <summary>
    /// Writes a line to the change log for a change made without the change tracker (raw SQL, such as the atomic stock of W-01). Whoever
    /// writes raw SQL raises <see cref="BizEntity.Revision"/> in the same command and calls this in the same transaction.
    /// </summary>
    /// <typeparam name="TEntity">The kind of record.</typeparam>
    /// <param name="appId">The record.</param>
    /// <param name="revision">Its revision after the change.</param>
    /// <param name="kind">What happened.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>no_company</c>: a record of a company changed without one.</exception>
    public async Task LogChangeAsync<TEntity>(Guid appId, long revision, ChangeKind kind, CancellationToken ct = default)
        where TEntity : BizEntity
    {
        var actor = Host.Actor;
        long? companyId = null;
        if (typeof(ICompanyOwned).IsAssignableFrom(typeof(TEntity)))
        {
            companyId = actor.CompanyId ?? throw NoCompany();
        }

        var line = new ChangeLine(companyId, RecordType(typeof(TEntity)), appId, revision, kind);
        await Database.OpenConnectionAsync(ct);
        try
        {
            await WriteChangeLogAsync(Database.GetDbConnection(), Database.CurrentTransaction?.GetDbTransaction(), [line], actor, Host.Clock.GetUtcNow().UtcDateTime, ct);
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Holds the row of <paramref name="record"/> until the running transaction ends and reads it anew: whoever decides by reading its children
    /// (is there a default address, does the vacation fit) takes the row first, so a second one waits and then reads what the first one saved.
    /// Call it before changing the record: what is not saved yet is lost.
    /// </summary>
    /// <typeparam name="TEntity">The kind of record.</typeparam>
    /// <param name="record">The record, as read from this context.</param>
    /// <param name="ct">The cancellation.</param>
    /// <returns>False when the record was deleted in the meantime.</returns>
    /// <exception cref="InvalidOperationException">There is no transaction: the row would be free again at once.</exception>
    public async Task<bool> LockAsync<TEntity>(TEntity record, CancellationToken ct = default)
        where TEntity : BizEntity
    {
        ArgumentNullException.ThrowIfNull(record);
        var entry = Entry(record);
        var type = entry.Metadata;
        await using var command = LockCommand();
        command.CommandText = $"SELECT 1 FROM {Quote(type.GetSchema() ?? DatabaseSchema)}.{Quote(type.GetTableName() ?? type.ClrType.Name)} WHERE \"Id\" = {Parameter(command, "id", 0, record.Id, DbType.Int64)} FOR NO KEY UPDATE";
        await command.ExecuteScalarAsync(ct);
        await entry.ReloadAsync(ct);
        return entry.State != EntityState.Detached && record is not ISoftDeletable { UpdateState: UpdateState.Deleted };
    }

    /// <summary>
    /// Lets the running transaction alone change what hangs together over many rows of <typeparamref name="TEntity"/> in the company (a tree: two
    /// moves at once could close a circle); every other one that asks for the same waits until it ends. Reading is never held up.
    /// </summary>
    /// <typeparam name="TEntity">The kind of record.</typeparam>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="InvalidOperationException">There is no transaction: the lock would be free again at once.</exception>
    public async Task LockAllAsync<TEntity>(CancellationToken ct = default)
        where TEntity : BizEntity
    {
        await using var command = LockCommand();
        var key = SchemaPrefix + RecordType(typeof(TEntity)) + ":" + CurrentCompanyId.ToString(CultureInfo.InvariantCulture);
        command.CommandText = $"SELECT pg_advisory_xact_lock(hashtextextended({Parameter(command, "key", 0, key, DbType.String)}, 0))";
        await command.ExecuteScalarAsync(ct);
    }

    /// <summary>
    /// Holds what <paramref name="key"/> names in the company until the running transaction ends: together with others (<paramref name="shared"/>) or alone. The key is one for every context of the
    /// database, whatever its schema (<see cref="PeriodGuard"/>).
    /// </summary>
    internal async Task HoldKeyAsync(string key, bool shared, CancellationToken ct)
    {
        await using var command = LockCommand();
        var name = key + ":" + CurrentCompanyId.ToString(CultureInfo.InvariantCulture);
        command.CommandText = $"SELECT {(shared ? "pg_advisory_xact_lock_shared" : "pg_advisory_xact_lock")}(hashtextextended({Parameter(command, "key", 0, name, DbType.String)}, 0))";
        await command.ExecuteScalarAsync(ct);
    }

    private DbCommand LockCommand()
    {
        var transaction = Database.CurrentTransaction ?? throw new InvalidOperationException("A lock needs a transaction.");
        var command = Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        return command;
    }

    // ------------------------------------------------------------------------------------------------------------- saving

    private readonly HashSet<BizEntity> _shownAnew = [];

    /// <summary>
    /// Names <paramref name="record"/> in the change log with the next save that changes something, although nothing of its own changes: what clients see of it
    /// comes from another record (the main contact person of a company from its link). Its revision stays, so whoever is changing it meets no conflict.
    /// </summary>
    public void ShowAnew(BizEntity record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _shownAnew.Add(record);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        if (!ChangeTracker.HasChanges())
        {
            return 0;
        }

        GuardAppendOnly();
        var actor = Host.Actor;
        var now = Host.Clock.GetUtcNow().UtcDateTime;
        var pending = Stamp(actor, now);

        // one transaction for the change, the change log, the outbox and the audit: the caller's, else one of our own
        var own = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            int result;
            try
            {
                result = await base.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                if (own is not null)
                {
                    await own.RollbackAsync(CancellationToken.None);
                    await own.DisposeAsync();
                    own = null;
                }

                throw await ConflictAsync(ex, actor, cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
            {
                if (own is not null)
                {
                    await own.RollbackAsync(CancellationToken.None);
                    await own.DisposeAsync();
                    own = null;
                }

                if (await TakenAsync(unique, actor, cancellationToken) is { } known)
                {
                    throw known;
                }

                throw;
            }

            var connection = Database.GetDbConnection();
            var transaction = Database.CurrentTransaction!.GetDbTransaction();
            var lines = pending
                .Where(p => p.InChangeLog)
                .Select(p => new ChangeLine(ChangeCompany(p.Entity), p.RecordType, p.Entity.AppId, p.Entity.Revision, p.Kind))
                .Concat(_shownAnew.Where(r => pending.TrueForAll(p => p.Entity != r)).Select(r => new ChangeLine(ChangeCompany(r), RecordType(r.GetType()), r.AppId, r.Revision, ChangeKind.Updated)))
                .ToList();
            await WriteChangeLogAsync(connection, transaction, lines, actor, now, cancellationToken);

            var audits = pending.Where(p => p.Audit is not null).Select(p => p.Audit! with { CompanyId = ChangeCompany(p.Entity) }).ToList();
            if (audits.Count > 0)
            {
                await _deps.Audit.WriteAsync(connection, transaction, Schema, audits, cancellationToken);
            }

            if (own is not null)
            {
                await own.CommitAsync(cancellationToken);
            }

            if (acceptAllChangesOnSuccess)
            {
                ChangeTracker.AcceptAllChanges();
            }

            _shownAnew.Clear();
            return result;
        }
        catch when (own is not null)
        {
            await own.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (own is not null)
            {
                await own.DisposeAsync();
            }
        }
    }

    private sealed record Pending(BizEntity Entity, ChangeKind Kind, string RecordType, bool InChangeLog, AuditRecord? Audit);

    private sealed record ChangeLine(long? CompanyId, string RecordType, Guid AppId, long Revision, ChangeKind Kind);

    /// <summary>
    /// Guards the company, fills app id, revision, audit columns and state, turns the delete of a soft-deletable record into a change of
    /// its state, and collects what goes to the change log and the audit.
    /// </summary>
    private List<Pending> Stamp(BizActor actor, DateTime now)
    {
        var stamped = new List<(EntityEntry<BizEntity> Entry, ChangeKind Kind)>();
        foreach (var entry in ChangeTracker.Entries<BizEntity>().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            GuardCompany(entry, actor);

            ChangeKind kind;
            if (entry.State == EntityState.Added)
            {
                kind = ChangeKind.Created;
            }
            else if (entry.State == EntityState.Deleted)
            {
                kind = ChangeKind.Deleted;
                if (entry.Entity is ISoftDeletable soft)
                {
                    entry.State = EntityState.Modified;
                    soft.UpdateState = UpdateState.Deleted;
                }
            }
            else
            {
                kind = entry.Entity is ISoftDeletable { UpdateState: UpdateState.Deleted }
                       && (UpdateState)entry.Property(nameof(ISoftDeletable.UpdateState)).OriginalValue! != UpdateState.Deleted
                    ? ChangeKind.Deleted
                    : ChangeKind.Updated;
            }

            var entity = entry.Entity;
            if (entry.State == EntityState.Added)
            {
                if (entity.AppId == Guid.Empty)
                {
                    entity.AppId = Guid.CreateVersion7();
                }

                entity.Revision = 1;
                if (entity.CreateDate == default)
                {
                    entity.CreateDate = now;
                }

                entity.CreateUserId ??= actor.PersonId;
                entity.UpdateDate = entity.CreateDate;
                entity.UpdateUserId = entity.CreateUserId;
                if (entity is ISoftDeletable { UpdateState: UpdateState.Deleted } added)
                {
                    added.UpdateState = UpdateState.Created;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                // the app id, the creation and the revision belong to MatBiz: what a caller wrote there goes back
                Keep(entry, nameof(BizEntity.AppId));
                Keep(entry, nameof(BizEntity.CreateDate));
                Keep(entry, nameof(BizEntity.CreateUserId));
                entity.Revision = (long)entry.Property(nameof(BizEntity.Revision)).OriginalValue! + 1;
                entity.UpdateDate = now;
                entity.UpdateUserId = actor.PersonId;
                if (kind == ChangeKind.Updated && entity is ISoftDeletable { UpdateState: UpdateState.Created } modified)
                {
                    modified.UpdateState = UpdateState.Updated;
                }
            }

            stamped.Add((entry, kind));
        }

        // the audit after every entry is stamped: a child added with its main record names the main record's new app id
        var pending = new List<Pending>(stamped.Count);
        foreach (var (entry, kind) in stamped)
        {
            var entity = entry.Entity;
            var recordType = RecordType(entry.Metadata.ClrType);
            AuditRecord? audit = null;
            if (entity is not INotAudited)
            {
                var root = entity is IAuditChild child ? child.AuditRoot : new RecordRef(recordType, entity.AppId);
                audit = new AuditRecord(Action(kind), recordType, entity.AppId, root, Changes(entry, kind)) { CompanyId = entity.ChangeLogCompanyId };
            }

            pending.Add(new Pending(entity, kind, recordType, entity is not INotInChangeLog, audit));
        }

        return pending;
    }

    /// <summary>
    /// The company a change is filed under (<see cref="BizEntity.ChangeLogCompanyId"/>), read after the insert. A record that files its changes
    /// under its own key (the company itself, K-02) gets that key from the database, and until the save is accepted it stands in the entry
    /// only, not yet in the entity: for the question the entity holds it for a moment.
    /// </summary>
    private long? ChangeCompany(BizEntity entity)
    {
        var key = (long)Entry(entity).Property(nameof(BizEntity.Id)).CurrentValue!;
        if (entity.Id == key)
        {
            return entity.ChangeLogCompanyId;
        }

        var before = entity.Id;
        entity.Id = key;
        try
        {
            return entity.ChangeLogCompanyId;
        }
        finally
        {
            entity.Id = before;
        }
    }

    /// <summary>A record of a log (<c>kernel.AuditLog</c>) is only ever added: changing or deleting it through a context is refused.</summary>
    private void GuardAppendOnly()
    {
        foreach (var entry in ChangeTracker.Entries<IAppendOnly>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} is a log: its rows are never changed or deleted.");
            }
        }
    }

    private static void Keep(EntityEntry entry, string property)
    {
        var p = entry.Property(property);
        p.CurrentValue = p.OriginalValue;
        p.IsModified = false;
    }

    private static void GuardCompany(EntityEntry<BizEntity> entry, BizActor actor)
    {
        if (entry.Entity is not ICompanyOwned owned)
        {
            return;
        }

        var current = actor.CompanyId ?? throw NoCompany();
        if (entry.State == EntityState.Added)
        {
            if (owned.CompanyId == 0)
            {
                owned.CompanyId = current;
            }

            if (owned.CompanyId != current)
            {
                throw WrongCompany();
            }

            return;
        }

        // a record of another company is never changed, also not by a forged id or a changed company
        var original = (long)entry.Property(nameof(ICompanyOwned.CompanyId)).OriginalValue!;
        if (original != current || owned.CompanyId != current)
        {
            throw WrongCompany();
        }
    }

    private static string Action(ChangeKind kind) => kind switch
    {
        ChangeKind.Created => "created",
        ChangeKind.Updated => "updated",
        _ => "deleted",
    };

    /// <summary>
    /// The changed fields with their old and new values: every set field when created, the changed ones when updated (the original value as
    /// loaded is the old one), none when deleted; never the columns every table has nor a property with <see cref="NoAuditAttribute"/>.
    /// </summary>
    private static List<AuditChange> Changes(EntityEntry entry, ChangeKind kind)
    {
        var changes = new List<AuditChange>();
        if (kind == ChangeKind.Deleted)
        {
            return changes;
        }

        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            // a foreign key is an inner id (it never leaves the server; IAuditChild names the main record instead)
            if (CommonColumns.Contains(name)
                || property.Metadata.IsForeignKey()
                || property.Metadata.PropertyInfo?.IsDefined(typeof(NoAuditAttribute), inherit: true) == true
                || (entry.Entity is IAuditSelective selective && !selective.IsAudited(name)))
            {
                continue;
            }

            var current = AuditValue(property.CurrentValue);
            if (kind == ChangeKind.Created)
            {
                if (current is not null)
                {
                    changes.Add(new AuditChange(name, null, current));
                }

                continue;
            }

            if (!property.IsModified)
            {
                continue;
            }

            var original = AuditValue(property.OriginalValue);
            if (!string.Equals(original, current, StringComparison.Ordinal))
            {
                changes.Add(new AuditChange(name, original, current));
            }
        }

        return changes;
    }

    /// <summary>A value as the audit log keeps it: invariant (a date as ISO 8601), cut to 500 characters.</summary>
    private static string? AuditValue(object? value)
    {
        var text = value switch
        {
            null => null,
            DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("O", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            var v => v.ToString(),
        };
        return text is { Length: > AuditLength } ? text[..AuditLength] : text;
    }

    /// <summary>Writes lines of the change log with raw SQL on the connection and in the transaction of the change: no module needs the kernel's context for it.</summary>
    private async Task WriteChangeLogAsync(DbConnection connection, DbTransaction? transaction, IReadOnlyList<ChangeLine> lines, BizActor actor, DateTime now, CancellationToken ct)
    {
        var table = Quote(SchemaPrefix + KernelSchema) + ".\"ChangeLog\"";
        foreach (var batch in lines.Chunk(ChangeLogBatch))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var sql = new StringBuilder("INSERT INTO ").Append(table)
                .Append(" (\"CompanyId\", \"RecordType\", \"AppId\", \"Revision\", \"Kind\", \"ChangedAt\", \"PersonId\") VALUES ");
            for (var i = 0; i < batch.Length; i++)
            {
                var line = batch[i];
                sql.Append(i == 0 ? "(" : ", (")
                    .Append(Parameter(command, "c", i, line.CompanyId, DbType.Int64)).Append(", ")
                    .Append(Parameter(command, "t", i, line.RecordType, DbType.String)).Append(", ")
                    .Append(Parameter(command, "a", i, line.AppId, DbType.Guid)).Append(", ")
                    .Append(Parameter(command, "r", i, line.Revision, DbType.Int64)).Append(", ")
                    .Append(Parameter(command, "k", i, ChangeKindName(line.Kind), DbType.String)).Append(", ")
                    .Append(Parameter(command, "d", i, now, null)).Append(", ")
                    .Append(Parameter(command, "p", i, actor.PersonId, DbType.Int64)).Append(')');
            }

            command.CommandText = sql.ToString();
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>The name of a kind of change in the change log: <c>created</c>, <c>updated</c>, <c>deleted</c>.</summary>
    internal static string ChangeKindName(ChangeKind kind) => Action(kind);

    private static string Parameter(DbCommand command, string prefix, int index, object? value, DbType? type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = prefix + index.ToString(CultureInfo.InvariantCulture);
        parameter.Value = value ?? DBNull.Value;
        if (type is { } dbType)
        {
            // a UTC DateTime is left to Npgsql: it writes it as timestamp with time zone
            parameter.DbType = dbType;
        }

        command.Parameters.Add(parameter);
        return "@" + parameter.ParameterName;
    }

    /// <summary>
    /// What a failed concurrency check means: the row belongs to another company (<c>wrong_company</c>), or someone changed it in between
    /// (<see cref="BizConflictException"/> with the revision stored now).
    /// </summary>
    private async Task<Exception> ConflictAsync(DbUpdateConcurrencyException ex, BizActor actor, CancellationToken ct)
    {
        var entry = ex.Entries.FirstOrDefault(e => e.Entity is BizEntity);
        if (entry is null)
        {
            return ex;
        }

        return await StoredConflictAsync(entry, actor, ct) ?? new BizConflictException((long)entry.Property(nameof(BizEntity.Revision)).OriginalValue!);
    }

    /// <summary>
    /// What a value that must be unique but is there already means, when it is no rule of the module: the id a client chose for a new record
    /// belongs to another one (<c>id_taken</c>; a deleted record keeps its id), or a changed record of this save has another revision by now
    /// (<see cref="BizConflictException"/>: the other one saved its child, such as the next version, first). Else null, and the violation stays
    /// what it is.
    /// </summary>
    private async Task<Exception?> TakenAsync(PostgresException unique, BizActor actor, CancellationToken ct)
    {
        var entries = ChangeTracker.Entries<BizEntity>().ToList();
        if (entries.Any(e => e.State == EntityState.Added && IsAppIdIndex(e.Metadata, unique.ConstraintName)))
        {
            return new BizException("id_taken", "kernel.Error.IdTaken") { Field = "Id" };
        }

        foreach (var entry in entries.Where(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            if (await StoredConflictAsync(entry, actor, ct) is { } conflict)
            {
                return conflict;
            }
        }

        return null;
    }

    private static bool IsAppIdIndex(IEntityType type, string? constraint) =>
        type.GetIndexes().Any(i => i.IsUnique && i.Properties is [{ Name: nameof(BizEntity.AppId) }] && i.GetDatabaseName() == constraint);

    /// <summary>Why the row of <paramref name="entry"/> cannot be saved as it was read: gone, of another company, changed; null when it is as read.</summary>
    private async Task<BizException?> StoredConflictAsync(EntityEntry entry, BizActor actor, CancellationToken ct)
    {
        var owned = entry.Entity is ICompanyOwned;
        var schema = entry.Metadata.GetSchema() ?? DatabaseSchema;
        var table = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name;
        await Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = Database.GetDbConnection().CreateCommand();
            command.Transaction = Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $"SELECT \"Revision\"{(owned ? ", \"CompanyId\"" : string.Empty)} FROM {Quote(schema)}.{Quote(table)} WHERE \"Id\" = {Parameter(command, "id", 0, entry.Property(nameof(BizEntity.Id)).CurrentValue, DbType.Int64)}";
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return new BizConflictException(null);
            }

            if (owned && reader.GetInt64(1) != actor.CompanyId)
            {
                return WrongCompany();
            }

            var stored = reader.GetInt64(0);
            return stored == (long)entry.Property(nameof(BizEntity.Revision)).OriginalValue! ? null : new BizConflictException(stored);
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");

    private static BizException WrongCompany() => new("wrong_company", "kernel.Error.WrongCompany");
}
