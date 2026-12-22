using System.Globalization;
using System.Text;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing.Patterns;

namespace MatBiz.Web.Api;

/// <summary>
/// The OpenAPI document of the client API (K-16, <c>/openapi/v1.json</c>): only the paths of <c>/api/apps/v1</c>, every operation with a name and
/// its module as the tag. <c>tests/contracts/openapi-v1.json</c> holds the accepted state; v1 only grows.
/// </summary>
public static class ClientApiDocument
{
    /// <summary>The name of the document.</summary>
    public const string Name = "v1";

    /// <summary>The address of the document.</summary>
    public const string Path = "/openapi/{documentName}.json";

    /// <summary>The options of the document.</summary>
    public static void Configure(OpenApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ShouldInclude = d => d.RelativePath?.StartsWith(MatBizWeb.ApiGroup.TrimStart('/') + "/", StringComparison.Ordinal) == true;
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "MatBiz API";
            document.Info.Version = Name;
            document.Info.Description =
                "Client-API von MatBiz (docs/API.md). Anmeldung: Authorization: Bearer mbz_\u2026 (Ger\u00e4t) oder mbk_\u2026 (API-Schl\u00fcssel); Firma: X-MatBiz-Company.";
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Gives every endpoint of <paramref name="api"/> without a name one from its method and route (<c>getCompanyBankAccountsById</c>, with the
    /// module in front for a module) and the tag of its module (<c>kernel</c> for the kernel's).
    /// </summary>
    internal static RouteGroupBuilder NameEndpoints(this RouteGroupBuilder api)
    {
        ((IEndpointConventionBuilder)api).Finally(builder =>
        {
            var module = builder.Metadata.OfType<ModuleEndpointMetadata>().LastOrDefault()?.ModuleId ?? "kernel";
            if (!builder.Metadata.OfType<ITagsMetadata>().Any())
            {
                builder.Metadata.Add(new TagsAttribute(module));
            }

            if (builder.Metadata.OfType<IEndpointNameMetadata>().Any() || builder is not RouteEndpointBuilder route)
            {
                return;
            }

            var method = builder.Metadata.OfType<HttpMethodMetadata>().LastOrDefault()?.HttpMethods.FirstOrDefault() ?? "any";
            var name = OperationName(module, method, route.RoutePattern);
            builder.Metadata.Add(new EndpointNameMetadata(name));
        });
        return api;
    }

    /// <summary><c>&lt;module&gt;.&lt;method&gt;&lt;Segments&gt;</c>: <c>kernel.getCompanyBankAccountsById</c>.</summary>
    internal static string OperationName(string module, string method, RoutePattern pattern)
    {
        var name = new StringBuilder(method.ToLowerInvariant());
        foreach (var segment in pattern.PathSegments.Skip(3))
        {
            foreach (var part in segment.Parts)
            {
                var text = part switch
                {
                    RoutePatternLiteralPart literal => literal.Content,
                    RoutePatternParameterPart parameter => "by-" + parameter.Name,
                    _ => string.Empty,
                };
                foreach (var word in text.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
                {
                    name.Append(char.ToUpper(word[0], CultureInfo.InvariantCulture)).Append(word[1..]);
                }
            }
        }

        return module + "." + name;
    }
}
