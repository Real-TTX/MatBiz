using System.Text.Json.Serialization;

namespace MatBiz.Domain;

/// <summary>Whether the prices of a document are net (tax is added) or gross (tax is contained). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PriceMode>))]
public enum PriceMode
{
    Net,
    Gross,
}
