using System.Globalization;
using System.Security.Claims;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;

namespace MatBiz.Web.Platform;

/// <summary>
/// Who acts: the person of the request (cookie), an API key (its claims carry its rights and its tenant), or an explicit actor of background work
/// (<see cref="RunAs"/>, kept in an <see cref="AsyncLocal{T}"/> so that it flows with the work and never leaks into another request).
/// </summary>
public sealed class PlatformContext(IHttpContextAccessor accessor, PermissionService permissions) : IPlatformContext
{
    private sealed record Actor(long? UserId, long? TenantId, string Name, bool IsAdmin);

    private static readonly AsyncLocal<Actor?> Override = new();

    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public long? UserId
    {
        get
        {
            if (Override.Value is { } actor)
            {
                return actor.UserId;
            }

            return long.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
        }
    }

    public string? UserName => Override.Value is { } actor ? actor.Name : Principal?.Identity?.Name;

    public long? TenantId
    {
        get
        {
            if (Override.Value is { } actor)
            {
                return actor.TenantId;
            }

            return long.TryParse(Principal?.FindFirstValue(PlatformClaims.Tenant), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
        }
    }

    public string? TenantName => Override.Value is not null ? null : Principal?.FindFirstValue(PlatformClaims.TenantName);

    public bool IsAuthenticated => Override.Value is not null || Principal?.Identity?.IsAuthenticated == true;

    public bool IsAdmin => Override.Value is { } actor ? actor.IsAdmin : Principal?.IsInRole(nameof(PlatformRole.Admin)) == true;

    /// <summary>True when the request was authenticated with an API key (its rights are its own, not the role's).</summary>
    public bool IsApiKey => Override.Value is null && Principal?.HasClaim(c => c.Type == PlatformClaims.ApiKey) == true;

    public PlatformRole? Role
        => Override.Value is { } actor ? (actor.IsAdmin ? PlatformRole.Admin : PlatformRole.User)
            : Enum.TryParse<PlatformRole>(Principal?.FindFirstValue(ClaimTypes.Role), out var role) ? role : null;

    public bool Has(string permission)
    {
        if (!IsAuthenticated)
        {
            return false;
        }

        if (IsApiKey)
        {
            return Principal!.HasClaim(PlatformClaims.Permission, permission);
        }

        if (IsAdmin)
        {
            return true;
        }

        return Role is { } role && permissions.RoleHas(role, permission);
    }

    public string CorrelationId => accessor.HttpContext?.TraceIdentifier ?? System.Diagnostics.Activity.Current?.TraceId.ToString() ?? "background";

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public IDisposable RunAs(long? userId, long? tenantId, string name, bool isAdmin = true)
    {
        var previous = Override.Value;
        Override.Value = new Actor(userId, tenantId, name, isAdmin);
        return new Restore(previous);
    }

    private sealed class Restore(Actor? previous) : IDisposable
    {
        public void Dispose() => Override.Value = previous;
    }
}
