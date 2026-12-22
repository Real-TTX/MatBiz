using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Rights;

/// <summary>Who a key of another program is (<see cref="ApiKeyService.AuthenticateAsync"/>).</summary>
/// <param name="KeyId">The key's id.</param>
/// <param name="CompanyId">The company it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="Rights">Its rights, cut with the catalogue of the company.</param>
public sealed record ApiKeyIdentity(Guid KeyId, long CompanyId, string Name, IReadOnlySet<string> Rights)
{
    /// <summary>
    /// The actor of a request with this key: no person, never an administrator, no role, the name "API-Schl&#252;ssel &lt;Name&gt;" in
    /// <paramref name="language"/>, <see cref="BizChannel.Key"/>.
    /// </summary>
    public BizActor ToActor(string language, string correlationId) => new(
        null,
        Text.In(language, "rights.ApiKey.ActorName", Name),
        CompanyId,
        Rights,
        IsAdmin: false,
        language,
        BizActor.DefaultTimeZone,
        BizChannel.Key,
        correlationId);
}

/// <summary>
/// The keys of other programs (K-04, port of generation 2's <c>ApiKeyService</c>): <c>mbk_</c> and 32 random characters; only the SHA-256 and the
/// first twelve characters are stored, the key is shown once. A key belongs to one company, carries a list of rights (at most those of the one
/// who creates it), may expire, is never an administrator and has no role. Listing, creating and revoking need
/// <see cref="KernelRights.ApiKeysManage"/>; K-16 calls <see cref="AuthenticateAsync"/> for every request that carries <c>mbk_…</c>.
/// </summary>
public sealed class ApiKeyService
{
    /// <summary>The beginning of every key.</summary>
    public const string Prefix = "mbk_";

    /// <summary>The number of random characters after <see cref="Prefix"/>.</summary>
    public const int RandomLength = 32;

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;

    internal ApiKeyService(IBizHost host, KernelDbContext db, IModules modules)
    {
        _host = host;
        _db = db;
        _modules = modules;
    }

    /// <summary>The SHA-256 of <paramref name="key"/>, lower case hex.</summary>
    public static string Hash(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();
    }

    /// <summary>A new key: <see cref="Prefix"/> and <see cref="RandomLength"/> random letters and digits.</summary>
    public static string NewKey() => Prefix + RandomNumberGenerator.GetString(Alphabet, RandomLength);

    /// <summary>The keys of the company, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken ct = default)
    {
        Require();
        var keys = await _db.Set<ApiKey>().AsNoTracking().OrderByDescending(k => k.CreateDate).ThenByDescending(k => k.Id).ToListAsync(ct);
        var now = Now;
        return [.. keys.Select(k => ToDto(k, now))];
    }

    /// <summary>Creates a key of the company and publishes <see cref="RightEvents.ApiKeyCreated"/>; the answer carries the key itself, once.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c> (at <c>Name</c>), <c>unknown_right</c>, <c>right_not_yours</c> (at
    /// <c>Rights</c>), <c>expired</c> (at <c>ExpiresDate</c>).
    /// </exception>
    public async Task<ApiKeyCreatedDto> CreateAsync(ApiKeyInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require();
        var actor = _host.Actor;
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException("required", "rights.Error.NameRequired") { Field = nameof(ApiKeyInput.Name) };
        }

        if (name.Length > ApiKey.NameLength)
        {
            throw new BizException("too_long", "rights.Error.TooLong", ApiKey.NameLength) { Field = nameof(ApiKeyInput.Name) };
        }

        var catalog = _modules.RightsOf(actor.CompanyId).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var rights = (input.Rights ?? []).Select(r => r?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (rights.FirstOrDefault(r => !catalog.Contains(r)) is { } unknown)
        {
            throw new BizException("unknown_right", "rights.Error.UnknownRight", unknown) { Field = nameof(ApiKeyInput.Rights) };
        }

        if (rights.FirstOrDefault(r => !actor.Has(r)) is { } foreign)
        {
            throw new BizException("right_not_yours", "rights.Error.RightNotYours", foreign) { Field = nameof(ApiKeyInput.Rights) };
        }

        var now = Now;
        if (Utc(input.ExpiresDate) is { } expires && expires <= now)
        {
            throw new BizException("expired", "rights.Error.ExpiresInPast") { Field = nameof(ApiKeyInput.ExpiresDate) };
        }

        var plain = NewKey();
        var key = new ApiKey
        {
            AppId = Guid.CreateVersion7(),
            Name = name,
            Prefix = plain[..ApiKey.PrefixLength],
            KeyHash = Hash(plain),
            Rights = JsonSerializer.Serialize(rights),
            ExpiresDate = Utc(input.ExpiresDate),
        };
        _db.Add(key);
        _db.Publish(RightEvents.ApiKeyCreated, RightEvents.Version, new ApiKeyEvent(key.AppId, key.Name, key.Prefix, rights));
        await _db.SaveChangesAsync(ct);
        return new ApiKeyCreatedDto(ToDto(key, now), plain);
    }

    /// <summary>Revokes a key of the company (it stays in the list) and publishes <see cref="RightEvents.ApiKeyRevoked"/>; a revoked key stays as it is.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<ApiKeyDto> RevokeAsync(Guid appId, CancellationToken ct = default)
    {
        Require();
        var key = await _db.Set<ApiKey>().FirstOrDefaultAsync(k => k.AppId == appId, ct)
                  ?? throw new BizException("not_found", "rights.Error.ApiKeyNotFound");
        var now = Now;
        if (key.RevokedDate is null)
        {
            key.RevokedDate = now;
            _db.Publish(RightEvents.ApiKeyRevoked, RightEvents.Version, new ApiKeyEvent(key.AppId, key.Name, key.Prefix, RightsOf(key)));
            await _db.SaveChangesAsync(ct);
        }

        return ToDto(key, now);
    }

    /// <summary>
    /// Who <paramref name="key"/> is: its company, name and rights (cut with the catalogue of the company); null for a key that is unknown,
    /// revoked or expired, or whose company is out of use. Writes the last use at most once a minute. Anyone may ask: the key is the proof.
    /// </summary>
    public async Task<ApiKeyIdentity?> AuthenticateAsync(string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key) || !key.Trim().StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var hash = Hash(key);

        // the key names its company: one look across the companies at the unique hash, then everything else inside that company
#pragma warning disable EF1003 // the schema is the host's fixed layout (BizDataOptions), never input; the values go as parameters
        var companies = await _db.Database
            .SqlQueryRaw<long>("SELECT \"CompanyId\" AS \"Value\" FROM \"" + _db.DatabaseSchema + "\".\"ApiKey\" WHERE \"KeyHash\" = {0}", hash)
            .ToListAsync(ct);
#pragma warning restore EF1003
        if (companies.Count != 1)
        {
            return null;
        }

        var companyId = companies[0];
        if (!await _db.Set<Company>().AsNoTracking().AnyAsync(c => c.Id == companyId && c.IsActive, ct))
        {
            return null;
        }

        using (_host.RunAs(BizActor.System(companyId)))
        {
            var row = await _db.Set<ApiKey>().AsNoTracking().FirstOrDefaultAsync(k => k.KeyHash == hash, ct);
            var now = Now;
            if (row is null || !IsActive(row, now))
            {
                return null;
            }

            // the last use at most once a minute: a busy program must not write a row per request (no revision, no audit: it is no change of the key)
            if (row.LastUsedDate is not { } last || now - last >= TimeSpan.FromMinutes(1))
            {
#pragma warning disable EF1003 // as above: the schema is no input
                await _db.Database.ExecuteSqlRawAsync(
                    "UPDATE \"" + _db.DatabaseSchema + "\".\"ApiKey\" SET \"LastUsedDate\" = {0} WHERE \"Id\" = {1}",
                    [now, row.Id],
                    ct);
#pragma warning restore EF1003
            }

            var catalog = _modules.RightsOf(companyId).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
            return new ApiKeyIdentity(row.AppId, companyId, row.Name, RightsOf(row).Where(catalog.Contains).ToHashSet(StringComparer.Ordinal));
        }
    }

    private DateTime Now => _host.Clock.GetUtcNow().UtcDateTime;

    // a date without a kind is meant as UTC (what the API sends)
    private static DateTime? Utc(DateTime? value) => value is not { } date ? null : date.Kind switch
    {
        DateTimeKind.Utc => date,
        DateTimeKind.Local => date.ToUniversalTime(),
        _ => DateTime.SpecifyKind(date, DateTimeKind.Utc),
    };

    private static bool IsActive(ApiKey key, DateTime now) => key.RevokedDate is null && (key.ExpiresDate is null || key.ExpiresDate > now);

    private static IReadOnlyList<string> RightsOf(ApiKey key) => JsonSerializer.Deserialize<List<string>>(key.Rights) ?? [];

    private static ApiKeyDto ToDto(ApiKey key, DateTime now) =>
        new(key.AppId, key.Name, key.Prefix, RightsOf(key), key.CreateDate, key.ExpiresDate, key.RevokedDate, key.LastUsedDate, IsActive(key, now));

    private void Require()
    {
        var actor = _host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        actor.Demand(KernelRights.ApiKeysManage);
    }
}
