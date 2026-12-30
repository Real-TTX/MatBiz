using System.Globalization;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatBiz.Web.Records;
using MatUi.Razor;

namespace MatBiz.Web.Documents;

/// <summary>A tax line of the totals as the page writes it (<c>19 % USt auf 5.445,38 €</c>).</summary>
/// <param name="Label">What it is.</param>
/// <param name="Amount">The tax.</param>
public sealed record DocumentTaxRow(string Label, string Amount);

/// <summary>
/// The totals of a document as the page and <c>documents.js</c> write them, in the language of the person (V-05, mockup 04): sum of the lines,
/// discount of the document, net, the tax per case and rate, gross (with gross prices: the tax contained), the notes of the tax cases and the
/// cash discount. Every amount comes from <c>IDocuments.CalculateAsync</c>; nothing is worked out here.
/// </summary>
public sealed record DocumentTotalsView
{
    public required string LinesTotal { get; init; }

    /// <summary>The label of the discount of the document; null without one.</summary>
    public string? DiscountLabel { get; init; }

    public string? Discount { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<DocumentTaxRow> Taxes { get; init; }

    public required string Gross { get; init; }

    /// <summary>Whether the prices are gross (the tax is contained, not added).</summary>
    public bool IsGross { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>What the partner rounded the amount to pay by, and what was paid before (W-04); null for none.</summary>
    public string? Rounding { get; init; }

    public string? Prepaid { get; init; }

    /// <summary>What is to be paid, where it is not the total.</summary>
    public string? Payable { get; init; }

    /// <summary>The line of the cash discount; null without one.</summary>
    public string? CashDiscount { get; init; }

    /// <summary>The amount of each line of the document (in the order of its lines).</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>The totals of <paramref name="document"/> in <paramref name="language"/>.</summary>
    public static DocumentTotalsView Of(DocumentDto document, string language)
    {
        ArgumentNullException.ThrowIfNull(document);
        var t = document.Totals;
        string Money(decimal amount) => DocumentFormat.Money(amount, document.Currency, language);
        var gross = document.PriceMode == PriceMode.Gross;
        string? discountLabel = null;
        if (t.Discount != 0m)
        {
            discountLabel = document.DiscountLabel
                ?? (document.DiscountPercent is { } percent
                    ? Text.In(language, "doc.Totals.DiscountPercent", DocumentFormat.Percent(percent, language))
                    : Text.In(language, "doc.Totals.Discount"));
        }

        return new DocumentTotalsView
        {
            LinesTotal = Money(t.LinesTotal),
            DiscountLabel = discountLabel,
            Discount = t.Discount == 0m ? null : Money(-t.Discount),
            Net = Money(t.Net),
            Taxes =
            [
                .. t.TaxLines.Select(l => new DocumentTaxRow(
                    l.Percent == 0m || l.SelfAssessedTax != 0m
                        ? Text.In(language, "doc.Totals.TaxCase", l.Label, Money(l.Net))
                        : Text.In(language, gross ? "doc.Totals.TaxIncluded" : "doc.Totals.Tax", DocumentFormat.Percent(l.Percent, language), Money(l.Net)),
                    Money(l.Tax))),
            ],
            Gross = Money(t.Gross),
            IsGross = gross,
            Notes = [.. document.Notes.Select(n => n.Text)],
            Rounding = document.Stated is { Rounding: not 0m } ? Money(t.Rounding) : null,
            Prepaid = t.Prepaid == 0m ? null : Money(-t.Prepaid),
            Payable = document.Stated is not null && t.Payable != t.Gross ? Money(t.Payable) : null,
            CashDiscount = t.CashDiscount is { } cash
                ? Text.In(language, "doc.Totals.CashDiscount", DocumentFormat.Percent(cash.Percent, language), DocumentFormat.Date(cash.Until, language), Money(cash.Amount), Money(cash.Payable))
                : null,
            Lines = [.. document.Lines.Select(l => l.Kind == DocumentLineKind.Text ? string.Empty : Money(l.Amount))],
        };
    }
}

/// <summary>What <c>_DocumentActions</c> draws: the actions of the state of a document and "Als … übernehmen".</summary>
/// <param name="Document">The stored document.</param>
/// <param name="Href">The view of the document (its handlers <c>Action</c> and <c>Successor</c> are asked there).</param>
/// <param name="Successors">The types it can be taken over into (only for an issued document).</param>
/// <param name="InForm">Inside the form of the editor: buttons that post that form to the view (formaction) instead of forms of their own.</param>
/// <param name="SuccessorHandler">The handler of the view that takes the document over (<c>Successor</c>, or the module's own).</param>
public sealed record DocumentActionsModel(
    DocumentDto Document,
    string Href,
    IReadOnlyList<DocumentTypeDto> Successors,
    bool InForm = false,
    string SuccessorHandler = DocumentViewPage.DefaultSuccessorHandler)
{
    /// <summary>A paper of a partner (W-04) is approved, refused or taken back, never issued: the question names the action.</summary>
    public bool Received { get; init; }
}

/// <summary>The contact as its card in the head of the editor shows it.</summary>
/// <param name="Id">The contact.</param>
/// <param name="Name">Its name.</param>
/// <param name="Lines">Number, address and the like, one per line.</param>
public sealed record DocumentContactCard(Guid Id, string Name, IReadOnlyList<string> Lines);

/// <summary>What the partials of the editor draw (<c>_DocumentEditor</c>, <c>_DocumentHead</c>, <c>_DocumentLines</c>, <c>_DocumentTotals</c>, <c>_DocumentSide</c>).</summary>
public sealed class DocumentEditorView
{
    /// <summary>Whether the head has the currency as a choice: what is bought is in the currency of the supplier; what is sold in that of the company (W-03).</summary>
    public static bool ChoosesCurrency(DocumentTypeDto type) => type is { Direction: MatBiz.Domain.Tax.TaxDirection.Input, ShowPrices: true };

    /// <summary>The document type.</summary>
    public required DocumentTypeDto Type { get; init; }

    /// <summary>The form as it is (posted or drawn from the document).</summary>
    public required DocumentForm Form { get; init; }

    /// <summary>The stored document (number, state, actions); null for a new one.</summary>
    public DocumentDto? Stored { get; init; }

    /// <summary>What the form gives now, worked out by the core (amounts, totals, problems).</summary>
    public required DocumentDto Calculated { get; init; }

    /// <summary>
    /// Whether the document takes another one back (V-09): the core keeps contact, prices, tax and discount of the original, so the page only offers
    /// date, texts and the quantities, and no further line.
    /// </summary>
    public bool IsCounter => Stored is { Kind: not DocumentKind.Regular };

    /// <summary>The totals of <see cref="Calculated"/> as text.</summary>
    public required DocumentTotalsView Totals { get; init; }

    /// <summary>The language of the person.</summary>
    public required string Language { get; init; }

    /// <summary>The address of this page (<c>/sample/Notes/Edit</c>), the handlers are asked there.</summary>
    public required string Href { get; init; }

    /// <summary>The address of the list of the type.</summary>
    public required string ListHref { get; init; }

    /// <summary>The tax cases of the profile in the direction of the type (the suggestion marked).</summary>
    public IReadOnlyList<Choice> TaxCases { get; init; } = [];

    /// <summary>Whether the chosen tax case needs a reason of exemption.</summary>
    public bool NeedsExemptionReason { get; init; }

    /// <summary>The payment terms of the company (and "other" for the days typed).</summary>
    public IReadOnlyList<Choice> Terms { get; init; } = [];

    /// <summary>Whether contacts can be chosen (the module <c>contacts</c> is on); else name and address are free fields.</summary>
    public bool ContactsAvailable { get; init; }

    /// <summary>Whether items can be chosen (the module <c>items</c> is on).</summary>
    public bool ItemsAvailable { get; init; }

    /// <summary>The card of the chosen contact; null for none.</summary>
    public DocumentContactCard? Card { get; init; }

    /// <summary>The persons of the chosen contact (an empty choice: the main one).</summary>
    public IReadOnlyList<Choice> Persons { get; init; } = [];

    /// <summary>The addresses of the chosen contact (<c>main</c> and the further ones).</summary>
    public IReadOnlyList<Choice> Addresses { get; init; } = [];

    /// <summary>The problems of each line (by its id), for the table: the page of the line shows them at their fields.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<string>> LineProblems { get; init; } = new Dictionary<Guid, IReadOnlyList<string>>();

    /// <summary>The choices of the fields of the type that are no free text, by their key (<see cref="DocumentPageModel.FieldChoicesAsync"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> FieldChoices { get; init; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>The choices of the fields of the lines that are no free text, by their key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> LineChoices { get; init; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>The chosen values of a line (its cost category) in words; null for none.</summary>
    public string? ChosenOf(DocumentLineDto line) => DocumentDetailsView.ChosenOf(Type, LineChoices, line);

    /// <summary>What the module notes at a line (by its id): it stops nothing.</summary>
    public IReadOnlyDictionary<Guid, string> LineNotes { get; init; } = new Dictionary<Guid, string>();

    /// <summary>The page of the lines of the type (<c>/sample/Notes/Line</c>).</summary>
    public required string LinePage { get; init; }

    /// <summary>The margin; null without the right or without items.</summary>
    public DocumentMarginDto? Margin { get; init; }

    /// <summary>What the margin misses ("1 Position ohne Einkaufspreis"); null when it misses nothing.</summary>
    public string? MarginMissing { get; init; }

    /// <summary>The line the focus goes to after it was moved (its button), or that was opened last; null for none.</summary>
    public Guid? FocusLine { get; set; }

    /// <summary>The name of the column of the unit price; null for "Einzelpreis".</summary>
    public string? UnitPriceLabel { get; init; }

    /// <summary>A new document posted again under the key of a draft that was changed since: that draft (the page links to it; nothing was stored).</summary>
    public Guid? Taken { get; set; }

    /// <summary>The sentence of a copy whose original was made from other documents: it is not tied to them; null for every other form.</summary>
    public string? CopyNote { get; init; }

    /// <summary>The page is drawn from a post that stored nothing: leaving it asks first (documents.js).</summary>
    public bool Unsaved { get; set; }

    /// <summary>The types a document of this one can be taken over into ("Als … übernehmen").</summary>
    public IReadOnlyList<DocumentTypeDto> Successors { get; init; } = [];

    /// <summary>The history of the stored document; null for a new one.</summary>
    public PageResult<AuditEntryDto>? History { get; init; }

    /// <summary>Whether the side shows the pages of the saved draft ("Vorschau", V-07's <c>/doc/File</c>).</summary>
    public bool ShowPreview { get; set; }

    /// <summary>Whether the person may write documents of the type (else the page shows the view).</summary>
    public bool CanWrite => Type.CanWrite;

    /// <summary>The page of the line <paramref name="line"/> of the stored document.</summary>
    public string LineHref(Guid line) => LinePage + "?id=" + Stored?.Id + "&line=" + line;

    /// <summary>The amount of the line <paramref name="index"/> of <see cref="Calculated"/>; empty for a line of text.</summary>
    public string AmountOf(int index) => index < Totals.Lines.Count ? Totals.Lines[index] : string.Empty;

    /// <summary>A number in the language of the person.</summary>
    public string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A card a module adds to the side of the view of its documents (<see cref="DocumentViewPage.PanelAsync"/>, V-09).</summary>
/// <param name="Partial">The partial that draws it.</param>
/// <param name="Model">Its model.</param>
public sealed record DocumentPanel(string Partial, object Model);

/// <summary>What a module says of a line in the view of its documents (<see cref="DocumentViewPage.LineMarksAsync"/>, W-04: how it fits the order).</summary>
/// <param name="Text">What it says.</param>
/// <param name="Tone">How good that is.</param>
/// <param name="More">What belongs to it (the number of the order); null for nothing.</param>
/// <param name="Href">The page where it is changed; null when it cannot be.</param>
/// <param name="Label">What the link says.</param>
public sealed record DocumentLineMark(string Text, DocumentTone Tone, string? More = null, string? Href = null, string? Label = null);

/// <summary>What the view of a document draws (<c>_DocumentView</c>, <c>_DocumentChain</c>, <c>_DocumentActions</c>).</summary>
public sealed class DocumentDetailsView
{
    public required DocumentTypeDto Type { get; init; }

    public required DocumentDto Document { get; init; }

    public required DocumentTotalsView Totals { get; init; }

    public required DocumentChainDto Chain { get; init; }

    /// <summary>The document types by id (names and pages of the chain).</summary>
    public required IReadOnlyDictionary<string, DocumentTypeDto> Types { get; init; }

    public required string Language { get; init; }

    /// <summary>The country of the company that writes the document: an address there does not name it.</summary>
    public required string? HomeCountry { get; init; }

    /// <summary>The address of this page (<c>/sample/Notes/Details?id=…</c>).</summary>
    public required string Href { get; init; }

    public required string ListHref { get; init; }

    /// <summary>The address of the editor of the type.</summary>
    public required string EditHref { get; init; }

    /// <summary>The types the document can be taken over into now: something is still open for them.</summary>
    public IReadOnlyList<DocumentTypeDto> Successors { get; init; } = [];

    /// <summary>The handler that takes it over (<see cref="DocumentViewPage.SuccessorHandler"/>).</summary>
    public string SuccessorHandler { get; init; } = DocumentViewPage.DefaultSuccessorHandler;

    /// <summary>The choices of the fields of the type that are no free text, by their key (<see cref="DocumentPageModel.FieldChoicesAsync"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> FieldChoices { get; init; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>The attachments of the record, on its tab (<c>?tab=attachments</c>); null on the page of the document.</summary>
    public AttachmentsView? Attachments { get; init; }

    public PageResult<AuditEntryDto>? History { get; init; }

    public IReadOnlyList<RecordActionDto> RecordActions { get; init; } = [];

    /// <summary>What the module adds to the side (V-09: what is open of an invoice); null for nothing.</summary>
    public DocumentPanel? Panel { get; init; }

    /// <summary>What the module puts before the head (W-04: what the checks of an invoice of a supplier found); it says the problems of the document itself.</summary>
    public DocumentPanel? Lead { get; init; }

    /// <summary>What the module says of a line, by its id.</summary>
    public IReadOnlyDictionary<Guid, DocumentLineMark> LineMarks { get; init; } = new Dictionary<Guid, DocumentLineMark>();

    /// <summary>The choices of the fields of the lines that are no free text, by their key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> LineChoices { get; init; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>Where the file is that a paper of a partner came in with (W-04); null for none. Such a type has no PDF of the company.</summary>
    public string? OriginalHref { get; init; }

    /// <summary>The last dispatch of the document in one line (V-11); null for none.</summary>
    public string? Dispatch { get; init; }

    /// <summary>Whether the first page of the paper stands below the lines.</summary>
    public bool ShowsPaper { get; init; }

    public RecordTabsModel? Tabs { get; init; }

    /// <summary>The page of a document of the chain; null when its type has no pages.</summary>
    public string? HrefOf(DocumentChainItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Types.TryGetValue(item.TypeId, out var type) && type.PagePath is { } path ? path + "/Details?id=" + item.Id : null;
    }

    /// <summary>The name of the type of a document of the chain.</summary>
    public string TypeName(string typeId) => Types.TryGetValue(typeId, out var type) ? type.Name : typeId;

    /// <summary>The payment term in words, for a type whose documents do not fall due themselves ("14 Tage netto, 2 % Skonto in 7 Tagen").</summary>
    public string TermText() => Document switch
    {
        { PaymentTermDays: 0 } => Text.In(Language, "doc.View.Term.Now"),
        { CashDiscountPercent: > 0m } d => Text.In(Language, "doc.View.Term.Cash", d.PaymentTermDays, DocumentFormat.PercentSign(d.CashDiscountPercent, Language), d.CashDiscountDays),
        _ => Text.In(Language, "doc.View.Term", Document.PaymentTermDays),
    };

    /// <summary>The chosen values of a line (its cost category) in words; null for none.</summary>
    public string? ChosenOf(DocumentLineDto line) => ChosenOf(Type, LineChoices, line);

    internal static string? ChosenOf(DocumentTypeDto type, IReadOnlyDictionary<string, IReadOnlyList<Choice>> choices, DocumentLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var chosen = type.LineFields.Where(f => f.Lookup is not null && line.Fields.ContainsKey(f.Key))
            .Select(f => choices.GetValueOrDefault(f.Key)?.FirstOrDefault(c => c.Value == line.Fields[f.Key].ToString())?.Label)
            .Where(l => !string.IsNullOrEmpty(l)).ToList();
        return chosen.Count == 0 ? null : string.Join(" \u00b7 ", chosen);
    }

    /// <summary>The value of a field of the head for people: a date and a number in their language, yes or no.</summary>
    public string FieldText(DocumentFieldDto field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var value = Document.Fields[field.Key];
        if (FieldChoices.TryGetValue(field.Key, out var choices))
        {
            return choices.FirstOrDefault(c => c.Value == value.ToString())?.Label ?? "\u2013";
        }

        return (field.Type, value.ValueKind) switch
        {
            (DocumentFieldType.Date, System.Text.Json.JsonValueKind.String) when DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) =>
                DocumentFormat.Date(date, Language),
            (DocumentFieldType.Number, System.Text.Json.JsonValueKind.Number) => DocumentFormat.Number(value.GetDecimal(), Language),
            (DocumentFieldType.Bool, System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) => Text.In(Language, value.GetBoolean() ? "doc.View.Yes" : "doc.View.No"),
            _ => value.ToString(),
        };
    }
}

/// <summary>What the page of a line draws (<c>_DocumentLineEditor</c>, V-05): its fields, the choices, the amount, the buttons.</summary>
public sealed class DocumentLineView
{
    /// <summary>The page is drawn from a post that stored nothing: leaving it asks first (documents.js).</summary>
    public bool Unsaved { get; set; }

    /// <summary>The name of the field of the unit price; null for "Einzelpreis".</summary>
    public string? UnitPriceLabel { get; init; }

    /// <summary>The document type.</summary>
    public required DocumentTypeDto Type { get; init; }

    /// <summary>The stored draft the line belongs to.</summary>
    public required DocumentDto Document { get; init; }

    /// <summary>The line as it is (posted or drawn from the document).</summary>
    public required DocumentLineForm Form { get; init; }

    /// <summary>The line; null for a new one.</summary>
    public Guid? LineId { get; init; }

    /// <summary>The place of the line in the document (from 1) and how many there are; a new line comes last.</summary>
    public required int Position { get; init; }

    /// <summary>What a new line is: <c>item</c> or <c>text</c>; null for a stored one.</summary>
    public string? New { get; init; }

    /// <summary>The revision of the document the page was drawn from.</summary>
    public required long Revision { get; init; }

    /// <summary>The language of the person.</summary>
    public required string Language { get; init; }

    /// <summary>The address of this page (<c>/sample/Notes/Line</c>), the handlers are asked there.</summary>
    public required string Href { get; init; }

    /// <summary>The page of the document (<c>/sample/Notes/Edit?id=…</c>).</summary>
    public required string DocumentHref { get; init; }

    /// <summary>The list of the type.</summary>
    public required string ListHref { get; init; }

    /// <summary>The amount of the line as the core works it out; empty for a line of text.</summary>
    public string Amount { get; init; } = string.Empty;

    /// <summary>The price of one unit as stored or read (a line that takes another one back shows it only).</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The unit as stored: a line that only shows it does not post it, so the form of a refused save has none.</summary>
    public string? Unit { get; init; }

    /// <summary>Whether the document takes another one back: its lines have text and quantity only (V-09).</summary>
    public bool IsCounter => Document.Kind != DocumentKind.Regular;

    /// <summary>The line after this one, on a document whose lines come from another one (W-02): "Speichern und nächste" opens it. Null after the last.</summary>
    public Guid? NextLine { get; init; }

    /// <summary>Whether "Speichern und nächste" leads somewhere: to a new line, or to the next one of the document it was made from.</summary>
    public bool HasNext => !IsCounter && (!Type.OnlyFromSource || NextLine is not null);

    /// <summary>Where the price came from (a special price, a source, the person); null for the sales price or without a price.</summary>
    public string? PriceHint { get; init; }

    /// <summary>The cases a line may have of its own (with an empty choice: the document's).</summary>
    public IReadOnlyList<Choice> TaxCases { get; init; } = [];

    /// <summary>The rate classes with the rate at the date of supply (<c>19 %</c>).</summary>
    public IReadOnlyList<Choice> RateClasses { get; init; } = [];

    /// <summary>The choices of the fields of the type that are no free text (a value list), by their key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> FieldChoices { get; init; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>The fields of the extensions of lines (K-13).</summary>
    public IReadOnlyList<DocumentLineExtensionField> Extensions { get; init; } = [];

    /// <summary>Whether items can be chosen (the module <c>items</c> is on).</summary>
    public bool ItemsAvailable { get; init; }

    /// <summary>The name of the chosen item (the picker shows it before anything was asked).</summary>
    public string? ItemLabel { get; init; }

    /// <summary>Whether it is a line of text.</summary>
    public bool IsText => Form.IsText;

    /// <summary>Whether the focus goes to the first field (a new line, or after "Speichern und nächste").</summary>
    public bool Focus => LineId is null;
}
