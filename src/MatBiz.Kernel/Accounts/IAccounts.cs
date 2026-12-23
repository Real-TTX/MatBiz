using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Lists;

namespace MatBiz.Kernel.Accounts;

/// <summary>
/// The seam of the accounts (K-03, ARCHITECTURE 5.4): who a person is, and what an administrator and a person do with accounts. The standalone
/// MatBiz implements it in its host (<c>AccountService</c>, the schema <c>host</c>); MatCloud and later MatAccounts of MatPlatform 3.0 bring
/// their own. The kernel, the modules and <c>MatBiz.Web</c> know only this; nobody reaches past it into the host's tables. A
/// <c>PersonId</c> everywhere is the <see cref="PersonDto.Id"/> of an account. Passwords never leave it; the second step is not part of it.
/// </summary>
public interface IAccounts
{
    /// <summary>The persons of <paramref name="ids"/> that exist (any order; missing ones are left out).</summary>
    Task<IReadOnlyList<PersonDto>> FindAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>The person with this address (case and spaces ignored); null for none.</summary>
    Task<PersonDto?> FindByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>A page of the accounts (only an administrator).</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<PageResult<AccountListItemDto>> ListAsync(AccountQuery query, CancellationToken ct = default);

    /// <summary>An account (only an administrator); null when there is none.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<AccountDto?> GetAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Creates an account without a password (only an administrator) and publishes <see cref="AccountEvents.Created"/>. With
    /// <see cref="AccountInput.Invite"/> only when invitations can go out (<see cref="IAccountInvitations"/>, which then sends it).
    /// </summary>
    /// <exception cref="Contracts.BizException">
    /// <c>forbidden</c>, <c>invite_unavailable</c> (at <c>Invite</c>), or a rule of the input at its field (<c>required</c>, <c>invalid</c>,
    /// <c>too_long</c>, <c>taken</c>).
    /// </exception>
    Task<AccountDto> CreateAsync(AccountInput input, CancellationToken ct = default);

    /// <summary>
    /// Changes an account (only an administrator). The last active administrator stays an active administrator; switching an account off
    /// ends every session of it and publishes <see cref="AccountEvents.Deactivated"/>.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>last_admin</c>, or a rule of the input.</exception>
    Task<AccountDto> SaveAsync(Guid appId, AccountInput input, long? revision, CancellationToken ct = default);

    /// <summary>Switches an account on or off (only an administrator), with the rules of <see cref="SaveAsync"/>.</summary>
    Task<AccountDto> SetActiveAsync(Guid appId, bool active, CancellationToken ct = default);

    /// <summary>Sets a new password of an account (only an administrator); every session of it ends.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>, <c>weak_password</c>.</exception>
    Task SetPasswordAsync(Guid appId, string password, CancellationToken ct = default);

    /// <summary>Lifts the lock of wrong passwords (only an administrator).</summary>
    Task UnlockAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The account of the actor; null for nobody.</summary>
    Task<AccountDto?> OwnAsync(CancellationToken ct = default);

    /// <summary>Changes the name, language, time zone and theme of the actor's own account.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c> (nobody), or a rule of the input.</exception>
    Task<AccountDto> SaveOwnProfileAsync(ProfileInput input, CancellationToken ct = default);

    /// <summary>
    /// Changes the actor's own password after the current one (an account without one sets its first). Every other session of the person
    /// ends; the one of <paramref name="keepSession"/> stays.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>wrong_password</c> (at <c>Current</c>), <c>weak_password</c> (at <c>New</c>).</exception>
    Task ChangeOwnPasswordAsync(string? current, string next, Guid? keepSession = null, CancellationToken ct = default);

    /// <summary>Whether there is an active administrator (until then the first start leads to the setup).</summary>
    Task<bool> AnyAdministratorAsync(CancellationToken ct = default);

    /// <summary>How many accounts are linked to a person of MatIdentity (only an administrator; the card "MatIdentity" of C-10).</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    Task<int> CountLinkedAsync(CancellationToken ct = default);

    /// <summary>The subject of MatIdentity the account of a person is linked to (C-02); null for a person without one.</summary>
    Task<string?> IdentitySubjectAsync(long personId, CancellationToken ct = default);
}

/// <summary>The preferences of the person who acts (a list's columns, the last view …), as small texts by key; nothing for nobody.</summary>
public interface IPersonPreferences
{
    /// <summary>The value of <paramref name="key"/>; null when there is none (or nobody acts).</summary>
    Task<string?> GetAsync(string key, CancellationToken ct = default);

    /// <summary>Keeps <paramref name="value"/> under <paramref name="key"/> (at most 80 and 2000 characters); null removes it. Nothing for nobody.</summary>
    Task SetAsync(string key, string? value, CancellationToken ct = default);
}

/// <summary>
/// Which rights a person has in a company (ARCHITECTURE 5.4). The host asks once per request and puts the answer into <c>BizActor.Rights</c>.
/// The kernel's one (K-04, <c>RightsResolver</c>) takes the roles per company, the catalogue and MatIdentity (<c>IExternalAccess</c>).
/// </summary>
public interface IRightsResolver
{
    /// <summary>The rights of <paramref name="personId"/> in <paramref name="companyId"/> (<c>module.right</c>).</summary>
    Task<IReadOnlySet<string>> ResolveAsync(long personId, long? companyId, bool isAdmin, CancellationToken ct = default);
}
