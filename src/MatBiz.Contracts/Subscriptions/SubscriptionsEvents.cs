namespace MatBiz.Contracts.Subscriptions;

/// <summary>The events of the module subscriptions, all of version 1.</summary>
public static class SubscriptionsEvents
{
    /// <summary>A subscription was made (<see cref="SubscriptionEvent"/>).</summary>
    public const string Created = "subscriptions.subscription.created";

    /// <summary>A subscription was changed, started or paused (<see cref="SubscriptionEvent"/>).</summary>
    public const string Updated = "subscriptions.subscription.updated";

    /// <summary>A subscription is over (<see cref="SubscriptionEvent"/>).</summary>
    public const string Ended = "subscriptions.subscription.ended";

    /// <summary>A subscription runs in a few days, once per date (<see cref="SubscriptionNoticeEvent"/>).</summary>
    public const string Upcoming = "subscriptions.subscription.upcoming";

    /// <summary>A contract ends in a few days, once per end (<see cref="SubscriptionNoticeEvent"/>).</summary>
    public const string Expiring = "subscriptions.subscription.expiring";

    /// <summary>The invoice of a date was made (<see cref="SubscriptionRunEvent"/>).</summary>
    public const string RunCreated = "subscriptions.run.created";

    /// <summary>The invoice of a date could not be made, or not be sent (<see cref="SubscriptionRunEvent"/>).</summary>
    public const string RunFailed = "subscriptions.run.failed";
}

/// <summary>The names other modules and clients use.</summary>
public static class SubscriptionsNames
{
    /// <summary>The kind of record of a subscription.</summary>
    public const string SubscriptionRecord = "subscriptions.subscription";

    /// <summary>The kind of record of a run; its page is the subscription.</summary>
    public const string RunRecord = "subscriptions.run";
}

/// <summary>A subscription as it is after what happened.</summary>
public sealed record SubscriptionEvent
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public Guid ContactId { get; init; }

    public SubscriptionStatus Status { get; init; }

    public DateOnly? NextRunDate { get; init; }

    public DateOnly? EndDate { get; init; }
}

/// <summary>Something comes: a date of a subscription, or the end of its contract.</summary>
/// <param name="Id">The subscription.</param>
/// <param name="Name">Its name with the day, as a notification shows it.</param>
/// <param name="Date">The day.</param>
/// <param name="Days">In how many days it is.</param>
public sealed record SubscriptionNoticeEvent(Guid Id, string Name, DateOnly Date, int Days);

/// <summary>A run.</summary>
public sealed record SubscriptionRunEvent
{
    /// <summary>The run.</summary>
    public required Guid Id { get; init; }

    public required Guid SubscriptionId { get; init; }

    /// <summary>The name of the subscription; of a failure with the reason, as a notification shows it.</summary>
    public required string Name { get; init; }

    public DateOnly ScheduledDate { get; init; }

    /// <summary>The invoice; null when there is none.</summary>
    public Guid? DocumentId { get; init; }

    /// <summary>Its number; null for a draft.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Why there is no invoice, or no mail.</summary>
    public string? Error { get; init; }

    /// <summary>Whether it is tried again by itself; else it waits for a person.</summary>
    public bool Retries { get; init; }
}
