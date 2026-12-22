using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatBiz.Contracts;

/// <summary>
/// The JSON of MatBiz's events and payloads (port of <c>EventEnvelope.Json</c> of generation 2): names in camel case, enums as text, and
/// <c>null</c> is written, so a reader sees every field of the contract. The outbox stores payloads with it; the envelope of K-07 reads them with it.
/// </summary>
[RequiresUnreferencedCode(BizJsonReflection.Reason)]
public static class BizJson
{
    /// <summary>The options (read-only).</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Converters = { new JsonStringEnumConverter() },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

/// <summary>Why the server's JSON is not for trimmed clients.</summary>
internal static class BizJsonReflection
{
    /// <summary>The reason of the trimming annotations.</summary>
    public const string Reason = "The JSON of the server reads and writes by reflection; a trimmed client uses Client.MatBizJson.";
}
