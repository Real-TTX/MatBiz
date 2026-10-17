using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Services;

/// <summary>The short name of a tenant (<c>mueller-gmbh</c>): lower case letters, digits and dashes, from the name when none is given.</summary>
public static partial class TenantSlug
{
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    public static partial Regex Pattern();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotAllowed();

    public static string From(string name)
    {
        var text = name.Trim().ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var plain = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(c);
            }
        }

        var slug = NotAllowed().Replace(plain.ToString(), "-").Trim('-');
        return slug.Length == 0 ? "mandant" : slug.Length > 60 ? slug[..60].Trim('-') : slug;
    }
}

/// <summary>Tenants and their members: the one place that knows the rules (a unique short name, events, the sessions of people who lose access).</summary>
public sealed class TenantService(PlatformDbContext db, SessionCache sessions)
{
    public async Task<string?> CheckAsync(string name, string slug, long? exceptId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Bitte gib einen Namen ein.";
        }

        if (!TenantSlug.Pattern().IsMatch(slug))
        {
            return "Das Kürzel besteht aus Kleinbuchstaben, Ziffern und Bindestrichen.";
        }

        return await db.Tenant.AnyAsync(t => t.Slug == slug && t.Id != exceptId, ct) ? "Dieses Kürzel hat schon ein anderer Mandant." : null;
    }

    public async Task<Tenant> CreateAsync(string name, string slug, string? description, CancellationToken ct = default)
    {
        var tenant = new Tenant { Name = name.Trim(), Slug = slug, Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim() };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Tenant.Add(tenant);
        await db.SaveChangesAsync(ct);
        PlatformEvents.TenantCreated(db, tenant);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tenant;
    }

    /// <summary>Sets who is a member. People who are no longer members lose the tenant at their next request.</summary>
    public async Task SetMembersAsync(long tenantId, IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var current = await db.TenantMember.Where(m => m.TenantId == tenantId).ToListAsync(ct);
        foreach (var gone in current.Where(m => !userIds.Contains(m.UserId)))
        {
            db.TenantMember.Remove(gone);
            sessions.InvalidateUser(gone.UserId);
        }

        foreach (var id in userIds.Where(id => current.All(m => m.UserId != id)))
        {
            db.TenantMember.Add(new TenantMember { TenantId = tenantId, UserId = id });
            sessions.InvalidateUser(id);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sets the tenants of a person (the user page has the same choice the other way round).</summary>
    public async Task SetTenantsAsync(long userId, IReadOnlyCollection<long> tenantIds, CancellationToken ct = default)
    {
        var current = await db.TenantMember.Where(m => m.UserId == userId).ToListAsync(ct);
        db.TenantMember.RemoveRange(current.Where(m => !tenantIds.Contains(m.TenantId)));
        foreach (var id in tenantIds.Where(id => current.All(m => m.TenantId != id)))
        {
            db.TenantMember.Add(new TenantMember { TenantId = id, UserId = userId });
        }

        await db.SaveChangesAsync(ct);
        sessions.InvalidateUser(userId);
    }

    public async Task SetActiveAsync(Tenant tenant, bool active, CancellationToken ct = default)
    {
        tenant.IsActive = active;
        await db.SaveChangesAsync(ct);
        sessions.InvalidateAll();
    }
}
