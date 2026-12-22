using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Notifications;

/// <summary>Why a person was told (K-17).</summary>
public static class NotificationReasons
{
    /// <summary>The person subscribed to the kind of event.</summary>
    public const string Subscription = "subscription";

    /// <summary>A point of "Zu erledigen" was given to the person.</summary>
    public const string Assigned = "assigned";
}

/// <summary>Which notifications of the one who acts: all or only the unread ones, one page.</summary>
/// <param name="UnreadOnly">Only those not read yet.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record NotificationQuery(bool UnreadOnly = false, int Page = 1, int PageSize = 50);

/// <summary>
/// A notification of the one who acts: what happened (in the person's language) and the record it is about. The address of the record is
/// resolved where it is shown (K-13's links), not stored.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Title">What happened, in the language of the one who asks.</param>
/// <param name="Body">The second line: the name, title or number of the record; null for none.</param>
/// <param name="Reason"><see cref="NotificationReasons.Subscription"/> or <see cref="NotificationReasons.Assigned"/>.</param>
/// <param name="EventType">The type of the event it came from.</param>
/// <param name="Module">The module of that event (<c>kernel</c> for the kernel).</param>
/// <param name="Record">The record it is about; null for none.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="IsRead">Whether it was read.</param>
/// <param name="CreatedUtc">When it was made.</param>
/// <param name="ReadUtc">When it was read; null while it is unread.</param>
public sealed record NotificationDto(
    Guid Id,
    string Title,
    string? Body,
    string Reason,
    string EventType,
    string Module,
    RecordRef? Record,
    string Icon,
    bool IsRead,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? ReadUtc);

/// <summary>A kind of event the one who acts may subscribe to, with its module.</summary>
/// <param name="Type">The type (<c>contacts.contact.created</c>).</param>
/// <param name="Description">What it means, in the language of the one who asks.</param>
/// <param name="Module">The module that publishes it (<c>kernel</c> for the kernel).</param>
/// <param name="ModuleName">The name of that module.</param>
/// <param name="Subscribed">Whether the person subscribed to it.</param>
public sealed record SubscribableEventDto(string Type, string Description, string Module, string ModuleName, bool Subscribed);

/// <summary>The kinds of event a person wants to be told about from now on (the list replaces the one before).</summary>
/// <param name="Types">The types; unknown ones and those the person may not subscribe to are left out.</param>
public sealed record SubscriptionsInput(IReadOnlyList<string>? Types);
