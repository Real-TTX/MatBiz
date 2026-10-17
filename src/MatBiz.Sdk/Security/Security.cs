using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MatBiz.Sdk.Security;

/// <summary>
/// The simple role system: an administrator may do everything, a user what the rights of the modules allow, and "Anonym" is not an account
/// but somebody who opened a share link (read only, one record).
/// </summary>
public enum PlatformRole
{
    Admin,
    User,
    Anonymous,
}

/// <summary>Endpoint metadata: the right a page or an endpoint needs. The platform checks it after the sign-in, for pages and for the API alike.</summary>
public interface IRequirePermission
{
    string Permission { get; }
}

/// <summary>Put on a page model (or a handler class): <c>[RequirePermission("crm.customers.read")]</c>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission) : Attribute, IRequirePermission
{
    public string Permission { get; } = permission;
}

/// <summary>The rights of the platform core that modules may refer to (a link to the share page, the search).</summary>
public static class PlatformPermissions
{
    public const string Search = "platform.search";

    public const string Share = "platform.shares.create";
}

/// <summary>Endpoint metadata the platform adds to every page and endpoint of a module: switched off for the tenant means 404.</summary>
public sealed record ModuleEndpointMetadata(string ModuleId);

/// <summary>Claim types the platform writes for a person or an API key.</summary>
public static class PlatformClaims
{
    public const string Session = "mb:session";

    public const string Theme = "mb:theme";

    public const string Tenant = "mb:tenant";

    public const string TenantName = "mb:tenantname";

    /// <summary>Present when the person has a confirmed second factor.</summary>
    public const string Totp = "mb:totp";

    public const string Permission = "mb:perm";

    public const string ApiKey = "mb:apikey";
}

public static class PermissionEndpointExtensions
{
    /// <summary>The endpoint needs the right; without it the answer is 403 (401 without credentials).</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new RequirePermissionAttribute(permission));
}

/// <summary>Results of the API in the shape of the platform: RFC 7807 problem details with German messages for people.</summary>
public static class ApiResults
{
    public static IResult NotFound(string what = "Der Datensatz") => Results.Problem(statusCode: 404, title: $"{what} wurde nicht gefunden.");

    public static IResult Invalid(IDictionary<string, string[]> errors) => Results.ValidationProblem(errors, title: "Die Eingaben sind nicht gültig.");

    public static IResult Invalid(string field, string message) => Invalid(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult Conflict(string message) => Results.Problem(statusCode: 409, title: message);
}
