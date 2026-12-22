using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;

namespace MatBiz.Contracts.People;

/// <summary>
/// The read contract of the persons of a company for the modules (K-04): who works in the actor's company, by name, without anything of the
/// accounts beyond that. Implemented by the kernel; a module takes it instead of asking for accounts.
/// </summary>
public interface IPeopleReader
{
    /// <summary>The members of the actor's company, by name; none without a company.</summary>
    Task<IReadOnlyList<PersonRefDto>> MembersAsync(CancellationToken ct = default);

    /// <summary>The persons of <paramref name="personIds"/> that are members of the actor's company (any order; others are left out).</summary>
    Task<IReadOnlyList<PersonRefDto>> FindAsync(IReadOnlyCollection<long> personIds, CancellationToken ct = default);
}

/// <summary>A person of a company as a module sees it.</summary>
/// <param name="PersonId">The person (<c>BizActor.PersonId</c>).</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="IsActive">Whether the account can sign in.</param>
public sealed record PersonRefDto(long PersonId, string Name, string Email, bool IsActive);

/// <summary>What the list of the persons of a company asks for.</summary>
/// <param name="Search">Part of the name or the address; null for all.</param>
/// <param name="Page">The page; null for the first with the usual size.</param>
public sealed record PeopleQuery(string? Search = null, PageQuery? Page = null);

/// <summary>A person of the company in the list.</summary>
/// <param name="PersonId">The person.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="IsActive">Whether the account can sign in.</param>
/// <param name="IsAdmin">An administrator of the installation: has every right anyway.</param>
/// <param name="Roles">Its roles in the company.</param>
/// <param name="IsDecidedElsewhere">MatIdentity sets its rights; its roles here rest.</param>
public sealed record CompanyPersonListItemDto(long PersonId, string Name, string Email, bool IsActive, bool IsAdmin, IReadOnlyList<RoleRefDto> Roles, bool IsDecidedElsewhere);

/// <summary>A person of the company with its roles and what it may do there.</summary>
/// <param name="PersonId">The person.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="IsActive">Whether the account can sign in.</param>
/// <param name="IsAdmin">An administrator of the installation: has every right anyway.</param>
/// <param name="Roles">Its roles in the company.</param>
/// <param name="Rights">The rights it has in the company now (those of MatIdentity when it decides).</param>
/// <param name="IsDecidedElsewhere">MatIdentity sets its rights (in every company); its roles here rest.</param>
/// <param name="DecidedText">The sentence that says so, in the language of the one who asks; null when nobody else decides.</param>
public sealed record CompanyPersonDto(
    long PersonId,
    string Name,
    string Email,
    bool IsActive,
    bool IsAdmin,
    IReadOnlyList<RoleRefDto> Roles,
    IReadOnlyList<string> Rights,
    bool IsDecidedElsewhere,
    string? DecidedText);

/// <summary>The roles a person shall have in the company from now on.</summary>
/// <param name="RoleIds">The roles (empty: none).</param>
public sealed record PersonRolesInput(IReadOnlyList<Guid> RoleIds);
