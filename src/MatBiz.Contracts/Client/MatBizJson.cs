using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Devices;

namespace MatBiz.Contracts.Client;

/// <summary>
/// The JSON of the client API for a client (source generated, trimmable): names in camel case, enums as text; a field the client does not know
/// is skipped and an enum value it does not know becomes the enum's default (<see cref="TolerantEnumConverterFactory"/>), so a newer server never
/// breaks an older client. A module's DTOs come in through <see cref="MatBizClient"/>'s methods with a <c>JsonTypeInfo</c> of the client's own
/// context, or with <c>MatBizJson.Default</c> for the types of this context.
/// </summary>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    Converters = [typeof(TolerantEnumConverterFactory)])]
[JsonSerializable(typeof(DeviceStartInput))]
[JsonSerializable(typeof(DeviceStartDto))]
[JsonSerializable(typeof(DevicePollInput))]
[JsonSerializable(typeof(DeviceTokenDto))]
[JsonSerializable(typeof(MeDto))]
[JsonSerializable(typeof(ChangesDto))]
[JsonSerializable(typeof(ProblemDto))]
[JsonSerializable(typeof(JsonElement))]
public sealed partial class MatBizJson : JsonSerializerContext;

/// <summary>Makes a <see cref="TolerantEnumConverter{TEnum}"/> for every enum.</summary>
public sealed class TolerantEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        return typeToConvert.IsEnum;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "An enum is a value type: the converter needs no constructor of it.")]
    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter?)Activator.CreateInstance(typeof(TolerantEnumConverter<>).MakeGenericType(typeToConvert));
}

/// <summary>
/// An enum as its name (as the server writes it), read without regard to case or from its number; a name the client does not know becomes
/// <c>default(TEnum)</c> instead of an error.
/// </summary>
/// <typeparam name="TEnum">The enum.</typeparam>
public sealed class TolerantEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var text = reader.GetString();
                return Enum.TryParse<TEnum>(text, ignoreCase: true, out var value) && !int.TryParse(text, out _) ? value : default;
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var number) && Enum.IsDefined(typeof(TEnum), Enum.ToObject(typeof(TEnum), number))
                    ? (TEnum)Enum.ToObject(typeof(TEnum), number)
                    : default;
            default:
                reader.Skip();
                return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
