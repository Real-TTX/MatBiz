using System.Reflection;
using System.Text.Json;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Events;

/// <summary>
/// The event catalogue as a contract (port of generation 2): every type with its version, module and the fields of its payload. The
/// administration shows it, receivers of webhooks build on it, and a contract test keeps it backward compatible
/// (<c>tests/contracts/events.json</c>).
/// </summary>
public static class EventCatalog
{
    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>The contracts of <paramref name="events"/>, by type.</summary>
    public static IReadOnlyList<EventContractDto> Describe(IEnumerable<EventDefinition> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        return [.. events
            .OrderBy(e => e.Type, StringComparer.Ordinal)
            .ThenBy(e => e.Version)
            .Select(e => new EventContractDto(e.Type, e.Version, e.ModuleId, e.DescriptionKey, Fields(e.PayloadType)))];
    }

    /// <summary>The fields of a payload: its public properties with their JSON name (camel case), their type and whether they may be null.</summary>
    public static IReadOnlyList<EventFieldDto> Fields(Type payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return [.. payload.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Select(p => new EventFieldDto(JsonNamingPolicy.CamelCase.ConvertName(p.Name), TypeName(p.PropertyType), IsNullable(p)))];
    }

    /// <summary>A sample payload of <paramref name="contract"/>: every field with a value of its type, for the documentation of a receiver.</summary>
    public static string Sample(EventContractDto contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var sample = contract.Fields.ToDictionary(f => f.Name, f => (object?)(f.Type switch
        {
            "integer" => 42,
            "number" => 12.5,
            "boolean" => true,
            "date-time" => "2026-10-17T09:30:00Z",
            "array" => Array.Empty<object>(),
            "object" => new Dictionary<string, object>(),
            _ => "text",
        }));
        return JsonSerializer.Serialize(sample, SampleJson);
    }

    private static readonly JsonSerializerOptions SampleJson = new() { WriteIndented = true };

    private static bool IsNullable(PropertyInfo property) =>
        Nullable.GetUnderlyingType(property.PropertyType) is not null
        || (!property.PropertyType.IsValueType && Nullability.Create(property).ReadState == NullabilityState.Nullable);

    private static string TypeName(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string) || type.IsEnum || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(TimeOnly))
        {
            return "string";
        }

        if (type == typeof(int) || type == typeof(long) || type == typeof(short))
        {
            return "integer";
        }

        if (type == typeof(decimal) || type == typeof(double) || type == typeof(float))
        {
            return "number";
        }

        if (type == typeof(bool))
        {
            return "boolean";
        }

        if (type == typeof(DateTime) || type == typeof(DateTimeOffset))
        {
            return "date-time";
        }

        return typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && !IsDictionary(type) ? "array" : "object";
    }

    /// <summary>A dictionary is an object in JSON, though it can be walked through like a list.</summary>
    private static bool IsDictionary(Type type) =>
        typeof(System.Collections.IDictionary).IsAssignableFrom(type)
        || type.GetInterfaces().Append(type).Any(i => i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) || i.GetGenericTypeDefinition() == typeof(IDictionary<,>)));
}

/// <summary>
/// The events of the modules that are on in the actor's company, with their fields and a sample (for notifications K-17 and automation
/// E-14, and the page "Events").
/// </summary>
public interface IEventCatalog
{
    /// <summary>The events of the kernel and of the modules that are on, by type.</summary>
    IReadOnlyList<EventDefinition> Events { get; }

    /// <summary>The contracts of <see cref="Events"/>.</summary>
    IReadOnlyList<EventContractDto> Describe();

    /// <summary>A sample payload of <paramref name="type"/> (the newest version); null for a type that is not in <see cref="Events"/>.</summary>
    string? Sample(string type);

    /// <summary>
    /// Whether the one who acts may read the events of <paramref name="type"/>: its module is on and the person may read it (as for
    /// notifications, K-17: an administrator, a module without rights, or one of its rights), and has the right that guards its data
    /// (<see cref="RightOf"/>). False for a type that is not in <see cref="Events"/>.
    /// </summary>
    bool MayRead(string type);

    /// <summary>
    /// The right that guards the data of the events of <paramref name="type"/>: the one its module names, else the right of the kind of record
    /// it is about (its type without the last part, K-13), else a right of a kind of record of its module; null when there is none (every member of the company).
    /// </summary>
    string? RightOf(string type);
}

/// <summary><see cref="IEventCatalog"/> from <see cref="IEventTopology"/>, the register and the actor's company.</summary>
internal sealed class ModuleEventCatalog(IEventTopology topology, IBizHost host, IModules modules) : IEventCatalog
{
    public IReadOnlyList<EventDefinition> Events =>
    [
        .. topology.Events
            .Where(e => topology.IsEnabled(e.ModuleId, host.Actor.CompanyId))
            .OrderBy(e => e.Type, StringComparer.Ordinal)
            .ThenBy(e => e.Version),
    ];

    public IReadOnlyList<EventContractDto> Describe() => EventCatalog.Describe(Events);

    public string? Sample(string type) =>
        Describe().Where(c => string.Equals(c.Type, type, StringComparison.Ordinal)).MaxBy(c => c.Version) is { } contract
            ? EventCatalog.Sample(contract)
            : null;

    public bool MayRead(string type)
    {
        var actor = host.Actor;
        var definition = Events.FirstOrDefault(e => string.Equals(e.Type, type, StringComparison.Ordinal));
        if (definition is null)
        {
            return false;
        }

        return Notifications.NotificationRules.MayRead(definition.ModuleId, actor.Rights, actor.IsAdmin, modules.RightsOf(actor.CompanyId))
               && (RightOf(type) is not { } right || actor.Has(right));
    }

    public string? RightOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var definition = topology.Events.FirstOrDefault(e => string.Equals(e.Type, type, StringComparison.Ordinal));
        if (definition?.Right is { } own)
        {
            return own;
        }

        var module = definition?.ModuleId;
        var kinds = modules.Contributions<RecordTypeDefinition>(host.Actor.CompanyId);
        var dot = type.LastIndexOf('.');
        var kind = dot > 0 ? kinds.FirstOrDefault(k => string.Equals(k.Type, type[..dot], StringComparison.Ordinal)) : null;
        if (kind is not null)
        {
            return kind.Right;
        }

        // a kind the module does not declare (contacts.note): the right of one of its kinds
        return module is null ? null : kinds.Where(k => k.ModuleId == module).Select(k => k.Right).FirstOrDefault(r => r is not null);
    }
}
