using System.Security.Cryptography;
using MatBiz.Core.Security;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace MatBiz.Web.Services;

public enum ShareState
{
    Active,
    Expired,
    Revoked,
    Unknown,
}

public sealed record ShareResolution(ShareState State, ShareLink? Link);

/// <summary>A kind of record that can be shared, with the module it belongs to.</summary>
public sealed record ShareType(string ResourceType, string Label, string Permission, string ModuleId, Type ProviderType);

/// <summary>
/// Share links (the role "Anonym"): a link shows one record read-only, for as long as it is valid. The platform keeps the links; what is shown comes
/// from the module that owns the record (<see cref="IShareProvider"/>), loaded in the tenant of the link. A link can have a password (checked once,
/// remembered in a protected cookie for a few hours); wrong passwords are counted per link: after ten it is shut for fifteen minutes.
/// </summary>
public sealed class ShareService(
    PlatformDbContext db,
    ModuleRegistry registry,
    IServiceProvider services,
    IPlatformContext platform,
    ConfigStore config,
    TimeProvider clock,
    IDataProtectionProvider protection,
    IMemoryCache cache,
    PublicUrl urls)
{
    public const int MaxWrongPasswords = 10;

    private static readonly TimeSpan GateLifetime = TimeSpan.FromHours(4);

    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    private readonly IDataProtector _gate = protection.CreateProtector("MatBiz.ShareGate.v1");

    public string LinkOf(ShareLink link) => urls.Absolute($"/s/{link.Token}");

    public int DefaultDays => config.Current.Security.ShareLinkDays;

    /// <summary>Every kind of record the enabled modules can share (the provider is asked for its type and label).</summary>
    public IReadOnlyList<ShareType> Types()
    {
        var result = new List<ShareType>();
        foreach (var module in registry.Modules)
        {
            foreach (var type in module.Description.ShareProviders)
            {
                var provider = (IShareProvider)services.GetRequiredService(type);
                result.Add(new ShareType(provider.ResourceType, provider.Label, provider.Permission, module.Id, type));
            }
        }

        return result;
    }

    public ShareType? TypeOf(string resourceType) => Types().FirstOrDefault(t => t.ResourceType == resourceType);

    /// <summary>The record as the visitor sees it (in the tenant of the link); null when the module is off or the record is gone.</summary>
    public async Task<SharedResource?> LoadAsync(ShareLink link, CancellationToken ct)
    {
        var type = TypeOf(link.ResourceType);
        if (type is null || !registry.IsEnabled(type.ModuleId, link.TenantId))
        {
            return null;
        }

        using var actor = platform.RunAs(null, link.TenantId, "Freigabelink", isAdmin: false);
        var provider = (IShareProvider)services.GetRequiredService(type.ProviderType);
        return await provider.LoadAsync(link.ResourceId, ct);
    }

    public async Task<ShareLink> CreateAsync(string resourceType, long resourceId, string title, string? message, int days, string? password, CancellationToken ct = default)
    {
        var link = new ShareLink
        {
            ResourceType = resourceType,
            ResourceId = resourceId,
            Title = title.Trim(),
            Message = string.IsNullOrWhiteSpace(message) ? null : message.Trim(),
            ExpiresDate = clock.GetUtcNow().UtcDateTime.AddDays(Math.Clamp(days, 1, 365)),
            PasswordHash = string.IsNullOrEmpty(password) ? null : PasswordHasher.Hash(password),
        };
        db.ShareLink.Add(link);
        await db.SaveChangesAsync(ct);
        return link;
    }

    /// <summary>Finds a link by its token in any tenant (the visitor has none).</summary>
    public async Task<ShareResolution> ResolveAsync(Guid token, CancellationToken ct = default)
    {
        var link = await db.ShareLink.IgnoreQueryFilters().FirstOrDefaultAsync(l => l.Token == token, ct);
        if (link is null)
        {
            return new ShareResolution(ShareState.Unknown, null);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var state = link.RevokedDate is not null ? ShareState.Revoked : link.ExpiresDate <= now ? ShareState.Expired : ShareState.Active;
        return new ShareResolution(state, link);
    }

    public async Task RevokeAsync(long id, CancellationToken ct = default)
    {
        var link = await db.ShareLink.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (link is not null && link.RevokedDate is null)
        {
            link.RevokedDate = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    // ------------------------------------------------------------------------------------------------ the password

    public bool NeedsPassword(ShareLink link, HttpContext http) => link.PasswordHash is not null && !HasPassedGate(link, http);

    public bool HasPassedGate(ShareLink link, HttpContext http)
    {
        if (!http.Request.Cookies.TryGetValue(CookieName(link), out var value))
        {
            return false;
        }

        try
        {
            var parts = _gate.Unprotect(value).Split('|');
            return parts.Length == 2 && parts[0] == link.Token.ToString() && long.TryParse(parts[1], out var until) && until > clock.GetUtcNow().ToUnixTimeSeconds();
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public bool IsLocked(ShareLink link) => cache.TryGetValue(WrongKey(link), out int wrong) && wrong >= MaxWrongPasswords;

    public bool TryPassword(ShareLink link, string? password, HttpContext http)
    {
        if (IsLocked(link))
        {
            return false;
        }

        if (!PasswordHasher.Verify(password ?? string.Empty, link.PasswordHash))
        {
            cache.Set(WrongKey(link), (cache.TryGetValue(WrongKey(link), out int wrong) ? wrong : 0) + 1, LockTime);
            return false;
        }

        var until = clock.GetUtcNow().Add(GateLifetime).ToUnixTimeSeconds();
        http.Response.Cookies.Append(CookieName(link), _gate.Protect($"{link.Token}|{until}"), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            Path = "/s/" + link.Token,
            MaxAge = GateLifetime,
        });
        return true;
    }

    private static string WrongKey(ShareLink link) => "share-wrong-" + link.Token;

    private static string CookieName(ShareLink link) => ".mb.share." + link.Token.ToString("N")[..12];

    public async Task CountViewAsync(ShareLink link, CancellationToken ct = default)
    {
        // The visitor has no tenant: the view is counted with a statement of its own, past the tenant filter.
        await db.ShareLink.IgnoreQueryFilters().Where(l => l.Id == link.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.ViewCount, l => l.ViewCount + 1).SetProperty(l => l.LastViewDate, clock.GetUtcNow().UtcDateTime), ct);
    }

    public static string Remaining(ShareLink link, DateTime now)
    {
        var span = link.ExpiresDate - now;
        return span.TotalDays >= 2 ? $"noch {(int)span.TotalDays} Tage" : span.TotalHours >= 1 ? $"noch {(int)span.TotalHours} Stunden" : "läuft bald ab";
    }
}
