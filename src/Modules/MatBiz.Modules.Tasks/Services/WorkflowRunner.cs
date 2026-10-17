using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Tasks.Services;

/// <summary>
/// The workflow: receives every event of every module and makes a task for each active rule of the tenant that listens to its type. The title and
/// the description are templates with the fields of the event (<c>{name}</c>, <c>{number}</c> …); the task refers to the record the event is about.
/// An event is turned into a task once per rule, however often it is delivered; the events of this module set off nothing (no loops).
/// </summary>
public sealed partial class WorkflowRunner(TasksDbContext db, IUserDirectory users, TimeProvider clock) : IEventHandler
{
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
    private static partial Regex Placeholder();

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.TenantId is null || envelope.Source == TasksModule.ModuleId || envelope.Type.StartsWith(TasksModule.ModuleId + ".", StringComparison.Ordinal))
        {
            return;
        }

        var rules = await db.TaskRule.Where(r => r.IsActive && r.EventType == envelope.Type).ToListAsync(ct);
        if (rules.Count == 0)
        {
            return;
        }

        var members = (await users.MembersAsync(ct)).Select(m => m.Id).ToHashSet();
        var fields = Fields(envelope);
        var referenceType = References.TypeOfEvent(envelope.Type);
        long? referenceId = envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.TryGetProperty("id", out var id) && id.TryGetInt64(out var value) ? value : null;
        var label = fields.GetValueOrDefault("name") ?? fields.GetValueOrDefault("title") ?? fields.GetValueOrDefault("number");
        var today = DateOnly.FromDateTime(Fmt.Local(envelope.OccurredUtc));

        foreach (var rule in rules)
        {
            // Deleted tasks count too: a repeated delivery must not bring back a task somebody deleted.
            var done = await db.TaskItem.IgnoreQueryFilters([ModuleDbContext.SoftDeleteFilter]).AnyAsync(t => t.RuleId == rule.Id && t.EventId == envelope.Id, ct);
            if (done)
            {
                continue;
            }

            var task = new TaskItem
            {
                Title = Cut(Render(rule.TitleTemplate, fields), 200),
                Description = rule.DescriptionTemplate is null ? null : Render(rule.DescriptionTemplate, fields),
                Priority = rule.Priority,
                AssigneeUserId = rule.AssigneeUserId is { } a && members.Contains(a) ? a : null,
                DueDate = rule.DueInDays is { } days ? today.AddDays(days) : null,
                ReferenceType = referenceId is null ? null : referenceType,
                ReferenceId = referenceType is null ? null : referenceId,
                ReferenceLabel = referenceType is null || referenceId is null || label is null ? null : Cut(label, 200),
                RuleId = rule.Id,
                EventId = envelope.Id,
            };
            if (string.IsNullOrWhiteSpace(task.Title))
            {
                task.Title = rule.Name;
            }

            rule.RunCount++;
            rule.LastRunDate = clock.GetUtcNow().UtcDateTime;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.TaskItem.Add(task);
            await db.SaveChangesAsync(ct);
            db.Publish(TasksModule.Events.TaskCreated, 1, TaskService.Payload(task));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    /// <summary>The text of a template with the fields of the event; an unknown field stays as it is, so a mistake in the rule is visible.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> fields)
        => Placeholder().Replace(template, m => fields.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value).Trim();

    /// <summary>The simple fields of the payload (texts, numbers, yes/no) by name, and <c>type</c>.</summary>
    public static Dictionary<string, string> Fields(EventEnvelope envelope)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["type"] = envelope.Type };
        if (envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return fields;
        }

        foreach (var p in envelope.Data.EnumerateObject())
        {
            var text = p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.Number => p.Value.TryGetDecimal(out var d) ? d.ToString(Fmt.Culture) : p.Value.GetRawText(),
                JsonValueKind.True => "ja",
                JsonValueKind.False => "nein",
                _ => null,
            };
            if (text is not null)
            {
                fields[p.Name] = text;
            }
        }

        return fields;
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
