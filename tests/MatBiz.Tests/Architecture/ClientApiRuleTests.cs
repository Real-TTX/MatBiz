using System.Reflection;
using MatBiz.Tests.Support;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Architecture;

/// <summary>The two rules of the client API (K-16, F-04).</summary>
public sealed class ClientApiRuleTests
{
    /// <summary>The files of MatBiz.Web that meet the request: the API, the pages, the pipeline's guards and the download of a file.</summary>
    private static readonly string[] WebEdges =
    [
        "Api/",
        "Pages/",
        "Areas/",
        "Hosting/",

        // the headers of a download, shared by the page and the API of files (K-15)
        "Files/FileDownload.cs",

        // the address of a list, read by the list pages and the list endpoints alike (K-12, ListRequests.Read)
        "Lists/ListRequests.cs",
    ];

    /// <summary>The files of the host that meet the request: the start, its pages, the shell, the platform, the cookie and the key of a device.</summary>
    private static readonly string[] HostEdges =
    [
        "Program.cs",
        "HealthCheck.cs",
        "Pages/",
        "Shell/",

        // the host's picture of the request (StandaloneBizHost, RequestCompany) and the sign-in through MatIdentity (C-02)
        "Platform/",

        // the copy of MatPlatform (never edited here)
        "MatPlatform/",

        // the session cookie (K-03) and the scheme and sign-in of devices (K-16)
        "Accounts/Web/",
        "Devices/Web/",
    ];

    [Fact]
    public void Nothing_below_the_api_and_the_pages_knows_the_request() =>
        Expect.None(ArchitectureRules.RequestBelowTheEdge(Repo.Web, WebEdges).Concat(ArchitectureRules.RequestBelowTheEdge(Repo.Host, HostEdges)));

    [Fact]
    public void The_rule_of_the_edge_finds_a_service_that_reads_the_request()
    {
        var folder = Path.Combine(Path.GetTempPath(), "mbz-edge-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "Services"));
        Directory.CreateDirectory(Path.Combine(folder, "Api"));
        try
        {
            File.WriteAllText(Path.Combine(folder, "Services", "Bad.cs"), "class Bad(IHttpContextAccessor accessor) { }\n// HttpContext in a comment counts not\n");
            File.WriteAllText(Path.Combine(folder, "Api", "Good.cs"), "class Good { void M(HttpContext http) { } }\n");
            var violations = ArchitectureRules.RequestBelowTheEdge(folder, ["Api/"]);
            Assert.Single(violations);
            Assert.Contains("Bad.cs:1", violations[0], StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_rule_of_the_owners_finds_endpoints_without_one()
    {
        var modules = new HashSet<string>(StringComparer.Ordinal) { "contacts" };
        string[] kernel = ["MatBiz.Web.Api.Kernel"];
        var violations = ArchitectureRules.ForeignClientEndpoints(
            [
                new("/api/apps/v1/contacts/contacts", "contacts", null),
                new("/api/apps/v1/me", null, typeof(Web.Api.Kernel.MeApi)),
                new("/api/apps/v1/contacts/sneaky", null, typeof(Web.Api.Kernel.MeApi)),
                new("/api/apps/v1/other", null, typeof(ClientApiRuleTests)),
                new("/api/apps/v1/items/items", "contacts", null),
            ],
            modules,
            kernel);
        Assert.Equal(3, violations.Count);
    }

    [DatabaseFact]
    public async Task Every_endpoint_of_the_client_api_belongs_to_a_module_or_to_the_kernel()
    {
        await using var app = new BizFactory();
        var modules = app.Services.GetRequiredService<MatBiz.Kernel.Modules.IModules>().All.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => ("/" + e.RoutePattern.RawText?.TrimStart('/')).StartsWith(MatBizWeb.ApiGroup + "/", StringComparison.Ordinal))
            .Select(e => new ArchitectureRules.ClientEndpoint(
                "/" + e.RoutePattern.RawText!.TrimStart('/'),
                e.Metadata.GetMetadata<ModuleEndpointMetadata>()?.ModuleId,
                Outermost(e.Metadata.GetMetadata<MethodInfo>()?.DeclaringType)))
            .ToList();

        Assert.Contains(endpoints, e => e.Route == "/api/apps/v1/me");
        Assert.Contains(endpoints, e => e.Module == "sample");
        Expect.None(ArchitectureRules.ForeignClientEndpoints(
            endpoints,
            modules,
            ["MatBiz.Web.Api.Kernel", "MatBiz.Web.Api", "MatBiz.Host.Devices.Web"]));
    }

    private static Type? Outermost(Type? type)
    {
        while (type?.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }
}
