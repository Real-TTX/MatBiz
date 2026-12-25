using System.Reflection;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Architecture;

/// <summary>Rights at one place (K-04): every right of the kernel is declared and has texts; every page and endpoint of a module names its right.</summary>
public sealed class RightTests
{
    /// <summary>
    /// Pages and endpoints of a module (route patterns) that need no right of their own. Each entry gets a comment why. Empty: a module's page or
    /// endpoint without <c>[RequireRight]</c> or <c>.RequireRight</c> would be open to every member of the company.
    /// </summary>
    private static readonly string[] OpenModuleEndpoints =
    [
        // staff (E-13): one's own data with staff.self, everybody's with staff.read (absences also staff.approve, holidays any right of the
        // module): one right alone would shut out the other group, so the module's services check it and answer 403 (StaffAccessTests)
        "/api/apps/v1/staff/employees/{id:guid}",
        "/api/apps/v1/staff/employees/{id:guid}/years/{year:int}",
        "/api/apps/v1/staff/employees/{id:guid}/sessions",
        "/api/apps/v1/staff/sessions/{id:guid}",
        "/api/apps/v1/staff/absences",
        "/api/apps/v1/staff/absences/{id:guid}",
        "/api/apps/v1/staff/absences/{id:guid}/withdraw",
        "/api/apps/v1/staff/holidays",
        "staff/Absences",
        "staff/Absences/Index",
        "staff/Absences/Edit",

        // sales (V-06): the tab of a contact shows quotes and orders, each for its own right; without either the page answers 403 (SalesPageTests)
        "sales/Contact",

        // payments (V-10): a payment is taken back with payments.record, a write-off with payments.manage: one of them alone would shut out the other group, so
        // PaymentService.ReverseAsync asks for the one of the booking and answers 403 (PaymentReviewTests)
        "/api/apps/v1/payments/payments/{id:guid}/reverse",
    ];

    [Fact]
    public async Task Every_kernel_right_is_registered_and_has_texts()
    {
        await using var app = new TestApp(db: null, sample: true);
        var modules = app.Services.GetRequiredService<IModules>();
        var declared = modules.Kernel.Of<RightDefinition>().ToList();
        var constants = typeof(KernelRights).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(constants);
        Expect.None(constants.Where(c => declared.All(d => d.Key != c)).Select(c => $"KernelRights: '{c}' is not declared (services.AddKernelRight)"));
        Expect.None(declared.Where(d => !RightKey.IsValid(d.Key, "kernel")).Select(d => $"the right '{d.Key}' of the kernel has not the form kernel.<thing>"));

        // the texts of every right there is, the kernel's and the modules'
        var texts = modules.AllContributions<RightDefinition>()
            .SelectMany(d => new[] { d.LabelKey, d.HintKey }.OfType<string>().Select(key => (d.Key, Text: key)))
            .SelectMany(x => BizLanguages.Codes.Where(l => TextCatalog.Find(x.Text, l) is null).Select(l => $"the right '{x.Key}' has no text '{x.Text}' in '{l}'"));
        Expect.None(texts);
    }

    [Fact]
    public async Task Every_page_and_endpoint_of_a_module_names_a_right()
    {
        await using var app = new TestApp(db: null, sample: true);
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<ModuleEndpointMetadata>() is not null)
            .ToList();

        // the sample's pages and API at least: otherwise the rule would look at nothing
        Assert.Contains(endpoints, e => e is RouteEndpoint r && r.RoutePattern.RawText == "sample");
        Assert.Contains(endpoints, e => e is RouteEndpoint r && r.RoutePattern.RawText?.EndsWith("sample/notes", StringComparison.Ordinal) == true);

        Expect.None(endpoints
            .Where(e => e.Metadata.GetOrderedMetadata<IRequireRight>().Count == 0)
            .Select(e => (e as RouteEndpoint)?.RoutePattern.RawText ?? e.DisplayName ?? "?")
            .Where(pattern => !OpenModuleEndpoints.Contains(pattern))
            .Select(pattern => $"{pattern}: a page or endpoint of a module names no right ([RequireRight] or .RequireRight)"));

        // every right named so is one a module or the kernel declared
        var modules = app.Services.GetRequiredService<IModules>();
        Expect.None(endpoints
            .SelectMany(e => e.Metadata.GetOrderedMetadata<IRequireRight>().SelectMany(r => r.Or.Prepend(r.Right)).Select(right => (Endpoint: e, Right: right)))
            .Where(x => modules.AllContributions<RightDefinition>().All(d => d.Key != x.Right))
            .Select(x => $"{x.Endpoint.DisplayName}: the right '{x.Right}' is declared by nobody"));
    }
}
