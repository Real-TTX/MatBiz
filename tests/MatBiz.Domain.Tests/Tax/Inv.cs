using System.Globalization;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>Parsing of test data in the invariant culture (decimals cannot be attribute arguments).</summary>
internal static class Inv
{
    public static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static decimal Dec(string value) => decimal.Parse(value, NumberStyles.Number, Culture);

    public static decimal[] Decs(string values) => [.. values.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Dec)];
}
