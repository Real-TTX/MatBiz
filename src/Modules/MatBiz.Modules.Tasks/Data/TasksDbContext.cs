using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Tasks.Data;

public enum TaskStatus
{
    Open,
    InProgress,
    /// <summary>Waits for somebody else (a reply, a delivery).</summary>
    Waiting,
    Done,
    Cancelled,
}

public enum TaskPriority
{
    Low,
    Normal,
    High,
    Urgent,
}

/// <summary>A task of a tenant: what is to be done, by whom, until when, and (optionally) about which record of another module.</summary>
public class TaskItem : TenantEntity
{
    public string Title { get; set; } = "";

    public string? Description { get; set; }

    public TaskStatus Status { get; set; } = TaskStatus.Open;

    public TaskPriority Priority { get; set; } = TaskPriority.Normal;

    public DateOnly? DueDate { get; set; }

    public long? AssigneeUserId { get; set; }

    /// <summary>The kind of record the task is about (<c>crm.customer</c>, <c>products.product</c> …); no foreign key, another module owns it.</summary>
    public string? ReferenceType { get; set; }

    public long? ReferenceId { get; set; }

    /// <summary>How the record was called when the task was made (a name, a number).</summary>
    public string? ReferenceLabel { get; set; }

    /// <summary>Only when done: why it was cancelled.</summary>
    public string? CancelReason { get; set; }

    public DateTime? CompletedDate { get; set; }

    /// <summary>The rule that made the task, and the event that set it off (a second delivery of the event makes no second task).</summary>
    public long? RuleId { get; set; }

    public Guid? EventId { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? CustomValues { get; set; }

    public List<TaskComment> Comments { get; set; } = [];
}

/// <summary>A comment on a task (who wrote it: <c>CreateUserId</c>).</summary>
public class TaskComment : TenantEntity
{
    public long TaskItemId { get; set; }

    public TaskItem? TaskItem { get; set; }

    public string Text { get; set; } = "";
}

/// <summary>A workflow rule: when an event of a type occurs, a task is made from its templates.</summary>
public class TaskRule : TenantEntity
{
    public string Name { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <summary>The event that sets the rule off (<c>crm.customer.created</c>).</summary>
    public string EventType { get; set; } = "";

    /// <summary>The title of the task; <c>{name}</c>, <c>{number}</c> … are the fields of the event, <c>{type}</c> the event type.</summary>
    public string TitleTemplate { get; set; } = "";

    public string? DescriptionTemplate { get; set; }

    public TaskPriority Priority { get; set; } = TaskPriority.Normal;

    public long? AssigneeUserId { get; set; }

    /// <summary>Days from the event until the task is due; null = no due date.</summary>
    public int? DueInDays { get; set; }

    /// <summary>How many tasks the rule has made so far.</summary>
    public int RunCount { get; set; }

    public DateTime? LastRunDate { get; set; }
}

/// <summary>The database of the task module: the schema <c>tasks</c>, owned by this module alone.</summary>
public class TasksDbContext(DbContextOptions<TasksDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "tasks";

    public override string Schema => SchemaName;

    protected override string Source => TasksModule.ModuleId;

    public DbSet<TaskItem> TaskItem => Set<TaskItem>();

    public DbSet<TaskComment> TaskComment => Set<TaskComment>();

    public DbSet<TaskRule> TaskRule => Set<TaskRule>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<TaskItem>(e =>
        {
            e.Property(x => x.CustomValues).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.TenantId, x.AssigneeUserId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.ReferenceType, x.ReferenceId });
            e.HasIndex(x => new { x.RuleId, x.EventId }).IsUnique().HasFilter("\"EventId\" IS NOT NULL");
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.ReferenceLabel).HasMaxLength(200);
        });
        b.Entity<TaskComment>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(4000);
            e.HasOne(x => x.TaskItem).WithMany(x => x.Comments).HasForeignKey(x => x.TaskItemId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TaskRule>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.EventType });
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.EventType).HasMaxLength(100);
            e.Property(x => x.TitleTemplate).HasMaxLength(200);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class TasksDesignFactory() : ModuleDesignTimeFactory<TasksDbContext>(TasksDbContext.SchemaName);
