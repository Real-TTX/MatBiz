using System.Text.Json;

namespace MatBiz.Contracts.Extensions;

/// <summary>Where a line of a document stands (K-13): what decides whether an extension of lines applies.</summary>
/// <param name="DocumentType">The kind of document (<c>sales.invoice</c>, <c>purchase.order</c>).</param>
/// <param name="MovesGoods">Whether the document moves goods (a delivery note, a goods receipt).</param>
public sealed record LineScope(string DocumentType, bool MovesGoods);

/// <summary>A line of a document as an extension sees it. Narrow on purpose: V-04 adds fields when it needs more, the existing ones stay.</summary>
/// <param name="DocumentType">The kind of document.</param>
/// <param name="DocumentId">The document (its <c>AppId</c>).</param>
/// <param name="LineId">The line (its <c>AppId</c>).</param>
/// <param name="ItemId">The item of the line; null for a line of text.</param>
/// <param name="Quantity">The quantity.</param>
public sealed record LineContext(string DocumentType, Guid DocumentId, Guid LineId, Guid? ItemId, decimal Quantity)
{
    /// <summary>The language of the document while its line is printed (E-01); null while it is edited or checked.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// The data of every extension that prints at the line, by its id (E-02): what another one says already need not stand there twice. Null while it is edited or checked.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement>? Printed { get; init; }

    /// <summary>The location the goods come to or leave, where somebody chose it (a booking by hand, E-02); null where the stock decides it later.</summary>
    public Guid? LocationId { get; init; }
}

/// <summary>When the data of a line are checked.</summary>
public enum LineStage
{
    /// <summary>Saving a draft: an extension lets through what is not complete yet.</summary>
    Draft = 0,

    /// <summary>Finalising or booking: an extension may refuse what it let pass in a draft.</summary>
    Commit = 1,
}

/// <summary>How a field of an extension is entered.</summary>
public enum LineFieldType
{
    /// <summary>One line of text.</summary>
    Text = 0,

    /// <summary>A number.</summary>
    Number = 1,

    /// <summary>A date (<c>yyyy-MM-dd</c>).</summary>
    Date = 2,

    /// <summary>Yes or no.</summary>
    Bool = 3,

    /// <summary>One of <see cref="LineFieldDto.Options"/>.</summary>
    Select = 4,

    /// <summary>Only shown, never entered: the extension knows it itself (E-01: the condition of a used piece).</summary>
    Info = 5,

    /// <summary>Text of several lines, one value in each (E-02: the serial numbers a scanner types).</summary>
    Lines = 6,
}

/// <summary>A choice of a field of an extension.</summary>
/// <param name="Value">What is stored.</param>
/// <param name="Label">What is shown.</param>
public sealed record LineFieldOptionDto(string Value, string Label);

/// <summary>A field an extension adds to a line (a serial number, a batch, a lot).</summary>
/// <param name="Key">The key within the extension; the form names it <c>ext.&lt;Id&gt;.&lt;Key&gt;</c>.</param>
/// <param name="Title">The label, in the language of the one who acts.</param>
/// <param name="Type">How it is entered.</param>
/// <param name="Value">The current value as text; null for none.</param>
/// <param name="Options">The choices of a <see cref="LineFieldType.Select"/>; empty otherwise.</param>
/// <param name="Required">Whether it must be filled before the document is finalised.</param>
public sealed record LineFieldDto(string Key, string Title, LineFieldType Type, string? Value, IReadOnlyList<LineFieldOptionDto> Options, bool Required = false)
{
    /// <summary>What to do, in one short sentence below the field (E-02); null for none.</summary>
    public string? Hint { get; init; }

    /// <summary>Whether the field takes the whole width of the form (E-02): what follows begins a new row.</summary>
    public bool Wide { get; init; }
}

/// <summary>What was wrong with a field: a key of the text catalogue and its values.</summary>
/// <param name="TextKey">The key of the message.</param>
/// <param name="Args">The values of its placeholders.</param>
public sealed record LineFieldError(string TextKey, IReadOnlyList<string> Args)
{
    /// <summary>The fixed code of the problem at a document (<c>tracking_incomplete</c>, E-02); null for the name of the field.</summary>
    public string? Code { get; init; }
}

/// <summary>What one extension says about the data of a line: the cleaned data to keep, or errors by the key of its field.</summary>
/// <param name="Data">The data to keep under the extension's id; null keeps nothing.</param>
/// <param name="Errors">The errors by the key of the field (empty key: the extension as a whole); empty when all is well.</param>
public sealed record LineExtensionResult(JsonElement? Data, IReadOnlyDictionary<string, LineFieldError> Errors)
{
    /// <summary>No field has an error.</summary>
    public bool Succeeded => Errors.Count == 0;

    /// <summary>All is well: keep <paramref name="data"/>.</summary>
    public static LineExtensionResult Ok(JsonElement? data) => new(data, new Dictionary<string, LineFieldError>(StringComparer.Ordinal));

    /// <summary>The field <paramref name="key"/> is wrong.</summary>
    public static LineExtensionResult Fail(string key, string textKey, params string[] args) =>
        new(null, new Dictionary<string, LineFieldError>(StringComparer.Ordinal) { [key] = new LineFieldError(textKey, args) });
}

/// <summary>What every extension that applies says about a line (<c>ILineExtensions.ValidateAllAsync</c>).</summary>
/// <param name="Data">The data to keep, by the id of the extension (data of extensions that do not apply, or whose module is off, stay as they came).</param>
/// <param name="Errors">The errors by the name of the field in a form: <c>ext.&lt;Id&gt;.&lt;Key&gt;</c> (<c>ext.&lt;Id&gt;</c> for the extension as a whole).</param>
public sealed record LineExtensionsResult(IReadOnlyDictionary<string, JsonElement> Data, IReadOnlyDictionary<string, LineFieldError> Errors)
{
    /// <summary>The prefix of the name of a field of an extension in a form.</summary>
    public const string Prefix = "ext.";

    /// <summary>No extension refused.</summary>
    public bool Succeeded => Errors.Count == 0;
}
