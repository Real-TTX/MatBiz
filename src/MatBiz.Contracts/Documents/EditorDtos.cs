using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Domain;
using MatBiz.Domain.Tax;

namespace MatBiz.Contracts.Documents;

/// <summary>
/// What the module of a document type hands into a new document of it (V-05): the price mode, how long a quote holds, the texts before and after
/// the lines. Without it a new document is net, without a date of validity and without texts.
/// </summary>
/// <param name="PriceMode">Net or gross prices.</param>
/// <param name="ValidDays">The days a new document holds (<c>ValidUntil</c> = its date plus these days); null for none.</param>
/// <param name="IntroText">The text before the lines.</param>
/// <param name="ClosingText">The text after the lines.</param>
public sealed record DocumentDefaults(PriceMode PriceMode = PriceMode.Net, int? ValidDays = null, string? IntroText = null, string? ClosingText = null)
{
    /// <summary>Net prices, nothing else.</summary>
    public static DocumentDefaults None { get; } = new();

    /// <summary>The fields of the type a new document starts with (W-03: where the goods of an order go); null for none.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Fields { get; init; }
}

/// <summary>The margin of a document (V-05): its net total less quantity times purchase price of its items.</summary>
/// <param name="Net">The net total of the document.</param>
/// <param name="Cost">Quantity times purchase price of every line with an item.</param>
/// <param name="Amount">Net less cost.</param>
/// <param name="Percent">The amount as percent of the net total, one place.</param>
/// <param name="MissingCost">The lines of an item without a known purchase price: left out of <paramref name="Cost"/>, so the margin is too high by their cost.</param>
public sealed record DocumentMarginDto(decimal Net, decimal Cost, decimal Amount, decimal Percent, int MissingCost = 0);

/// <summary>A document in another price mode (<c>POST price-mode</c>).</summary>
/// <param name="Input">The document with the new price mode: lines whose price was the item's now have the item's price in the new mode.</param>
/// <param name="Kept">The lines whose price stayed as it was (typed prices, lines without an item); every line of <see cref="Input"/> has an id.</param>
public sealed record PriceModeResult(DocumentInput Input, IReadOnlyList<Guid> Kept);

/// <summary>What <c>POST prepare</c> starts a new document from: a contact (and its person), or a copy of another document.</summary>
/// <param name="ContactId">The contact whose snapshot, terms and tax case the document takes.</param>
/// <param name="PersonId">The contact person; null takes the main one.</param>
/// <param name="CopyOf">A document of the same type to copy (without number, with today's date).</param>
public sealed record PrepareInput(Guid? ContactId = null, Guid? PersonId = null, Guid? CopyOf = null);

/// <summary>What <c>POST line</c> works out a line from: the document as it is, the item and the quantity.</summary>
/// <param name="Input">The document as it is now (contact, date, price mode).</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">The quantity of the line.</param>
/// <param name="UnitPrice">A price typed by hand: it wins over every other.</param>
public sealed record LineRequest(DocumentInput Input, Guid ItemId, decimal Quantity, decimal? UnitPrice = null);

/// <summary>What <c>POST price-mode</c> switches: the document and the price mode it gets.</summary>
/// <param name="Input">The document as it is now.</param>
/// <param name="PriceMode">The new price mode.</param>
public sealed record PriceModeInput(DocumentInput Input, PriceMode PriceMode);

/// <summary>A field an extension of lines (K-13) adds to a line in the editor: the form names it <c>Input.Lines[i].Ext[&lt;ExtensionId&gt;.&lt;Key&gt;]</c>.</summary>
/// <param name="ExtensionId">The extension; its data lie at the line under this id.</param>
/// <param name="Field">The field with its value.</param>
public sealed record DocumentLineExtensionField(string ExtensionId, Extensions.LineFieldDto Field)
{
    /// <summary>The key of the field in the form and in the problems (<c>&lt;ExtensionId&gt;.&lt;Key&gt;</c>).</summary>
    public string Key => ExtensionId + "." + Field.Key;
}

/// <summary>How specific a price of a source is: a price for the contact wins over one for its group, which wins over one for everybody.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PriceSpecificity>))]
public enum PriceSpecificity
{
    /// <summary>For everybody.</summary>
    General = 0,

    /// <summary>For the price group of the contact.</summary>
    Group = 1,

    /// <summary>For this contact.</summary>
    Contact = 2,
}

/// <summary>What a price source (<see cref="IPriceSource"/>) is asked: the price of an item for a contact, a quantity and a day.</summary>
/// <param name="ContactId">The contact of the document; null for none.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">The quantity of the line.</param>
/// <param name="Day">The day of the document.</param>
/// <param name="PriceMode">Whether the document is net or gross: the price comes in this mode.</param>
/// <param name="Currency">The currency of the document (ISO 4217).</param>
/// <param name="PriceGroup">The price group of the contact; null for none.</param>
public sealed record PriceRequest(Guid? ContactId, Guid ItemId, decimal Quantity, DateOnly Day, PriceMode PriceMode, string Currency, string? PriceGroup = null)
{
    /// <summary>The day whose tax rate counts when a price has to be converted (the last day of supply, <c>SupplyDay.Of</c>); null for <see cref="Day"/>.</summary>
    public DateOnly? SupplyDay { get; init; }
}

/// <summary>A price a source offers for a line.</summary>
/// <param name="Price">The price of one unit in the price mode asked for.</param>
/// <param name="Source">The key of the source (<c>&lt;module&gt;.&lt;name&gt;</c>).</param>
/// <param name="Label">What the editor shows beside the price (<c>Rahmenvertrag 2026</c>), in the language of the one who acts.</param>
/// <param name="Specificity">For the contact, its group or everybody.</param>
public sealed record PriceOffer(decimal Price, string Source, string Label, PriceSpecificity Specificity)
{
    /// <summary>The least quantity the price is for (W-03: a supplier delivers no less): a new line takes at least that; null for none.</summary>
    public decimal? MinQuantity { get; init; }

    /// <summary>What the source knows for the fields of the line (<c>LineFields</c> of the type; W-03: the supplier's number of the item); null for nothing.</summary>
    public IReadOnlyDictionary<string, string>? Fields { get; init; }
}

/// <summary>
/// A source of prices of another module (V-05; E-15 brings the first, contract prices): the document editor asks every source of the modules that
/// are on after the item's own price, and the setting <c>doc.priceRule</c> chooses (the most specific, else the lowest). A module declares one in
/// its manifest with <c>module.PriceSource&lt;T&gt;()</c>.
/// </summary>
public interface IPriceSource
{
    /// <summary>The documents the source has prices for: sales (the default) or purchases. The others never ask it.</summary>
    TaxDirection Direction => TaxDirection.Output;

    /// <summary>The price of <paramref name="request"/>; null when the source has none.</summary>
    Task<PriceOffer?> ResolveAsync(PriceRequest request, CancellationToken ct = default);
}

/// <summary>What happens to one line of a draft (V-05: the page of a line).</summary>
public enum LineChangeKind
{
    /// <summary>A new line (<see cref="LineChange.Line"/>) at <see cref="LineChange.To"/>, else at the end.</summary>
    Add,

    /// <summary>The line <see cref="LineChange.LineId"/> becomes <see cref="LineChange.Line"/> (it keeps its id).</summary>
    Change,

    /// <summary>The line <see cref="LineChange.LineId"/> moves to the place <see cref="LineChange.To"/>.</summary>
    Move,

    /// <summary>The line <see cref="LineChange.LineId"/> goes.</summary>
    Remove,
}

/// <summary>
/// One change of one line of a draft, saved against the revision of the document (<c>IDocumentEditor.ChangeLineAsync</c>): the same checks and
/// totals as saving the whole document, an old revision is a conflict.
/// </summary>
/// <param name="Kind">What happens.</param>
/// <param name="LineId">The line to change, move or remove.</param>
/// <param name="Line">The line to add, or the new state of the line to change.</param>
/// <param name="To">The place (from 0) to add the line at or to move it to; null adds at the end.</param>
public sealed record LineChange(LineChangeKind Kind, Guid? LineId = null, DocumentLineInput? Line = null, int? To = null);

/// <summary>A document whose prices followed a change of its head (<c>IDocumentEditor.FollowPricesAsync</c>).</summary>
/// <param name="Input">The document with the prices that fit now.</param>
/// <param name="Changed">The lines whose price changed.</param>
public sealed record PricesFollowed(DocumentInput Input, IReadOnlyList<Guid> Changed)
{
    /// <summary>The lines whose price was the item's and that have none under the new head (a price of the contact before): they keep it; check them.</summary>
    public IReadOnlyList<Guid> Missing { get; init; } = [];
}
