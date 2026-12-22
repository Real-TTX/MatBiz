using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace MatBiz.Contracts.Events;

/// <summary>
/// An event as it is stored, handed to the handlers and sent to webhooks: the same JSON everywhere (<see cref="ToJson"/>, written with
/// <see cref="BizJson.Options"/>). <see cref="Type"/> and <see cref="Version"/> are the contract (<c>contacts.contact.created</c>, 1); a handler
/// reads the payload with <see cref="DataAs{T}"/>.
/// </summary>
/// <param name="Id">The id of the event (a handler that runs twice recognizes it).</param>
/// <param name="Type">The type.</param>
/// <param name="Version">The version of the payload.</param>
/// <param name="OccurredUtc">When it happened.</param>
/// <param name="CompanyId">The company (its id outside the database); null for the installation.</param>
/// <param name="PersonId">The person who acted (the id outside the database); null for the system.</param>
/// <param name="Source">The module (or <c>kernel</c>) that published it.</param>
/// <param name="CorrelationId">The id that ties it to the call it came from.</param>
/// <param name="Data">The payload.</param>
public sealed record EventEnvelope(
    Guid Id,
    string Type,
    int Version,
    DateTime OccurredUtc,
    Guid? CompanyId,
    Guid? PersonId,
    string Source,
    string? CorrelationId,
    JsonElement Data)
{
    /// <summary>The payload as <typeparamref name="T"/> (read with <see cref="BizJson.Options"/>).</summary>
    /// <exception cref="JsonException">The payload does not fit <typeparamref name="T"/>.</exception>
    [RequiresUnreferencedCode(BizJsonReflection.Reason)]
    public T DataAs<T>() =>
        Data.ValueKind is JsonValueKind.Undefined
            ? throw new JsonException($"The event {Type} has no payload.")
            : Data.Deserialize<T>(BizJson.Options) ?? throw new JsonException($"The payload of {Type} is null.");

    /// <summary>The envelope as JSON, as a webhook gets it: <c>id</c>, <c>type</c>, <c>version</c>, <c>occurredUtc</c>, <c>companyId</c> … <c>data</c>.</summary>
    [RequiresUnreferencedCode(BizJsonReflection.Reason)]
    public string ToJson() => JsonSerializer.Serialize(this, BizJson.Options);

    /// <summary>Reads an envelope written by <see cref="ToJson"/>.</summary>
    /// <exception cref="JsonException">It is no envelope.</exception>
    [RequiresUnreferencedCode(BizJsonReflection.Reason)]
    public static EventEnvelope FromJson(string json) =>
        JsonSerializer.Deserialize<EventEnvelope>(json, BizJson.Options) ?? throw new JsonException("The JSON is no event.");
}
