using System.Text.Json;
using MatBiz.Contracts.Events;
using MatBiz.Kernel;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Architecture;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Events;

/// <summary>
/// The event catalogue as a contract: the accepted state is <c>tests/contracts/events.json</c>; an event (type and version) and its fields
/// stay, with the same type. Adding is always fine. After a deliberate, compatible change <c>MATBIZ_UPDATE_CONTRACTS=1 dotnet test</c> writes
/// the new state, which is then committed. An incompatible change is the next version of the event.
/// </summary>
public sealed class EventCatalogTests
{
    private static readonly bool Update = Environment.GetEnvironmentVariable("MATBIZ_UPDATE_CONTRACTS") == "1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [Fact]
    public void The_event_catalogue_stays_backward_compatible()
    {
        var current = EventCatalog.Describe(ProductEvents());
        var path = Path.Combine(Repo.Root, "tests", "contracts", "events.json");
        if (Update || !File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(current, Json).ReplaceLineEndings("\n") + "\n");
        }

        var accepted = JsonSerializer.Deserialize<List<EventContractDto>>(File.ReadAllText(path), Json)!;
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
                else if (!field.Nullable && nowField.Nullable)
                {
                    problems.Add($"{e.Type} v{e.Version}: the field {field.Name} may be null now");
                }
            }
        }

        Assert.True(problems.Count == 0, "Incompatible change of the events:\n" + string.Join("\n", problems));
        Assert.Contains(current, c => c.Type == WebhookEvents.Test && c.ModuleId == "kernel");
    }

    [Fact]
    public void Every_event_of_the_product_has_its_description_in_both_languages_and_a_sample()
    {
        foreach (var contract in EventCatalog.Describe(ProductEvents()))
        {
            foreach (var language in BizLanguages.Codes)
            {
                Assert.False(string.IsNullOrEmpty(TextCatalog.Find(contract.DescriptionKey, language)), $"{contract.DescriptionKey} ({language})");
            }

            using var sample = JsonDocument.Parse(EventCatalog.Sample(contract));
            Assert.Equal(contract.Fields.Select(f => f.Name), sample.RootElement.EnumerateObject().Select(p => p.Name));
        }
    }

    [Fact]
    public void The_fields_of_a_payload_have_their_json_names_types_and_nullability()
    {
        var fields = EventCatalog.Fields(typeof(Payload));
        Assert.Equal(
            [
                new EventFieldDto("id", "string", false),
                new EventFieldDto("number", "string", true),
                new EventFieldDto("count", "integer", false),
                new EventFieldDto("total", "number", true),
                new EventFieldDto("paid", "boolean", false),
                new EventFieldDto("at", "date-time", false),
                new EventFieldDto("lines", "array", false),
                new EventFieldDto("state", "string", false),
                new EventFieldDto("data", "object", false),
                new EventFieldDto("counts", "object", true),
            ],
            fields);

        // and the sample looks like what is sent: a list is [], a dictionary {}
        using var sample = JsonDocument.Parse(EventCatalog.Sample(new EventContractDto("test.sample", 1, "test", "test", fields)));
        Assert.Equal(
            (JsonValueKind.Array, JsonValueKind.Object, JsonValueKind.Object),
            (sample.RootElement.GetProperty("lines").ValueKind, sample.RootElement.GetProperty("data").ValueKind, sample.RootElement.GetProperty("counts").ValueKind));
    }

    /// <summary>The events of the kernel and of the modules of the product (no development module), from the register as the app builds it.</summary>
    private static IReadOnlyList<EventDefinition> ProductEvents()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMatBizKernel(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IEventTopology>().Events;
    }

    private sealed record Payload(
        Guid Id, string? Number, int Count, decimal? Total, bool Paid, DateTimeOffset At, IReadOnlyList<string> Lines, DeliveryState State, IReadOnlyDictionary<string, JsonElement> Data, Dictionary<string, int>? Counts);
}
