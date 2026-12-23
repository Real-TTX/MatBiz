using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Automation.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Automation;
using MatBiz.Kernel.Security;

namespace MatBiz.Automation.Business;

/// <summary>How a rule keeps its conditions, actions and secrets as JSON, and the keys its runs hand on.</summary>
internal static class RuleData
{
    /// <summary>The prefix of the correlation of a run: the events a run sets off carry it, and no rule reacts to them.</summary>
    public const string CorrelationPrefix = "automation:";

    /// <summary>The conditions of <paramref name="rule"/>.</summary>
    public static List<ConditionDto> Conditions(Rule rule) => [.. (Read<List<ConditionDto?>>(rule.Conditions) ?? []).OfType<ConditionDto>()];

    /// <summary>The actions of <paramref name="rule"/>, in order.</summary>
    public static List<ActionDto> Actions(Rule rule) => Actions(rule.Actions);

    /// <summary>The actions of a list in JSON (a rule's, or the snapshot of a run), in order; null entries left out.</summary>
    public static List<ActionDto> Actions(string? json) =>
        [.. (Read<List<ActionDto?>>(json) ?? []).OfType<ActionDto>().Select(a => a with { Parameters = a.Parameters ?? new Dictionary<string, string>() })];

    /// <summary>The secrets of <paramref name="rule"/> by the key of their action; empty when it has none (or they cannot be read any more).</summary>
    public static Dictionary<string, string> Secrets(Rule rule, ISecretProtector protector) => Secrets(rule.SecretsProtected, protector);

    /// <summary>Secrets kept protected (a rule's, or the snapshot of a run) by the key of their action; empty for none.</summary>
    public static Dictionary<string, string> Secrets(string? protectedJson, ISecretProtector protector) =>
        Read<Dictionary<string, string>>(protector.Unprotect(protectedJson)) ?? [];

    /// <summary>Stores <paramref name="conditions"/>, <paramref name="actions"/> and <paramref name="secrets"/> in <paramref name="rule"/>.</summary>
    public static void Write(Rule rule, IReadOnlyList<ConditionDto> conditions, IReadOnlyList<ActionDto> actions, IReadOnlyDictionary<string, string> secrets, ISecretProtector protector)
    {
        rule.Conditions = JsonSerializer.Serialize(conditions, BizJson.Options);
        rule.Actions = JsonSerializer.Serialize(actions, BizJson.Options);
        rule.SecretsProtected = secrets.Count == 0 ? string.Empty : protector.Protect(JsonSerializer.Serialize(secrets, BizJson.Options));
    }

    /// <summary>The conditions as the domain checks them.</summary>
    public static IReadOnlyList<RuleCondition> ToDomain(IEnumerable<ConditionDto> conditions) =>
        [.. conditions.Select(c => new RuleCondition(c.Field, c.Operator, c.Value))];

    /// <summary>A new key of an action: eight hex digits.</summary>
    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>The key of a step: rule, event and place; the same for every attempt.</summary>
    public static string StepKey(Guid rule, Guid eventId, int position) => $"{StepKeyPrefix(rule)}{eventId:N}:{position}";

    /// <summary>The start of the keys of every step of <paramref name="rule"/> (its calls in the kernel's queue of webhooks).</summary>
    public static string StepKeyPrefix(Guid rule) => $"automation.rule:{rule:N}:";

    /// <summary>Rule, event and place of a key of <see cref="StepKey"/>; false for another key.</summary>
    public static bool TryParseStepKey(string? key, out Guid rule, out Guid eventId, out int position)
    {
        rule = eventId = Guid.Empty;
        position = 0;
        var parts = key?.Split(':') ?? [];
        return parts.Length == 4 && parts[0] == "automation.rule"
            && Guid.TryParseExact(parts[1], "N", out rule) && Guid.TryParseExact(parts[2], "N", out eventId)
            && int.TryParse(parts[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out position) && position > 0;
    }

    /// <summary>
    /// The key of a point a rule raises with a key of its own (<c>todo</c>) and closes (<c>todo.close</c>): always the automation's, whatever the
    /// template renders to, so a rule never closes a point of another module.
    /// </summary>
    public static string TodoKey(string rendered) => Cut("automation.key:" + rendered, 200)!;

    /// <summary>
    /// Whether a rule may wait for events of <paramref name="type"/>: not for those of the points of "Zu erledigen" (<c>kernel.todo.*</c>), whose
    /// titles only the people of each point may see (E-14-security-4).
    /// </summary>
    public static bool IsTrigger(string? type) => type is not null && !type.StartsWith("kernel.todo.", StringComparison.Ordinal);

    /// <summary>The key of the advisory lock of a rule and an event: two deliveries of the same event wait for each other.</summary>
    public static long LockKey(long ruleId, Guid eventId)
    {
        Span<byte> bytes = stackalloc byte[16];
        eventId.TryWriteBytes(bytes);
        return BinaryPrimitives.ReadInt64LittleEndian(bytes) ^ BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]) ^ unchecked(ruleId * (long)0x9E3779B97F4A7C15);
    }

    /// <summary>
    /// The record an event is about: its type is the event's without the last part (<c>contacts.contact.created</c> → <c>contacts.contact</c>),
    /// its id the field <c>id</c> or <c>appId</c> of the payload; null when the payload names none.
    /// </summary>
    public static RecordRef? RecordOf(EventEnvelope envelope)
    {
        var dot = envelope.Type.LastIndexOf('.');
        if (dot <= 0 || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in new[] { "id", "appId" })
        {
            if (envelope.Data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) && id != Guid.Empty)
            {
                return new RecordRef(envelope.Type[..dot], id);
            }
        }

        return null;
    }

    /// <summary>A text cut to <paramref name="length"/>.</summary>
    public static string? Cut(string? text, int length) => text is null || text.Length <= length ? text : text[..length];

    /// <summary>The UTC time of the database as an offset.</summary>
    public static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static T? Read<T>(string? json)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, BizJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
