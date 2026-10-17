using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatBiz.Sdk.Events;

/// <summary>
/// An event as it is stored, handed to the handlers and sent to webhooks: the same JSON everywhere. <see cref="Type"/> and <see cref="Version"/> are the
/// contract (<c>crm.customer.created</c>, 1); a payload that changes incompatibly gets a new version, the old one is still published until no one needs it.
/// </summary>
public sealed record EventEnvelope(
    Guid Id,
    string Type,
    int Version,
    DateTime OccurredUtc,
    long? TenantId,
    long? UserId,
    string Source,
    string? CorrelationId,
    JsonElement Data)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };

    public T DataAs<T>() => Data.Deserialize<T>(Json) ?? throw new JsonException($"The payload of {Type} is empty.");

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>Receives events after they were stored (at least once: a handler must tolerate the same event twice; <see cref="EventEnvelope.Id"/> tells).</summary>
public interface IEventHandler
{
    Task HandleAsync(EventEnvelope envelope, CancellationToken ct);
}

/// <summary>
/// Publishes an event outside a module database (the platform keeps it in its own outbox). A module that changes its own data publishes through
/// <see cref="Data.ModuleDbContext.Publish"/> instead: then the event is stored in the same transaction as the change.
/// </summary>
public interface IEventPublisher
{
    Task PublishAsync(string type, int version, object payload, CancellationToken ct = default);
}
