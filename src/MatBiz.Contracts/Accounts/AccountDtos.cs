using MatBiz.Contracts.Lists;

namespace MatBiz.Contracts.Accounts;

/// <summary>The role of an account in the installation: an administrator manages everything (accounts, companies), a user works in its companies.</summary>
public enum AccountRole
{
    /// <summary>Works in the companies it is a member of, with the rights its roles there give (K-04).</summary>
    User = 0,

    /// <summary>Manages the installation and works in every company with every right.</summary>
    Admin = 1,
}

/// <summary>The look of the pages a person chose.</summary>
public static class AccountThemes
{
    /// <summary>The system's light or dark.</summary>
    public const string System = "system";

    public const string Light = "light";

    public const string Dark = "dark";

    /// <summary>The three themes.</summary>
    public static IReadOnlyList<string> All { get; } = [System, Light, Dark];

    /// <summary>The theme of <paramref name="value"/>: one of <see cref="All"/>, else <see cref="System"/>.</summary>
    public static string Normalize(string? value) => value is Light or Dark ? value : System;
}

/// <summary>
/// A person as the rest of MatBiz sees it (K-03): the account behind every <c>PersonId</c>. Never a hash, a secret or a code.
/// </summary>
/// <param name="Id">The person's key (<c>BizActor.PersonId</c>, the columns <c>PersonId</c>, <c>CreateUserId</c> …).</param>
/// <param name="AppId">The id outside the database.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Email">The address it signs in with (lower case).</param>
/// <param name="IsActive">Whether it may sign in.</param>
/// <param name="IsAdmin">Whether it administers the installation.</param>
public sealed record PersonDto(long Id, Guid AppId, string Name, string Email, bool IsActive, bool IsAdmin);

/// <summary>A row of the list of accounts.</summary>
/// <param name="Id">The account (its <c>AppId</c>).</param>
/// <param name="PersonId">The person's key.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="Role">The role.</param>
/// <param name="IsActive">Whether it may sign in.</param>
/// <param name="HasSecondStep">Whether it signs in with a second step (TOTP).</param>
/// <param name="IsLocked">Whether wrong passwords locked it right now.</param>
/// <param name="LastSignInDate">The last sign-in (UTC); null for never.</param>
/// <param name="IsInvited">Whether it waits for its invitation: no password yet and an invitation that was not used (K-24).</param>
public sealed record AccountListItemDto(
    Guid Id,
    long PersonId,
    string Name,
    string Email,
    AccountRole Role,
    bool IsActive,
    bool HasSecondStep,
    bool IsLocked,
    DateTime? LastSignInDate,
    bool IsInvited = false);

/// <summary>An account as an administrator sees it.</summary>
public sealed record AccountDto
{
    /// <summary>The account (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The person's key.</summary>
    public required long PersonId { get; init; }

    public required string Name { get; init; }

    public required string Email { get; init; }

    public required AccountRole Role { get; init; }

    public bool IsActive { get; init; } = true;

    /// <summary>The language of the pages (<c>de</c>, <c>en</c>).</summary>
    public required string Language { get; init; }

    /// <summary>The IANA zone the person's "today" is computed in.</summary>
    public required string TimeZone { get; init; }

    /// <summary><see cref="AccountThemes"/>.</summary>
    public required string Theme { get; init; }

    /// <summary>Whether the account has a password of its own (an account of MatIdentity or of an invitation may have none).</summary>
    public bool HasPassword { get; init; }

    /// <summary>Whether it signs in with a second step.</summary>
    public bool HasSecondStep { get; init; }

    /// <summary>Whether it waits for its invitation: no password yet and an invitation that was not used (K-24).</summary>
    public bool IsInvited { get; init; }

    /// <summary>The wrong passwords in a row so far.</summary>
    public int FailedSignIns { get; init; }

    /// <summary>Until when it is locked (UTC); null when it is not.</summary>
    public DateTime? LockedUntil { get; init; }

    public DateTime? LastSignInDate { get; init; }

    /// <summary>The companies it is a member of (their ids).</summary>
    public IReadOnlyList<Guid> CompanyIds { get; init; } = [];

    /// <summary>The subject (<c>sub</c>) of MatIdentity the account is linked to (C-02); null when it is not linked.</summary>
    public string? IdentitySubject { get; init; }

    /// <summary>When the account was linked to MatIdentity (UTC); null when it is not linked.</summary>
    public DateTime? IdentityLinkedAt { get; init; }

    /// <summary>The revision (for <c>PUT</c>).</summary>
    public long Revision { get; init; }
}

/// <summary>What an administrator sets of an account. A password never comes this way (the API never takes one).</summary>
public sealed record AccountInput
{
    public string? Name { get; init; }

    public string? Email { get; init; }

    public AccountRole Role { get; init; } = AccountRole.User;

    public bool IsActive { get; init; } = true;

    /// <summary>The language; null keeps the one it has (<c>de</c> for a new one).</summary>
    public string? Language { get; init; }

    /// <summary>The time zone; null keeps the one it has (<c>Europe/Berlin</c> for a new one).</summary>
    public string? TimeZone { get; init; }

    /// <summary>
    /// A new account for an invitation (K-24): it is made only when invitations can go out (mail and the public address), else
    /// <c>invite_unavailable</c> at <c>Invite</c>. The invitation itself goes out with <c>IAccountInvitations.InviteAsync</c> once the companies
    /// are set (<c>POST accounts</c> of the API does both).
    /// </summary>
    public bool Invite { get; init; }
}

/// <summary>What a person sets of its own account (<c>/Account/Profile</c>, <c>PUT account</c>).</summary>
public sealed record ProfileInput
{
    public string? Name { get; init; }

    /// <summary><c>de</c> or <c>en</c>.</summary>
    public string? Language { get; init; }

    /// <summary>An IANA zone (<c>Europe/Berlin</c>).</summary>
    public string? TimeZone { get; init; }

    /// <summary><see cref="AccountThemes"/>; null keeps the one it has.</summary>
    public string? Theme { get; init; }
}

/// <summary>The search of the list of accounts.</summary>
/// <param name="Search">A part of the name or the address.</param>
/// <param name="Role">Only this role.</param>
/// <param name="Active">Only active (true) or inactive (false) accounts.</param>
/// <param name="Page">The page.</param>
public sealed record AccountQuery(string? Search = null, AccountRole? Role = null, bool? Active = null, PageQuery? Page = null);

/// <summary>When the installation asks for a second step at the sign-in.</summary>
public enum SecondStepPolicy
{
    /// <summary>Whoever set one up.</summary>
    Off = 0,

    /// <summary>Every administrator must set one up.</summary>
    Admins = 1,

    /// <summary>Everybody must set one up.</summary>
    All = 2,
}

/// <summary>The rules of the sign-in of the installation (<c>/Settings/Security</c>).</summary>
/// <param name="SessionDays">How many days a browser stays signed in (1 to 90).</param>
/// <param name="RequireTotp">Who must set up a second step.</param>
/// <param name="Revision">The revision.</param>
public sealed record SecurityPolicyDto(int SessionDays, SecondStepPolicy RequireTotp, long Revision)
{
    /// <summary>The days of a session when nobody changed them.</summary>
    public const int DefaultSessionDays = 14;

    public const int MinSessionDays = 1;

    public const int MaxSessionDays = 90;
}

/// <summary>What an administrator sets of the rules of the sign-in.</summary>
public sealed record SecurityPolicyInput(int SessionDays, SecondStepPolicy RequireTotp);

/// <summary>The events of the accounts (published by the host's outbox).</summary>
public static class AccountEvents
{
    /// <summary>An account was created: <see cref="AccountEvent"/>.</summary>
    public const string Created = "host.account.created";

    /// <summary>An account was switched off: <see cref="AccountEvent"/>.</summary>
    public const string Deactivated = "host.account.deactivated";

    /// <summary>The invitation of an account was queued (K-24): <see cref="AccountEvent"/>.</summary>
    public const string Invited = "host.account.invited";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="AccountEvents"/>.</summary>
/// <param name="Id">The account.</param>
/// <param name="PersonId">The person's key.</param>
/// <param name="Email">The address.</param>
/// <param name="Role">The role.</param>
public sealed record AccountEvent(Guid Id, long PersonId, string Email, AccountRole Role);
