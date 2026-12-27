using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Pos;

/// <summary>The basket as the page keeps it: what somebody typed stays text and is read here, in the language of the page.</summary>
public sealed record TillCart
{
    public Guid RegisterId { get; init; }

    public Guid? ContactId { get; init; }

    public DateTime? StartedAt { get; init; }

    /// <summary>The amount the page showed, as the server had sent it.</summary>
    public decimal? Total { get; init; }

    public IReadOnlyList<TillLine> Lines { get; init; } = [];

    /// <summary>The payments that stand.</summary>
    public IReadOnlyList<TillMoney> Payments { get; init; } = [];

    /// <summary>The one somebody is still typing: it counts for the change only. A sale has none.</summary>
    public TillMoney? Typed { get; init; }

    /// <summary>Reads what the page sent.</summary>
    /// <exception cref="BizException"><c>invalid</c>.</exception>
    public static TillCart Read(string? json)
    {
        try
        {
            return (string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<TillCart>(json, BizJson.Options)) ?? throw Broken();
        }
        catch (JsonException)
        {
            throw Broken();
        }
    }

    /// <summary>The basket as the services take it.</summary>
    /// <exception cref="BizException"><c>invalid_quantity</c>, <c>invalid_amount</c>, <c>invalid_discount</c>.</exception>
    public PosSaleInput ToInput(string language) => new()
    {
        RegisterId = RegisterId,
        ContactId = ContactId,
        StartedAt = StartedAt,
        Total = Total,
        Lines = [.. (Lines ?? []).Select(l => new PosSaleLineInput
        {
            ItemId = l.ItemId,
            Quantity = Number(l.Quantity, language, "invalid_quantity", "pos.Error.Quantity") ?? 1m,
            UnitPrice = Number(l.Price, language, "invalid_amount", "pos.Error.Amount"),
            DiscountPercent = Number(l.Discount, language, "invalid_discount", "pos.Error.Discount") ?? 0m,
            Extensions = Extensions(l.Fields, language),
        })],
        Payments = [.. (Payments ?? []).Select(p => Tender(p, language))],
    };

    /// <summary>The payment somebody is still typing.</summary>
    /// <exception cref="BizException"><c>invalid_amount</c>.</exception>
    public PosTenderInput? ToTyped(string language) => Typed is null ? null : Tender(Typed, language);

    private static PosTenderInput Tender(TillMoney money, string language) => new(money.Kind, Number(money.Amount, language, "invalid_amount", "pos.Error.Amount") ?? 0m, money.Reference);

    private static decimal? Number(string? text, string language, string code, string key) => string.IsNullOrWhiteSpace(text)
        ? null
        : DocumentFormat.TryRead(text, language, out var value) ? value : throw new BizException(code, key);

    /// <summary>The fields of modules as their data: an object per extension, like the pages of the documents write it.</summary>
    private static Dictionary<string, JsonElement>? Extensions(IReadOnlyList<TillField>? fields, string language)
    {
        var data = (fields ?? []).Where(f => f.Key.LastIndexOf('.') > 0 && !string.IsNullOrWhiteSpace(f.Value))
            .GroupBy(f => f.Key[..f.Key.LastIndexOf('.')], StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => JsonSerializer.SerializeToElement(g.GroupBy(f => f.Key[(f.Key.LastIndexOf('.') + 1)..], StringComparer.Ordinal).ToDictionary(f => f.Key, f => Value(f.Last(), language), StringComparer.Ordinal)),
                StringComparer.Ordinal);
        return data.Count == 0 ? null : data;
    }

    private static object? Value(TillField field, string language) => field.Type switch
    {
        LineFieldType.Bool => field.Value is "true" or "on",
        LineFieldType.Number => Number(field.Value, language, "invalid", "pos.Error.Number"),
        _ => field.Value!.Trim(),
    };

    private static BizException Broken() => new("invalid", "pos.Error.Cart");
}

/// <summary>A line of the basket.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How many, as typed.</param>
/// <param name="Price">A price somebody typed; empty for the one of the item.</param>
/// <param name="Discount">The discount in percent, as typed.</param>
/// <param name="Fields">What modules ask for (serial numbers, batches).</param>
public sealed record TillLine(Guid ItemId, string? Quantity, string? Price, string? Discount, IReadOnlyList<TillField>? Fields);

/// <summary>A field of a module at a line.</summary>
/// <param name="Key">The id of the extension, a dot and the key of the field.</param>
/// <param name="Type">What it takes.</param>
/// <param name="Value">What was typed.</param>
public sealed record TillField(string Key, LineFieldType Type, string? Value);

/// <summary>Money in the basket.</summary>
/// <param name="Kind">How.</param>
/// <param name="Amount">How much, as typed.</param>
/// <param name="Reference">The number of a voucher or a card slip.</param>
public sealed record TillMoney(TenderKind Kind, string? Amount, string? Reference);
