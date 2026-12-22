using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Tests.Support;

// (the folder is tests/Contracts beside tests/contracts; the namespace MatBiz.Tests.Contracts would hide MatBiz.Contracts in other tests)
namespace MatBiz.Tests.Client;

/// <summary>
/// The client API stays backward compatible (K-16, port of generation 2's <c>ContractTests</c>): the accepted state is in
/// <c>tests/contracts/openapi-v1.json</c>; a path, an operation, a schema or a field of it that is there must stay, with the same type. Adding is
/// always fine. After a deliberate, compatible change: <c>MATBIZ_UPDATE_CONTRACTS=1 dotnet test</c> writes the new state, which is then
/// committed. An incompatible change is a new version (<c>/api/apps/v2</c>).
/// </summary>
[Collection(AppCollection.Name)]
public sealed class ContractTests(BizFactory app)
{
    private static readonly bool Update = Environment.GetEnvironmentVariable("MATBIZ_UPDATE_CONTRACTS") == "1";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    [DatabaseFact]
    public async Task The_client_API_stays_backward_compatible()
    {
        using var client = app.ApiClient();
        var json = await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        var current = JsonNode.Parse(json)!;

        // the sample module is a module of development and tests only: its tag shows how a module looks, but it is not part of the contract
        Assert.Equal("sample", current["paths"]?["/api/apps/v1/sample/notes"]?["get"]?["tags"]?[0]?.GetValue<string>());
        foreach (var sample in current["paths"]!.AsObject().Select(p => p.Key).Where(p => p.StartsWith("/api/apps/v1/sample/", StringComparison.Ordinal)).ToList())
        {
            current["paths"]!.AsObject().Remove(sample);
        }

        if (current["tags"] is JsonArray tags && tags.FirstOrDefault(t => t?["name"]?.GetValue<string>() == "sample") is { } sampleTag)
        {
            tags.Remove(sampleTag);
        }

        var path = Path.Combine(SourceTree.Root, "tests", "contracts", "openapi-v1.json");
        if (Update || !File.Exists(path))
        {
            await File.WriteAllTextAsync(path, current.ToJsonString(Pretty) + "\n");
        }

        var accepted = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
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

        Assert.True(problems.Count == 0, "Incompatible change of the client API v1:\n" + string.Join("\n", problems));

        // the doors every client builds on, with their names and the module as the tag
        Assert.Equal("kernel.me", current["paths"]?["/api/apps/v1/me"]?["get"]?["operationId"]?.GetValue<string>());
        Assert.Equal("kernel.changes", current["paths"]?["/api/apps/v1/changes"]?["get"]?["operationId"]?.GetValue<string>());
        Assert.NotNull(current["paths"]?["/api/apps/v1/device/start"]?["post"]);
        Assert.NotNull(current["paths"]?["/api/apps/v1/device/poll"]?["post"]);
        Assert.NotNull(current["paths"]?["/api/apps/v1/files/{id}"]?["get"]);
        Assert.NotNull(current["components"]?["schemas"]?["MeDto"]?["properties"]?["features"]);
        Assert.NotNull(current["components"]?["schemas"]?["ChangesDto"]?["properties"]?["cursor"]);
        Assert.DoesNotContain(current["paths"]!.AsObject(), p => !p.Key.StartsWith("/api/apps/v1/", StringComparison.Ordinal));

        foreach (var (route, operations) in current["paths"]!.AsObject())
        {
            foreach (var (method, operation) in operations!.AsObject())
            {
                Assert.False(string.IsNullOrEmpty(operation?["operationId"]?.GetValue<string>()), $"{method} {route} has no name");
                Assert.NotNull(operation?["tags"]?[0]);
            }
        }
    }
}
