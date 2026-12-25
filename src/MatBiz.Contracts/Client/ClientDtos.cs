using System.Text.Json;

namespace MatBiz.Contracts.Client;

/// <summary>
/// The answer of <c>GET me</c>: who the key belongs to, the company of the request and what the client may show there. <see cref="Rights"/>,
/// <see cref="Modules"/> and <see cref="Features"/> hold for the company of the request; a module that is off, or one the person has no right
/// in, is not there.
/// </summary>
/// <param name="Person">The person; null for a key of another program.</param>
/// <param name="Device">The device of the key; null for a key of another program.</param>
/// <param name="Server">The server.</param>
/// <param name="Companies">The companies the key may work in.</param>
/// <param name="Company">The company of the request; null when there is none (several and none chosen yet).</param>
/// <param name="Rights">The rights in that company (<c>module.right</c>).</param>
/// <param name="Modules">The modules that are on there and that the person may use.</param>
/// <param name="Features">The features of those modules.</param>
public sealed record MeDto(
    MePersonDto? Person,
    MeDeviceDto? Device,
    MeServerDto Server,
    IReadOnlyList<MeCompanyChoiceDto> Companies,
    MeCompanyDto? Company,
    IReadOnlyList<string> Rights,
    IReadOnlyList<MeModuleDto> Modules,
    IReadOnlyList<string> Features);

/// <summary>The person of <see cref="MeDto"/>.</summary>
/// <param name="Id">The account's id.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="Language">The language of the account (<c>de</c>, <c>en</c>).</param>
/// <param name="TimeZone">The IANA zone.</param>
public sealed record MePersonDto(Guid Id, string Name, string Email, string Language, string TimeZone);

/// <summary>The device of <see cref="MeDto"/>.</summary>
/// <param name="Id">The device's id.</param>
/// <param name="Client">The program.</param>
/// <param name="Name">The name of the device.</param>
public sealed record MeDeviceDto(Guid Id, string Client, string Name);

/// <summary>The server of <see cref="MeDto"/>.</summary>
/// <param name="Name">The product (<c>MatBiz</c>).</param>
/// <param name="Version">The version of the server.</param>
/// <param name="Time">The server's clock (UTC).</param>
public sealed record MeServerDto(string Name, string Version, DateTimeOffset Time);

/// <summary>A company the key may work in.</summary>
/// <param name="Id">The company's id (the value of <c>X-MatBiz-Company</c>).</param>
/// <param name="Name">The name.</param>
public sealed record MeCompanyChoiceDto(Guid Id, string Name);

/// <summary>The company of the request.</summary>
/// <param name="Id">The company's id.</param>
/// <param name="Name">The name.</param>
/// <param name="Country">The country (ISO 3166, <c>DE</c>).</param>
/// <param name="Currency">The currency (ISO 4217, <c>EUR</c>).</param>
public sealed record MeCompanyDto(Guid Id, string Name, string Country, string Currency)
{
    /// <summary>A small business charges no tax: a client turns no price of an item between net and gross for it (R-07).</summary>
    public bool SmallBusiness { get; init; }
}

/// <summary>A module of <see cref="MeDto"/>.</summary>
/// <param name="Id">The id (the segment of its API).</param>
/// <param name="Name">The name in the person's language.</param>
/// <param name="Area">The area of the menu (<c>sales</c>, <c>goods</c>, <c>finance</c>, <c>operations</c>).</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Order">The place among the modules.</param>
public sealed record MeModuleDto(string Id, string Name, string Area, string Icon, int Order);

/// <summary>
/// The answer of <c>GET changes</c>: at most 2000 entries, of every record only the newest. With <see cref="Full"/> the client drops its cache
/// of this company first (no cursor, one that is no good any more, or one of another company).
/// </summary>
/// <param name="Cursor">The cursor of the next call (opaque, for this company).</param>
/// <param name="HasMore">Whether more changes are ready now.</param>
/// <param name="Full">The answer starts from the beginning.</param>
/// <param name="Changes">The changes, oldest first.</param>
public sealed record ChangesDto(string Cursor, bool HasMore, bool Full, IReadOnlyList<ChangeEntryDto> Changes);

/// <summary>One changed record of <see cref="ChangesDto"/>.</summary>
/// <param name="Module">The module of the record (<c>kernel</c> for the kernel's).</param>
/// <param name="Type">The kind of record (<c>contacts.contact</c>).</param>
/// <param name="Id">The record's id.</param>
/// <param name="Revision">The revision after the change.</param>
/// <param name="Deleted">Whether it is gone.</param>
/// <param name="ChangedAt">When it changed (UTC).</param>
/// <param name="Record">The record as its module's <c>GET</c> answers it; missing when it is deleted, and when the kind has no reader (the client then asks the module).</param>
public sealed record ChangeEntryDto(string Module, string Type, Guid Id, long Revision, bool Deleted, DateTimeOffset ChangedAt, JsonElement? Record);

/// <summary>
/// An error of the client API (<c>application/problem+json</c>): <see cref="Code"/> is fixed and English, <see cref="Detail"/> in the person's
/// language. The two <c>device</c> calls carry <see cref="Error"/> and <see cref="Message"/> as well (MatKit, <c>MatDeviceClient</c>).
/// </summary>
/// <param name="Type">A link that names the kind of problem.</param>
/// <param name="Title">The code again (problem details want a title).</param>
/// <param name="Status">The HTTP status.</param>
/// <param name="Detail">The sentence for people.</param>
/// <param name="Code">The machine-readable reason (<c>conflict</c>).</param>
/// <param name="Field">The field of the input it belongs to; null for the whole.</param>
/// <param name="Current">The record as it is stored now (<c>409 conflict</c>).</param>
/// <param name="Error">The code once more (device calls).</param>
/// <param name="Message">The sentence once more (device calls).</param>
public sealed record ProblemDto(
    string? Type,
    string? Title,
    int Status,
    string? Detail,
    string? Code,
    string? Field = null,
    JsonElement? Current = null,
    string? Error = null,
    string? Message = null);

/// <summary>The fixed codes of the client API (docs/API.md).</summary>
public static class ApiCodes
{
    public const string InvalidJson = "invalid_json";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string CompanyForbidden = "company_forbidden";
    public const string NotFound = "not_found";
    public const string ModuleOff = "module_off";
    public const string Conflict = "conflict";
    public const string IdempotencyInProgress = "idempotency_in_progress";
    public const string TooLarge = "too_large";
    public const string Invalid = "invalid";
    public const string IdempotencyMismatch = "idempotency_mismatch";
    public const string RateLimited = "rate_limited";
    public const string AuthorizationPending = "authorization_pending";
    public const string AccessDenied = "access_denied";
    public const string ExpiredToken = "expired_token";
}

/// <summary>The headers of the client API.</summary>
public static class ApiHeaders
{
    /// <summary>The company of a request: the id of the company.</summary>
    public const string Company = "X-MatBiz-Company";

    /// <summary>The key of a change that may be sent again (a uuid is best, at most 100 characters).</summary>
    public const string IdempotencyKey = "Idempotency-Key";
}
