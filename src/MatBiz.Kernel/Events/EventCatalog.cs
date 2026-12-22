using System.Reflection;
using System.Text.Json;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Hosting;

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

        return typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? "array" : "object";
    }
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
}

/// <summary><see cref="IEventCatalog"/> from <see cref="IEventTopology"/> and the actor's company.</summary>
internal sealed class ModuleEventCatalog(IEventTopology topology, IBizHost host) : IEventCatalog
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
}
