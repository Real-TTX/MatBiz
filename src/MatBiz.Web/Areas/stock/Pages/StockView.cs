using System.Text.Json;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Web.Documents;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>What the pages of the stock write the same way: quantities with their sign and unit, kinds, tones, references and the fields of a form.</summary>
public static class StockView
{
    /// <summary>The minus sign (typographic, so a quantity never breaks after it).</summary>
    private const string Minus = "\u2212";

    /// <summary>The language of the one who looks.</summary>
    public static string Language => BizLanguages.Current;

    /// <summary>A quantity with its unit (<c>12 Stueck</c>), never broken apart.</summary>
    public static string Quantity(decimal quantity, string? unit = null) => Sign(DocumentFormat.QuantityUnit(quantity, unit, Language));

    /// <summary>A quantity of the journal with its sign (<c>+12</c>).</summary>
    public static string Signed(decimal quantity, string? unit = null) => (quantity > 0m ? "+" : string.Empty) + Quantity(quantity, unit);

    /// <summary>An amount; a dash for none.</summary>
    public static string Money(decimal? amount, string currency) => amount is { } value ? Sign(DocumentFormat.Money(value, currency, Language)) : "\u2013";

    /// <summary>A day (<c>23.12.2026</c>).</summary>
    public static string Day(DateOnly day) => DocumentFormat.Date(day, Language);

    /// <summary>A quantity or an amount as a form field takes it.</summary>
    public static string Field(decimal? value) => DocumentFormat.Quantity(value, Language);

    /// <summary>A number typed into a form; null for an empty field, <paramref name="valid"/> false for text that is no number.</summary>
    public static decimal? Read(string? text, out bool valid)
    {
        valid = string.IsNullOrWhiteSpace(text);
        if (valid)
        {
            return null;
        }

        valid = DocumentFormat.TryRead(text, Language, out var value);
        return valid ? value : null;
    }

    /// <summary>The pill of what is available: a shortage, at or under the reorder level, enough.</summary>
    public static string AvailableTone(decimal available, bool low) => available < 0m ? "mat-pill mat-pill--error" : low ? "mat-pill mat-pill--warn" : "mat-pill mat-pill--ok";

    /// <summary>The pill of a kind of movement.</summary>
    public static string Tone(StockMovementKind kind) => kind switch
    {
        StockMovementKind.Receipt => "mat-pill mat-pill--ok",
        StockMovementKind.Adjustment => "mat-pill mat-pill--warn",
        StockMovementKind.Transfer => "mat-pill mat-pill--info",
        _ => "mat-pill mat-pill--plain",
    };

    /// <summary>The pill of the status of a stocktake.</summary>
    public static string Tone(StocktakeStatus status) => status == StocktakeStatus.Posted ? "mat-pill mat-pill--ok" : "mat-pill mat-pill--info";

    /// <summary>The word of a kind of movement.</summary>
    public static string Kind(StockMovementKind kind) => Text.T("stock.Kind." + kind);

    /// <summary>The word of the status of a stocktake.</summary>
    public static string Status(StocktakeStatus status) => Text.T("stock.Status." + status);

    /// <summary>
    /// What a movement refers to: the other location of a transfer (<c>nach Werkstatt</c>), the document with its kind (<c>Lieferschein LS-2026-0001</c>), a
    /// stocktake by its label, which has the word already (<c>Inventur 15.06.2026</c>), else its note.
    /// </summary>
    public static string? Reference(IRecordLinks links, MovementDto movement)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(movement);
        return movement switch
        {
            { Kind: StockMovementKind.Transfer, ReferenceType: StockModule.LocationType } =>
                Text.T(movement.Quantity < 0m ? "stock.Reference.To" : "stock.Reference.From", movement.ReferenceLabel ?? string.Empty),
            { ReferenceType: StockModule.StocktakeType, ReferenceLabel: { } label } => label,
            { ReferenceLabel: { } label } => links.TypeOf(movement.ReferenceType) is { } type ? type.Label + " " + label : label,
            _ => movement.Note,
        };
    }

    /// <summary>The note of a movement that refers to something: it stands below that. Without a reference it is the reference already.</summary>
    public static string? Note(MovementDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        return movement.ReferenceLabel is null || string.IsNullOrWhiteSpace(movement.Note) ? null : movement.Note;
    }

    /// <summary>The page of what a movement refers to; null for none (a location needs no way there).</summary>
    public static string? Href(IRecordLinks links, MovementDto movement)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(movement);
        return movement is { ReferenceType: { } type, ReferenceId: { } id } && type != StockModule.LocationType ? links.HrefOf(new RecordRef(type, id)) : null;
    }

    /// <summary>The page of the stock of an item.</summary>
    public static string ItemHref(Guid item) => "/stock/Item?id=" + item.ToString("D");

    /// <summary>The item a picker shows as chosen.</summary>
    public static IReadOnlyList<Choice> Chosen(StockLevelDto? item) => item is null ? [] : [new Choice(item.ItemId.ToString("D"), item.ItemNumber + " \u00b7 " + item.ItemName)];

    /// <summary>What was typed into the fields of the extensions as it is, one JSON object for each: which fields there are depends on it (rows of batches).</summary>
    public static IReadOnlyDictionary<string, JsonElement> Typed(IReadOnlyDictionary<string, string?> typed) =>
        typed.Where(t => t.Key.Contains('.', StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(t.Value)).GroupBy(t => t.Key[..t.Key.LastIndexOf('.')], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => JsonSerializer.SerializeToElement(g.ToDictionary(t => t.Key[(t.Key.LastIndexOf('.') + 1)..], t => t.Value, StringComparer.Ordinal)), StringComparer.Ordinal);

    /// <summary>
    /// What was typed into the fields of the extensions (<c>&lt;extension&gt;.&lt;key&gt;</c>) as one JSON object for each extension; only declared
    /// <paramref name="fields"/> count. <paramref name="refuse"/> hears of a number that is none.
    /// </summary>
    public static IReadOnlyDictionary<string, JsonElement> Extensions(
        IReadOnlyList<(string ExtensionId, LineFieldDto Field)> fields, IReadOnlyDictionary<string, string?> typed, Action<string> refuse)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(refuse);
        var data = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var extension in fields.GroupBy(f => f.ExtensionId, StringComparer.Ordinal))
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (_, field) in extension)
            {
                var key = extension.Key + "." + field.Key;
                var text = typed.GetValueOrDefault(key)?.Trim();
                switch (field.Type)
                {
                    case LineFieldType.Bool:
                        values[field.Key] = text is "true" or "on";
                        break;
                    case LineFieldType.Number when !string.IsNullOrEmpty(text):
                        if (Read(text, out var valid) is { } number)
                        {
                            values[field.Key] = number;
                        }
                        else if (!valid)
                        {
                            refuse(key);
                        }

                        break;
                    default:
                        if (!string.IsNullOrEmpty(text))
                        {
                            values[field.Key] = text;
                        }

                        break;
                }
            }

            if (values.Count > 0)
            {
                data[extension.Key] = JsonSerializer.SerializeToElement(values);
            }
        }

        return data;
    }

    private static string Sign(string text) => text.StartsWith('-') ? Minus + text[1..] : text;
}
