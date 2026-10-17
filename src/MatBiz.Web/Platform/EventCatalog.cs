using System.Reflection;
using System.Text.Json;
using MatBiz.Sdk.Modules;

namespace MatBiz.Web.Platform;

/// <summary>A field of an event payload as the contract describes it: its JSON name, its type and whether it may be null.</summary>
public sealed record EventField(string Name, string Type, bool Nullable);

/// <summary>An event type with the fields of its payload: the event catalogue of the administration and the contract test (tests/contracts/events.json).</summary>
public sealed record EventContract(string Type, int Version, string ModuleId, string Description, IReadOnlyList<EventField> Fields);

public static class EventCatalog
{
    private static readonly NullabilityInfoContext Nullability = new();

    public static IReadOnlyList<EventContract> Describe(IEnumerable<EventDefinition> events)
        => [.. events.OrderBy(e => e.Type, StringComparer.Ordinal).Select(e => new EventContract(e.Type, e.Version, e.ModuleId, e.Description, Fields(e.PayloadType)))];

    public static IReadOnlyList<EventField> Fields(Type payload)
        => [.. payload.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => new EventField(JsonNamingPolicy.CamelCase.ConvertName(p.Name), TypeName(p.PropertyType), IsNullable(p)))];

    /// <summary>A sample payload: the fields with a value of their type, for the documentation of a receiver.</summary>
    public static string Sample(EventContract contract)
    {
        var sample = contract.Fields.ToDictionary(f => f.Name, f => (object?)(f.Type switch
        {
            "integer" => 42,
            "number" => 12.5,
            "boolean" => true,
            "date-time" => "2026-10-17T09:30:00Z",
            "array" => Array.Empty<object>(),
            _ => "…",
        }));
        return JsonSerializer.Serialize(sample, new JsonSerializerOptions { WriteIndented = true });
    }

    private static bool IsNullable(PropertyInfo property)
        => Nullable.GetUnderlyingType(property.PropertyType) is not null
           || (!property.PropertyType.IsValueType && Nullability.Create(property).ReadState == NullabilityState.Nullable);

    private static string TypeName(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string) || type.IsEnum || type == typeof(Guid))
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

/// <summary>The events of the registry for the modules (<see cref="MatBiz.Sdk.Contracts.IEventCatalog"/>).</summary>
public sealed class RegistryEventCatalog(ModuleRegistry registry) : MatBiz.Sdk.Contracts.IEventCatalog
{
    public IReadOnlyList<EventDefinition> Events => [.. registry.Events];

    public string ModuleName(string moduleId) => registry.Find(moduleId)?.Module.Name ?? moduleId;
}
