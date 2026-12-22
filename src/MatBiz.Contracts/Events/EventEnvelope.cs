using System.Text.Json;

namespace MatBiz.Contracts.Events;

/// <summary>
/// An event as it is stored, handed to the handlers and sent to webhooks: the same JSON everywhere. <see cref="Type"/> and
/// <see cref="Version"/> are the contract (<c>contacts.contact.created</c>, 1). The type is laid out by K-05 (the manifest's handlers take it);
/// its behaviour (reading the payload, writing the JSON) comes with K-07.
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
    JsonElement Data);
