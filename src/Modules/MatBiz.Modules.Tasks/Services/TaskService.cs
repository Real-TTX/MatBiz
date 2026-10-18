using System.Globalization;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;
using TaskStatus = MatBiz.Modules.Tasks.Data.TaskStatus;

namespace MatBiz.Modules.Tasks.Services;

/// <summary>What a person or the API sends to create or change a task.</summary>
public sealed record TaskInput
{
    public string Title { get; init; } = "";

    public string? Description { get; init; }

    public TaskStatus Status { get; init; } = TaskStatus.Open;

    public TaskPriority Priority { get; init; } = TaskPriority.Normal;

    public DateOnly? DueDate { get; init; }

    public long? AssigneeUserId { get; init; }

    public string? ReferenceType { get; init; }

    public long? ReferenceId { get; init; }

    public string? ReferenceLabel { get; init; }

    /// <summary>Required when the status is "Cancelled", dropped otherwise.</summary>
    public string? CancelReason { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record RuleInput
{
    public string Name { get; init; } = "";

    public bool IsActive { get; init; } = true;

    public string EventType { get; init; } = "";

    public string TitleTemplate { get; init; } = "";

    public string? DescriptionTemplate { get; init; }

    public TaskPriority Priority { get; init; } = TaskPriority.Normal;

    public long? AssigneeUserId { get; init; }

    public int? DueInDays { get; init; }
}

/// <summary>The payload of the task events (version 1). <c>DueDate</c> is an ISO date (yyyy-MM-dd) or null.</summary>
public sealed record TaskEventPayload(long Id, string Title, string Status, string Priority, string? DueDate, long? AssigneeUserId, string? ReferenceType, long? ReferenceId, long? RuleId);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of tasks and workflow rules, for the pages, the REST API and the workflow runner alike: checks (the assignee must work in the
/// tenant, a cancellation needs a reason), the completion date, the events. Everything happens in the active tenant.
/// </summary>
public sealed class TaskService(TasksDbContext db, ISettings settings, IUserDirectory users, IEventCatalog catalog, TimeProvider clock, ICustomFields customFields)
{
    public DateOnly Today => Fmt.Today(clock);

    /// <summary>The due date a new task suggests (the setting "Fällig nach"), or null.</summary>
    public DateOnly? DefaultDueDate
        => int.TryParse(settings.Get(TasksModule.ModuleId, TasksModule.Settings.DefaultDueDays), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ? Today.AddDays(days) : null;

    public IQueryable<TaskItem> Query() => db.TaskItem.AsNoTracking();

    public Task<TaskItem?> FindAsync(long id, CancellationToken ct = default)
        => db.TaskItem.Include(t => t.Comments.OrderBy(c => c.CreateDate)).FirstOrDefaultAsync(t => t.Id == id, ct);

    /// <summary>The events a rule can listen to: those of the other modules (a rule never reacts to the tasks themselves).</summary>
    public IReadOnlyList<(string Type, string Description)> EventTypes
        => [.. catalog.Events.Where(e => e.ModuleId != TasksModule.ModuleId).Select(e => (e.Type, e.Description)).Distinct().OrderBy(e => e.Type, StringComparer.Ordinal)];

    public async Task<Dictionary<string, string>> ValidateAsync(TaskInput input, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Title))
        {
            errors[nameof(TaskInput.Title)] = "Bitte gib an, was zu tun ist.";
        }
        else if (input.Title.Trim().Length > 200)
        {
            errors[nameof(TaskInput.Title)] = "Der Titel ist zu lang (höchstens 200 Zeichen).";
        }

        if (input.Status == TaskStatus.Cancelled && string.IsNullOrWhiteSpace(input.CancelReason))
        {
            errors[nameof(TaskInput.CancelReason)] = "Bitte gib an, warum die Aufgabe abgebrochen wird.";
        }

        if (input.AssigneeUserId is { } assignee && !await IsMemberAsync(assignee, ct))
        {
            errors[nameof(TaskInput.AssigneeUserId)] = "Diese Person arbeitet nicht in diesem Mandanten.";
        }

        if (input.DueDate is { } due && (due.Year < 2000 || due.Year > 2100))
        {
            errors[nameof(TaskInput.DueDate)] = "Das Datum ist nicht plausibel.";
        }

        if (input.ReferenceType is { Length: > 0 } type && (input.ReferenceId is null || !References.IsValidType(type)))
        {
            errors[nameof(TaskInput.ReferenceType)] = "Der Bezug ist unvollständig.";
        }

        return errors;
    }

    public async Task<ChangeResult<TaskItem>> CreateAsync(TaskInput input, CancellationToken ct = default)
    {
        var errors = await ValidateAsync(input, ct);
        if (errors.Count > 0)
        {
            return ChangeResult<TaskItem>.Fail(errors);
        }

        var task = new TaskItem();
        var custom = await customFields.ValidateAsync(TasksModule.Records.Task, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), task.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<TaskItem>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        task.CustomValues = custom.Json;
        Apply(task, input);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TaskItem.Add(task);
        await db.SaveChangesAsync(ct);
        db.Publish(TasksModule.Events.TaskCreated, 1, Payload(task));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<TaskItem>.Ok(task);
    }

    public async Task<ChangeResult<TaskItem>> UpdateAsync(long id, TaskInput input, CancellationToken ct = default)
    {
        var task = await db.TaskItem.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (task is null)
        {
            return ChangeResult<TaskItem>.Fail(string.Empty, "Die Aufgabe gibt es nicht (mehr).");
        }

        var errors = await ValidateAsync(input, ct);
        if (errors.Count > 0)
        {
            return ChangeResult<TaskItem>.Fail(errors);
        }

        var wasDone = task.Status == TaskStatus.Done;
        var custom = await customFields.ValidateAsync(TasksModule.Records.Task, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), task.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<TaskItem>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        task.CustomValues = custom.Json;
        Apply(task, input);
        db.Publish(!wasDone && task.Status == TaskStatus.Done ? TasksModule.Events.TaskCompleted : TasksModule.Events.TaskUpdated, 1, Payload(task));
        await db.SaveChangesAsync(ct);
        return ChangeResult<TaskItem>.Ok(task);
    }

    /// <summary>Done or open again with one click (the list, the details, the API).</summary>
    public async Task<TaskItem?> SetDoneAsync(long id, bool done, CancellationToken ct = default)
    {
        var task = await db.TaskItem.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (task is null)
        {
            return null;
        }

        var target = done ? TaskStatus.Done : TaskStatus.Open;
        if (task.Status != target)
        {
            task.Status = target;
            task.CompletedDate = done ? clock.GetUtcNow().UtcDateTime : null;
            task.CancelReason = null;
            db.Publish(done ? TasksModule.Events.TaskCompleted : TasksModule.Events.TaskUpdated, 1, Payload(task));
            await db.SaveChangesAsync(ct);
        }

        return task;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var task = await db.TaskItem.Include(t => t.Comments).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (task is null)
        {
            return false;
        }

        db.TaskComment.RemoveRange(task.Comments);
        db.TaskItem.Remove(task);
        db.Publish(TasksModule.Events.TaskDeleted, 1, Payload(task));
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ChangeResult<TaskComment>> AddCommentAsync(long taskId, string? text, CancellationToken ct = default)
    {
        if (!await db.TaskItem.AnyAsync(t => t.Id == taskId, ct))
        {
            return ChangeResult<TaskComment>.Fail(string.Empty, "Die Aufgabe gibt es nicht (mehr).");
        }

        var clean = text?.Trim() ?? string.Empty;
        if (clean.Length == 0 || clean.Length > 4000)
        {
            return ChangeResult<TaskComment>.Fail("Text", "Bitte schreib einen Kommentar (höchstens 4000 Zeichen).");
        }

        var comment = new TaskComment { TaskItemId = taskId, Text = clean };
        db.TaskComment.Add(comment);
        await db.SaveChangesAsync(ct);
        return ChangeResult<TaskComment>.Ok(comment);
    }

    // ------------------------------------------------------------------------------------------------ rules

    public Task<List<TaskRule>> RulesAsync(CancellationToken ct = default) => db.TaskRule.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);

    public Task<TaskRule?> FindRuleAsync(long id, CancellationToken ct = default) => db.TaskRule.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<ChangeResult<TaskRule>> SaveRuleAsync(long? id, RuleInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100)
        {
            errors[nameof(RuleInput.Name)] = "Bitte gib der Regel einen Namen (höchstens 100 Zeichen).";
        }

        if (EventTypes.All(e => e.Type != input.EventType))
        {
            errors[nameof(RuleInput.EventType)] = "Bitte wähle ein Ereignis.";
        }

        if (string.IsNullOrWhiteSpace(input.TitleTemplate) || input.TitleTemplate.Trim().Length > 200)
        {
            errors[nameof(RuleInput.TitleTemplate)] = "Bitte gib den Titel der Aufgabe an (höchstens 200 Zeichen).";
        }

        if (input.DueInDays is < 0 or > 365)
        {
            errors[nameof(RuleInput.DueInDays)] = "Zwischen 0 und 365 Tagen.";
        }

        if (input.AssigneeUserId is { } assignee && !await IsMemberAsync(assignee, ct))
        {
            errors[nameof(RuleInput.AssigneeUserId)] = "Diese Person arbeitet nicht in diesem Mandanten.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<TaskRule>.Fail(errors);
        }

        var rule = id is { } existing ? await db.TaskRule.FirstOrDefaultAsync(r => r.Id == existing, ct) : new TaskRule();
        if (rule is null)
        {
            return ChangeResult<TaskRule>.Fail(string.Empty, "Die Regel gibt es nicht (mehr).");
        }

        rule.Name = input.Name.Trim();
        rule.IsActive = input.IsActive;
        rule.EventType = input.EventType;
        rule.TitleTemplate = input.TitleTemplate.Trim();
        rule.DescriptionTemplate = string.IsNullOrWhiteSpace(input.DescriptionTemplate) ? null : input.DescriptionTemplate.Trim();
        rule.Priority = input.Priority;
        rule.AssigneeUserId = input.AssigneeUserId;
        rule.DueInDays = input.DueInDays;
        if (id is null)
        {
            db.TaskRule.Add(rule);
        }

        await db.SaveChangesAsync(ct);
        return ChangeResult<TaskRule>.Ok(rule);
    }

    public async Task<bool> DeleteRuleAsync(long id, CancellationToken ct = default)
    {
        var rule = await db.TaskRule.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
        {
            return false;
        }

        db.TaskRule.Remove(rule);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ helpers

    public static TaskEventPayload Payload(TaskItem t)
        => new(t.Id, t.Title, t.Status.ToString(), t.Priority.ToString(), t.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), t.AssigneeUserId,
            t.ReferenceType, t.ReferenceId, t.RuleId);

    /// <summary>Overdue: not finished and due before today.</summary>
    public static bool IsOverdue(TaskItem t, DateOnly today) => t.DueDate is { } due && due < today && !IsFinished(t.Status);

    public static bool IsFinished(TaskStatus status) => status is TaskStatus.Done or TaskStatus.Cancelled;

    private async Task<bool> IsMemberAsync(long userId, CancellationToken ct) => (await users.MembersAsync(ct)).Any(m => m.Id == userId);

    private void Apply(TaskItem task, TaskInput input)
    {
        var wasDone = task.Status == TaskStatus.Done;
        task.Title = input.Title.Trim();
        task.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        task.Status = input.Status;
        task.Priority = input.Priority;
        task.DueDate = input.DueDate;
        task.AssigneeUserId = input.AssigneeUserId;
        task.ReferenceType = string.IsNullOrWhiteSpace(input.ReferenceType) ? null : input.ReferenceType.Trim();
        task.ReferenceId = task.ReferenceType is null ? null : input.ReferenceId;
        task.ReferenceLabel = task.ReferenceType is null || string.IsNullOrWhiteSpace(input.ReferenceLabel) ? null : input.ReferenceLabel.Trim()[..Math.Min(200, input.ReferenceLabel.Trim().Length)];

        // Dependent field: a reason only while cancelled; the completion date follows the status.
        task.CancelReason = input.Status == TaskStatus.Cancelled ? input.CancelReason?.Trim() : null;
        task.CompletedDate = input.Status == TaskStatus.Done ? (wasDone ? task.CompletedDate : clock.GetUtcNow().UtcDateTime) : null;
        task.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
    }
}

/// <summary>
/// The kinds of record a task can be about (<c>crm.customer</c>): their pages come from the modules themselves (<see cref="IRecordLinks"/>); an unknown
/// kind, or one of a module that is off, is shown as text without a link.
/// </summary>
public static class References
{
    public static bool IsValidType(string type) => type.Length <= 100 && type.Count(c => c == '.') == 1 && type.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-');

    /// <summary>How a reference is called: "Kunde: Werft Kranich".</summary>
    public static string Describe(IRecordLinks links, string? type, long? id, string? label)
        => $"{links.Find(type)?.Label ?? type}: {label ?? id?.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The record an event is about: <c>crm.customer.created</c> with <c>{ "id": 42 }</c> is the customer 42.</summary>
    public static string? TypeOfEvent(string eventType)
    {
        var last = eventType.LastIndexOf('.');
        return last > 0 && IsValidType(eventType[..last]) ? eventType[..last] : null;
    }
}

/// <summary>The German words for the enums of the module.</summary>
public static class Labels
{
    public static string Of(TaskStatus status) => status switch
    {
        TaskStatus.Open => "Offen",
        TaskStatus.InProgress => "In Arbeit",
        TaskStatus.Waiting => "Wartet",
        TaskStatus.Done => "Erledigt",
        _ => "Abgebrochen",
    };

    public static string Tone(TaskStatus status) => status switch
    {
        TaskStatus.Open => "info",
        TaskStatus.InProgress => "accent",
        TaskStatus.Waiting => "warn",
        TaskStatus.Done => "ok",
        _ => "plain",
    };

    public static string Of(TaskPriority priority) => priority switch
    {
        TaskPriority.Low => "Niedrig",
        TaskPriority.Normal => "Normal",
        TaskPriority.High => "Hoch",
        _ => "Dringend",
    };

    public static string Tone(TaskPriority priority) => priority switch
    {
        TaskPriority.High => "warn",
        TaskPriority.Urgent => "error",
        _ => "plain",
    };
}
