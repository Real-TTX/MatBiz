using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Stock;
using MatBiz.Domain.Tracking;

namespace MatBiz.Tracking.Business;

/// <summary>A row of batches as it was typed: any part of it may be missing.</summary>
internal sealed record BatchRow(string? Number, decimal? Quantity, DateOnly? BestBefore)
{
    /// <summary>The place of the row in the form, from 1: empty rows before it are left out, and what is wrong with it has to stand at it.</summary>
    public int Row { get; init; }
}

/// <summary>
/// The numbers of a line under <see cref="TrackingNames.Numbers"/>. They are kept the way the form of a line has them, so that a page can show and change them:
/// <c>serials</c> with a number in each line; <c>batch1</c>, <c>quantity1</c>, <c>bestBefore1</c>, <c>batch2</c> … A client and another module may send arrays as well.
/// </summary>
/// <param name="Item">The item they were typed for; null when nobody said.</param>
/// <param name="Serials">The serial numbers, cleaned; one that was typed twice comes twice.</param>
/// <param name="Batches">The rows of batches that say anything.</param>
internal sealed record TrackingNumbers(Guid? Item, IReadOnlyList<string> Serials, IReadOnlyList<BatchRow> Batches)
{
    public const string ItemKey = "item";

    public const string SerialsKey = "serials";

    public const string BatchesKey = "batches";

    public const string BatchKey = "batch";

    public const string QuantityKey = "quantity";

    public const string BestBeforeKey = "bestBefore";

    /// <summary>The most rows of batches of one line.</summary>
    public const int MaxRows = 100;

    public static TrackingNumbers None { get; } = new(null, [], []);

    /// <summary>The fields whose number has characters nobody can read. It is not kept (the database could not), and whoever books hears of it.</summary>
    public IReadOnlyList<string> Unreadable { get; private init; } = [];

    /// <summary>The first field of <paramref name="mode"/> with a number nobody can read; null for none.</summary>
    public string? UnreadableOf(TrackingMode mode) => Unreadable.FirstOrDefault(k => k == SerialsKey == (mode == TrackingMode.Serial));

    /// <summary>Whether nothing is named.</summary>
    public bool IsEmpty => Serials.Count == 0 && Batches.Count == 0;

    /// <summary>Reads the data of a line, whatever wrote them; what cannot be read counts as missing.</summary>
    public static TrackingNumbers Read(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } values)
        {
            return None;
        }

        var item = values.TryGetProperty(ItemKey, out var of) && of.ValueKind == JsonValueKind.String && of.TryGetGuid(out var id) ? id : (Guid?)null;
        var unreadable = new List<string>();
        List<string> serials = values.TryGetProperty(SerialsKey, out var listed)
            ? listed.ValueKind switch
            {
                JsonValueKind.String => [.. TrackingRules.Lines(listed.GetString()).Select(n => Readable(n, SerialsKey)).OfType<string>()],
                JsonValueKind.Array => [.. listed.EnumerateArray().Select(n => Readable(Text(n), SerialsKey)).OfType<string>()],
                _ => [],
            }
            : [];
        var rows = new List<BatchRow>();
        if (values.TryGetProperty(BatchesKey, out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            rows.AddRange(parts.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Take(MaxRows).Select((p, at) => Row(p, "number", QuantityKey, BestBeforeKey, at + 1)));
        }

        for (var row = 1; row <= MaxRows; row++)
        {
            var no = row.ToString(CultureInfo.InvariantCulture);
            rows.Add(Row(values, BatchKey + no, QuantityKey + no, BestBeforeKey + no, row));
        }

        return new TrackingNumbers(item, serials, [.. rows.Where(r => r.Number is not null || r.Quantity is not null || r.BestBefore is not null)]) { Unreadable = unreadable };

        BatchRow Row(JsonElement from, string number, string quantity, string bestBefore, int row) =>
            new(Readable(Text(from, number), BatchKey + row.ToString(CultureInfo.InvariantCulture)), Quantity(from, quantity), Day(Text(from, bestBefore))) { Row = row };

        string? Readable(string? text, string field)
        {
            if (TrackingRules.Clean(text) is not { } number || TrackingRules.IsReadable(number))
            {
                return TrackingRules.Clean(text);
            }

            unreadable.Add(field);
            return null;
        }
    }

    /// <summary>The numbers of <paramref name="mode"/> for the line of <paramref name="item"/>, as they are kept; null when there are none.</summary>
    public JsonElement? Write(Guid item, TrackingMode mode)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal) { [ItemKey] = item };
        if (mode == TrackingMode.Serial && Serials.Count > 0)
        {
            values[SerialsKey] = string.Join('\n', Serials);
        }
        else if (mode == TrackingMode.Batch)
        {
            for (var row = 0; row < Batches.Count; row++)
            {
                var no = (row + 1).ToString(CultureInfo.InvariantCulture);
                var (number, quantity, bestBefore) = Batches[row];
                if (number is not null)
                {
                    values[BatchKey + no] = number;
                }

                if (quantity is not null)
                {
                    values[QuantityKey + no] = quantity;
                }

                if (bestBefore is { } day)
                {
                    values[BestBeforeKey + no] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
            }
        }

        return values.Count == 1 ? null : JsonSerializer.SerializeToElement(values, BizJson.Options);
    }

    /// <summary>
    /// The parts of the batches for <paramref name="quantity"/> (its sign does not matter): the first row without a quantity takes what the others leave, any other
    /// one without has nothing. What a row lacks shows in <see cref="TrackingRules.CheckBatches"/>.
    /// </summary>
    public IReadOnlyList<BatchPart> Parts(decimal quantity)
    {
        var rest = Math.Abs(quantity) - Batches.Sum(b => b.Quantity ?? 0m);
        var parts = new List<BatchPart>();
        foreach (var row in Batches)
        {
            var part = row.Quantity ?? Math.Max(0m, rest);
            rest = row.Quantity is null ? 0m : rest;
            parts.Add(new BatchPart(row.Number ?? string.Empty, StockRules.Round(part), row.BestBefore));
        }

        return parts;
    }

    /// <summary>The same numbers with the quantity of every batch written down: which part of them an invoice over less stands for can no longer be guessed.</summary>
    public TrackingNumbers Settled(decimal quantity) =>
        Batches.Count < 2 ? this : this with { Batches = [.. Parts(quantity).Select((p, at) => new BatchRow(p.Number, p.Quantity, p.BestBefore) { Row = Batches[at].Row })] };

    private static string? Text(JsonElement from, string key) => from.TryGetProperty(key, out var value) ? Text(value) : null;

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null,
    };

    private static decimal? Quantity(JsonElement from, string key)
    {
        if (!from.TryGetProperty(key, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDecimal(out var number) ? Bounded(number) : value.GetDouble() < 0d ? -TooMuch : TooMuch;
        }

        var text = Text(value)?.Trim();
        return text is { Length: > 0 } && decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var typed) ? Bounded(typed) : null;
    }

    /// <summary>More than anything can be is too much still, and the sum of all rows stays a number.</summary>
    private const decimal TooMuch = StockRules.MaxQuantity + 1m;

    private static decimal Bounded(decimal quantity) => Math.Clamp(quantity, -TooMuch, TooMuch);

    private static DateOnly? Day(string? text) => DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
