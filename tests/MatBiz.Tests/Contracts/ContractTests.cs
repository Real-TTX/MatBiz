using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Suppliers;
using MatBiz.Modules.Documents;
using MatBiz.Modules.Tasks;
using MatBiz.Modules.Notifications;
using MatBiz.Modules.Transfer;
using MatBiz.Modules.Sales;
using MatBiz.Modules.Purchasing;
using MatBiz.Modules.Stock;
using MatBiz.Modules.Invoicing;
using MatBiz.Modules.Accounting;
using MatBiz.Modules.Reporting;
using MatBiz.Modules.Projects;
using MatBiz.Modules.Hr;
using MatBiz.Modules.Service;
using MatBiz.Modules.Production;
using MatBiz.Sdk.Modules;
using MatBiz.Tests.Integration;
using MatBiz.Tests.Platform;
using MatBiz.Web.Platform;
using MatPlatform;

namespace MatBiz.Tests.Contracts;

/// <summary>
/// The contracts the outside world builds on, held backward compatible: the REST API (OpenAPI v1) and the event catalogue. The accepted state is in
/// <c>tests/contracts</c>; a path, an operation, a field of an answer or an event (with its fields) that is there must stay, with the same type. Adding is
/// always fine. After a deliberate, compatible change: <c>MATBIZ_UPDATE_CONTRACTS=1 dotnet test</c> writes the new state, which is then committed.
/// An incompatible change is a new version: <c>/api/v2</c>, or the next version of the event.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ContractTests(AppFixture app)
{
    private static readonly bool Update = Environment.GetEnvironmentVariable("MATBIZ_UPDATE_CONTRACTS") == "1";

    private static string ContractPath(string name) => Path.Combine(PluginTests.Root(), "tests", "contracts", name);

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    [Fact]
    public async Task The_REST_API_stays_backward_compatible()
    {
        var json = await app.CreateClient().GetStringAsync("/openapi/v1.json");
        var current = JsonNode.Parse(json)!;
        var path = ContractPath("openapi-v1.json");
        if (Update || !File.Exists(path))
        {
            File.WriteAllText(path, current.ToJsonString(Pretty));
        }

        var accepted = JsonNode.Parse(File.ReadAllText(path))!;
        var problems = new List<string>();
        foreach (var (route, operations) in accepted["paths"]!.AsObject())
        {
            foreach (var (method, _) in operations!.AsObject())
            {
                if (current["paths"]?[route]?[method] is null)
                {
                    problems.Add($"{method.ToUpperInvariant()} {route} was removed");
                }
            }
        }

        foreach (var (name, schema) in accepted["components"]?["schemas"]?.AsObject() ?? [])
        {
            var now = current["components"]?["schemas"]?[name];
            if (now is null)
            {
                problems.Add($"schema {name} was removed");
                continue;
            }

            foreach (var (property, definition) in schema!["properties"]?.AsObject() ?? [])
            {
                var type = definition?["type"]?.ToJsonString();
                var nowType = now["properties"]?[property]?["type"]?.ToJsonString();
                if (now["properties"]?[property] is null)
                {
                    problems.Add($"{name}.{property} was removed");
                }
                else if (type != nowType)
                {
                    problems.Add($"{name}.{property} changed its type from {type} to {nowType}");
                }
            }
        }

        Assert.True(problems.Count == 0, "Incompatible change of the API v1:\n" + string.Join("\n", problems));
        Assert.NotNull(current["paths"]?["/api/v1/crm/customers"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/products/products"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/suppliers/suppliers"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/documents/documents"]?["post"]);
        Assert.NotNull(current["paths"]?["/api/v1/tasks/tasks"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/notifications/notifications"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/transfer/exports/{type}"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/sales/documents"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/purchasing/orders"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/stock/levels"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/invoicing/invoices"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/accounting/entries"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/reporting/years/{year}"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/projects/projects"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/hr/employees"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/service/tickets"]?["get"]);
        Assert.NotNull(current["paths"]?["/api/v1/production/orders"]?["get"]);
    }

    [Fact]
    public void The_event_catalogue_stays_backward_compatible()
    {
        var registry = new ModuleRegistry([(new PlatformCoreModule(), true, null), (new CrmModule(), false, null), (new ProductsModule(), false, null), (new SuppliersModule(), false, null), (new DocumentsModule(), false, null), (new TasksModule(), false, null), (new NotificationsModule(), false, null), (new TransferModule(), false, null), (new SalesModule(), false, null), (new PurchasingModule(), false, null), (new StockModule(), false, null), (new InvoicingModule(), false, null), (new AccountingModule(), false, null), (new ReportingModule(), false, null), (new ProjectsModule(), false, null), (new HrModule(), false, null), (new ServiceModule(), false, null), (new ProductionModule(), false, null)]);
        var current = EventCatalog.Describe(registry.Events);
        var path = ContractPath("events.json");
        if (Update || !File.Exists(path))
        {
            File.WriteAllText(path, JsonSerializer.Serialize(current, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        }

        var accepted = JsonSerializer.Deserialize<List<EventContract>>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var problems = new List<string>();
        foreach (var e in accepted)
        {
            var now = current.FirstOrDefault(c => c.Type == e.Type && c.Version == e.Version);
            if (now is null)
            {
                problems.Add($"{e.Type} v{e.Version} was removed");
                continue;
            }

            foreach (var field in e.Fields)
            {
                var nowField = now.Fields.FirstOrDefault(f => f.Name == field.Name);
                if (nowField is null || nowField.Type != field.Type)
                {
                    problems.Add($"{e.Type} v{e.Version}: the field {field.Name} ({field.Type}) was removed or changed");
                }
            }
        }

        Assert.True(problems.Count == 0, "Incompatible change of the events:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void The_platform_definition_of_the_Mat_family_is_valid()
    {
        var sprite = MatPlatformValidator.ReadSprite(Path.Combine(PluginTests.Root(), "src", "MatBiz.Web", "wwwroot", "ui", "matui-icons.svg"));
        foreach (var language in new[] { "de", "en" })
        {
            Assert.Empty(MatPlatformValidator.Validate(MatPlatformBuilder.Build(MatBizPlatform.Describe, language), sprite));
        }
    }

    [Fact]
    public void Every_icon_the_core_and_the_modules_name_is_in_the_sprite()
    {
        var root = PluginTests.Root();
        var names = string.Concat(File.ReadAllText(Path.Combine(root, "src", "MatBiz.Web", "wwwroot", "ui", "matui-icons.svg")),
            File.ReadAllText(Path.Combine(root, "src", "MatBiz.Web", "wwwroot", "ui", "mb-icons.svg")));
        var registry = new ModuleRegistry([(new PlatformCoreModule(), true, null), (new CrmModule(), false, null), (new ProductsModule(), false, null), (new SuppliersModule(), false, null), (new DocumentsModule(), false, null), (new TasksModule(), false, null), (new NotificationsModule(), false, null), (new TransferModule(), false, null), (new SalesModule(), false, null), (new PurchasingModule(), false, null), (new StockModule(), false, null), (new InvoicingModule(), false, null), (new AccountingModule(), false, null), (new ReportingModule(), false, null), (new ProjectsModule(), false, null), (new HrModule(), false, null), (new ServiceModule(), false, null), (new ProductionModule(), false, null)]);
        var icons = registry.Modules.Select(m => m.Module.Icon)
            .Concat(registry.Modules.SelectMany(m => m.Description.MenuGroups).SelectMany(g => g.Entries).Select(e => e.Icon));
        foreach (var icon in icons)
        {
            Assert.Contains($"id=\"mat-i-{icon}\"", names);
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs*", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "Ui\\.Icon\\(\"([a-z0-9-]+)\""))
            {
                Assert.True(names.Contains($"id=\"mat-i-{m.Groups[1].Value}\"", StringComparison.Ordinal), $"{Path.GetFileName(file)}: icon {m.Groups[1].Value} is not in the sprite");
            }
        }
    }

    [Fact]
    public void The_platform_api_version_is_a_semantic_version()
        => Assert.Equal(1, PlatformInfo.ApiVersion.Major);
}
