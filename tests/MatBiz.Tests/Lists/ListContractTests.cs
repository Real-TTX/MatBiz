using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Architecture;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Lists;

/// <summary>
/// The rule of every list in the API as a contract (K-12): the accepted state is <c>tests/contracts/lists.json</c>. A list endpoint answers with
/// <c>items</c>, <c>total</c>, <c>matching</c>, <c>page</c>, <c>pageSize</c>; its query names, its sorts, its filters and the fields of its items
/// stay. Adding is always fine; after a deliberate, compatible change <c>MATBIZ_UPDATE_CONTRACTS=1 dotnet test</c> writes the new state.
/// </summary>
public sealed class ListContractTests(ListsFactory app) : IClassFixture<ListsFactory>
{
    private static readonly bool Update = Environment.GetEnvironmentVariable("MATBIZ_UPDATE_CONTRACTS") == "1";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    [DatabaseFact]
    public async Task The_list_endpoints_stay_backward_compatible()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var definition = await app.AsAsync(admin, async sp =>
        {
            var notes = sp.GetRequiredService<SampleService>();
            await notes.SaveAsync(new SampleNoteInput(null, "Vertrag", "Text"), revision: null);
            return await notes.ListDefinitionAsync();
        });

        const string Path = "/api/apps/v1/sample/notes";
        var answer = JsonNode.Parse(await app.ClientAs(admin).GetStringAsync(new Uri(Path + "?q=Vertrag&sort=title&dir=asc&page=1&pageSize=5&text=with", UriKind.Relative)))!.AsObject();
        var item = answer["items"]!.AsArray().Single()!.AsObject();
        Assert.Equal(5, answer["pageSize"]!.GetValue<int>());

        var current = new JsonObject
        {
            ["rule"] = new JsonObject
            {
                ["query"] = Array("q", "sort", "dir", "page", "pageSize"),
                ["response"] = Array([.. answer.Select(p => p.Key)]),
            },
            ["lists"] = new JsonArray(new JsonObject
            {
                ["path"] = Path,
                ["filters"] = Array([.. definition.Filters.Select(f => f.Name)]),
                ["sorts"] = Array([.. definition.Sorts.Select(s => s.Name)]),
                ["item"] = Array([.. item.Select(p => p.Key)]),
            }),
        };

        var file = System.IO.Path.Combine(Repo.Root, "tests", "contracts", "lists.json");
        if (Update || !File.Exists(file))
        {
            await File.WriteAllTextAsync(file, current.ToJsonString(Pretty).ReplaceLineEndings("\n") + "\n");
        }

        var accepted = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        var problems = new List<string>();
        Missing("the rule's response", accepted["rule"]!["response"], current["rule"]!["response"], problems);
        foreach (var required in new[] { "items", "total", "matching", "page", "pageSize" })
        {
            if (!answer.ContainsKey(required))
            {
                problems.Add($"{Path} answers without {required}");
            }
        }

        foreach (var list in accepted["lists"]!.AsArray())
        {
            var path = list!["path"]!.GetValue<string>();
            var now = current["lists"]!.AsArray().FirstOrDefault(l => l!["path"]!.GetValue<string>() == path);
            if (now is null)
            {
                problems.Add($"{path} was removed");
                continue;
            }

            foreach (var part in new[] { "filters", "sorts", "item" })
            {
                Missing($"{path} {part}", list[part], now[part], problems);
            }
        }

        Assert.True(problems.Count == 0, "Incompatible change of a list of the API:\n" + string.Join("\n", problems));
    }

    private static JsonArray Array(params string[] values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    private static void Missing(string what, JsonNode? accepted, JsonNode? current, List<string> problems)
    {
        var now = current?.AsArray().Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal) ?? [];
        problems.AddRange(accepted?.AsArray().Select(n => n!.GetValue<string>()).Where(n => !now.Contains(n)).Select(n => $"{what}: {n} was removed") ?? []);
    }
}
