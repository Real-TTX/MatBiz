using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MatBiz.Web.Platform;

/// <summary>
/// API keys of the REST API: <c>mbk_</c> and 32 random characters, sent as <c>Authorization: Bearer mbk_…</c> or <c>X-MatBiz-Key: mbk_…</c>.
/// Only the SHA-256 of a key is kept (a key has enough entropy for a fast hash); the key itself is shown once.
/// </summary>
public sealed class ApiKeyService(PlatformDbContext db, TimeProvider clock)
{
    public const string Prefix = "mbk_";

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    public static string NewKey()
        => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Makes a key for the active tenant; returns it with the plain key (to show once).</summary>
    public async Task<(ApiKey Key, string Plain)> CreateAsync(string name, IEnumerable<string> permissions, DateTime? expiresUtc, string? pluginId = null, long? tenantId = null, CancellationToken ct = default)
    {
        var plain = NewKey();
        var key = new ApiKey
        {
            Name = name.Trim(),
            Prefix = plain[..12],
            KeyHash = Hash(plain),
            Permissions = [.. permissions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            ExpiresDate = expiresUtc,
            PluginId = pluginId,
        };
        if (tenantId is { } tenant)
        {
            key.TenantId = tenant;
        }

        db.ApiKey.Add(key);
        await db.SaveChangesAsync(ct);
        return (key, plain);
    }

    public async Task RevokeAsync(long id, CancellationToken ct = default)
    {
        var key = await db.ApiKey.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (key is not null && key.RevokedDate is null)
        {
            key.RevokedDate = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>Signs in a request that carries an API key: its tenant, its name and its rights become claims (a key has no role and is never an administrator).</summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TimeProvider clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    public const string Header = "X-MatBiz-Key";

    /// <summary>The key of a request, if it carries one of ours (a bearer token of MatIdentity is not).</summary>
    public static string? KeyOf(HttpRequest request)
    {
        var header = request.Headers[Header].ToString();
        if (header.StartsWith(ApiKeyService.Prefix, StringComparison.Ordinal))
        {
            return header;
        }

        var authorization = request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer " + ApiKeyService.Prefix, StringComparison.Ordinal) ? authorization["Bearer ".Length..].Trim() : null;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = KeyOf(Request);
        if (key is null)
        {
            return AuthenticateResult.NoResult();
        }

        var db = Context.RequestServices.GetRequiredService<PlatformDbContext>();
        var hash = ApiKeyService.Hash(key);
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.ApiKey.IgnoreQueryFilters().FirstOrDefaultAsync(k => k.KeyHash == hash, Context.RequestAborted);
        if (row is null || !row.IsActive(now))
        {
            return AuthenticateResult.Fail("Der API-Schlüssel ist ungültig, abgelaufen oder widerrufen.");
        }

        var tenant = await db.Tenant.AsNoTracking().FirstOrDefaultAsync(t => t.Id == row.TenantId && t.IsActive, Context.RequestAborted);
        if (tenant is null)
        {
            return AuthenticateResult.Fail("Der Mandant des API-Schlüssels ist nicht aktiv.");
        }

        // The last use is written at most once a minute: a busy integration must not write a row per request.
        if (row.LastUsedDate is null || now - row.LastUsedDate > TimeSpan.FromMinutes(1))
        {
            row.LastUsedDate = now;
            await db.SaveChangesAsync(Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, "API-Schlüssel " + row.Name),
            new(ClaimTypes.Role, nameof(PlatformRole.User)),
            new(PlatformClaims.ApiKey, row.Id.ToString(CultureInfo.InvariantCulture)),
            new(PlatformClaims.Tenant, tenant.Id.ToString(CultureInfo.InvariantCulture)),
            new(PlatformClaims.TenantName, tenant.Name),
        };
        claims.AddRange(row.Permissions.Select(p => new Claim(PlatformClaims.Permission, p)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer realm=\"MatBiz\"";
        return Task.CompletedTask;
    }
}
