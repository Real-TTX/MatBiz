namespace MatBiz.Contracts.Events;

/// <summary>The events of the kernel's webhooks (K-07).</summary>
public static class WebhookEvents
{
    /// <summary>A test sent to one webhook only ("Send test"; payload <see cref="WebhookTestEvent"/>).</summary>
    public const string Test = "kernel.webhook.test";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="WebhookEvents.Test"/>.</summary>
/// <param name="Message">A fixed text that says it is a test.</param>
/// <param name="Webhook">The name of the webhook it was sent to.</param>
public sealed record WebhookTestEvent(string Message, string Webhook);

/// <summary>Where a delivery to a webhook stands.</summary>
public enum DeliveryState
{
    /// <summary>Waiting for its (next) attempt.</summary>
    Pending = 0,

    /// <summary>The receiver answered with 2xx.</summary>
    Delivered = 1,

    /// <summary>Given up: every attempt failed, or the webhook was deleted or switched off.</summary>
    Failed = 2,
}

/// <summary>The counters of the page "Events" of the actor's company.</summary>
/// <param name="Pending">Events that wait for their delivery to the handlers.</param>
/// <param name="GivenUp">Events given up after every attempt (still visible for 90 days).</param>
/// <param name="FailedDeliveries">Deliveries to webhooks that failed for good.</param>
public sealed record EventSummaryDto(int Pending, int GivenUp, int FailedDeliveries);

/// <summary>An event that was given up: no handler gets it any more until somebody delivers it again.</summary>
/// <param name="Source">The module of its outbox (or <c>kernel</c>).</param>
/// <param name="EventId">The id of the event.</param>
/// <param name="Type">The type.</param>
/// <param name="Version">The version of its payload.</param>
/// <param name="OccurredUtc">When it happened.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="LastError">The error of the last attempt.</param>
/// <param name="GivenUpUtc">When it was given up.</param>
public sealed record FailedEventDto(
    string Source,
    Guid EventId,
    string Type,
    int Version,
    DateTimeOffset OccurredUtc,
    int Attempts,
    string? LastError,
    DateTimeOffset? GivenUpUtc);

/// <summary>A webhook of the company. Its secret is never part of it (only of <see cref="WebhookSecretDto"/>, right after it was made).</summary>
/// <param name="Id">The id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Url">The address the events are posted to.</param>
/// <param name="EventTypes">The types it gets; empty for every type (also future ones).</param>
/// <param name="IsActive">Whether it gets events.</param>
/// <param name="LastDeliveryUtc">When it was last tried.</param>
/// <param name="LastStatusCode">The HTTP status of the last answer.</param>
/// <param name="FailedInRow">Failed attempts since the last success.</param>
/// <param name="Revision">The revision (for a change).</param>
public sealed record WebhookDto(
    Guid Id,
    string Name,
    string Url,
    IReadOnlyList<string> EventTypes,
    bool IsActive,
    DateTimeOffset? LastDeliveryUtc,
    int? LastStatusCode,
    int FailedInRow,
    long Revision);

/// <summary>What a webhook is to be: new without <see cref="Id"/>.</summary>
/// <param name="Id">The webhook to change; null for a new one.</param>
/// <param name="Name">Its name (required, at most 100 characters).</param>
/// <param name="Url">An absolute <c>http</c> or <c>https</c> address.</param>
/// <param name="EventTypes">The types it gets (each one known to the catalogue); null or empty for every type.</param>
/// <param name="IsActive">Whether it gets events.</param>
/// <param name="Revision">The revision the caller saw; null checks nothing.</param>
public sealed record WebhookInput(Guid? Id, string? Name, string? Url, IReadOnlyList<string>? EventTypes, bool IsActive = true, long? Revision = null);

/// <summary>A webhook and its secret, shown this one time only: after it was created or its secret renewed.</summary>
/// <param name="Webhook">The webhook.</param>
/// <param name="Secret">The secret (<c>whsec_…</c>) the receiver checks the signature with.</param>
public sealed record WebhookSecretDto(WebhookDto Webhook, string Secret);

/// <summary>The result of saving a webhook: the secret only when it was created.</summary>
/// <param name="Webhook">The webhook.</param>
/// <param name="Secret">The new secret, only for a new webhook; else null.</param>
public sealed record WebhookSavedDto(WebhookDto Webhook, string? Secret);

/// <summary>One event for one webhook.</summary>
/// <param name="EventId">The event (the header <c>X-MatBiz-Delivery</c>).</param>
/// <param name="EventType">Its type.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="NextAttemptUtc">When it is tried next (while pending).</param>
/// <param name="DeliveredUtc">When the receiver took it.</param>
/// <param name="LastStatusCode">The HTTP status of the last answer.</param>
/// <param name="LastError">What went wrong last.</param>
/// <param name="CreatedUtc">When it was queued.</param>
public sealed record WebhookDeliveryDto(
    Guid EventId,
    string EventType,
    DeliveryState State,
    int Attempts,
    DateTimeOffset? NextAttemptUtc,
    DateTimeOffset? DeliveredUtc,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset CreatedUtc);

/// <summary>A field of an event's payload as the contract describes it.</summary>
/// <param name="Name">Its JSON name (camel case).</param>
/// <param name="Type"><c>string</c>, <c>integer</c>, <c>number</c>, <c>boolean</c>, <c>date-time</c>, <c>array</c> or <c>object</c>.</param>
/// <param name="Nullable">Whether it may be null.</param>
public sealed record EventFieldDto(string Name, string Type, bool Nullable);

/// <summary>A type of event with the fields of its payload: the catalogue and its contract (<c>tests/contracts/events.json</c>).</summary>
/// <param name="Type">The type.</param>
/// <param name="Version">The version of the payload.</param>
/// <param name="ModuleId">The module that publishes it (<c>kernel</c> for the kernel).</param>
/// <param name="DescriptionKey">The text key of its description.</param>
/// <param name="Fields">The fields of the payload.</param>
public sealed record EventContractDto(string Type, int Version, string ModuleId, string DescriptionKey, IReadOnlyList<EventFieldDto> Fields);
