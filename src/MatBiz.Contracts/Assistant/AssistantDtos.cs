using System.Text.Json.Serialization;
using MatBiz.Contracts.Purchasing;

namespace MatBiz.Contracts.Assistant;

/// <summary>What a proposal of the assistant is for (C-06).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProposalKind>))]
public enum ProposalKind
{
    /// <summary>The text above the lines of a document.</summary>
    DocumentIntro = 0,

    /// <summary>The text below the lines of a document.</summary>
    DocumentClosing = 1,

    /// <summary>The text of one line of a document.</summary>
    LineText = 2,

    /// <summary>The description of an item.</summary>
    ItemDescription = 3,

    /// <summary>The text of a dunning letter.</summary>
    DunningText = 4,

    /// <summary>What was read in an incoming invoice; no text for a field.</summary>
    IncomingInvoice = 5,
}

/// <summary>Where a proposal stands. Decided once, it does not change any more.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProposalStatus>))]
public enum ProposalStatus
{
    /// <summary>Made, nobody has decided.</summary>
    Proposed = 0,

    /// <summary>A person took it into the form.</summary>
    Accepted = 1,

    /// <summary>A person turned it down, or it was of no use.</summary>
    Discarded = 2,
}

/// <summary>How the assistant stands for the one who asks (<c>GET assistant/status</c>).</summary>
/// <param name="Connected">Whether the installation is connected with a service.</param>
/// <param name="Texts">Whether texts can be suggested here: connected, switched on, and the person may.</param>
/// <param name="Documents">Whether invoices can be read here: connected, switched on, and the person may.</param>
/// <param name="UsedToday">How many questions the person asked today.</param>
/// <param name="DailyLimit">How many a person may ask a day.</param>
public sealed record AssistantStatusDto(bool Connected, bool Texts, bool Documents, int UsedToday, int DailyLimit)
{
    /// <summary>The model that is asked; null without a connection.</summary>
    public string? Model { get; init; }

    /// <summary>The host the data go to, only for those who manage the assistant.</summary>
    public string? Host { get; init; }
}

/// <summary>
/// What is on the screen of the one who asks for a text. Nothing else goes to the service, and the assistant looks nothing up. It has no place for a name of a
/// person or a price.
/// </summary>
/// <param name="Kind">Which field the text is for; not <see cref="ProposalKind.IncomingInvoice"/>.</param>
public sealed record TextSuggestionInput(ProposalKind Kind)
{
    /// <summary>The most lines that go along; the others are left out.</summary>
    public const int MostLines = 50;

    /// <summary>The language of the text (<c>de</c>, <c>en</c>); null for the language of the one who asks.</summary>
    public string? Language { get; init; }

    /// <summary>The name of the kind of document (<c>Angebot</c>).</summary>
    public string? DocumentType { get; init; }

    /// <summary>What the text is about: the subject of the document, the name of the item or of the line, the name of the dunning level.</summary>
    public string? Subject { get; init; }

    /// <summary>The lines of the document, without prices.</summary>
    public IReadOnlyList<TextSuggestionLine> Lines { get; init; } = [];

    /// <summary>What stands in the field now.</summary>
    public string? Text { get; init; }

    /// <summary>The kind of record it is for (<c>items.item</c>); null for none.</summary>
    public string? TargetType { get; init; }

    /// <summary>The record it is for; null for none.</summary>
    public Guid? TargetId { get; init; }
}

/// <summary>A line of a document as the assistant sees it.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Quantity">How much; null for a line of text.</param>
/// <param name="Unit">The unit.</param>
public sealed record TextSuggestionLine(string Name, decimal? Quantity = null, string? Unit = null);

/// <summary>A text the assistant suggests. It is saved nowhere but in the history until a person takes it and saves the form.</summary>
/// <param name="Id">The proposal, to accept or discard.</param>
/// <param name="Kind">Which field it is for.</param>
/// <param name="Text">The text: plain, without any markup.</param>
/// <param name="Model">The model that wrote it.</param>
public sealed record TextSuggestionDto(Guid Id, ProposalKind Kind, string Text, string Model);

/// <summary>What was read in a file (<c>POST assistant/suggestions/document</c>).</summary>
/// <param name="Invoice">The invoice; null when nothing could be read, which is no error.</param>
/// <param name="ProposalId">The proposal in the history; null when the file itself said everything and no service was asked.</param>
/// <param name="Model">The model that was asked; null for none.</param>
public sealed record DocumentSuggestionDto(ReadInvoiceDto? Invoice, Guid? ProposalId = null, string? Model = null);

/// <summary>A proposal in the history of the company.</summary>
public sealed record ProposalDto
{
    public required Guid Id { get; init; }

    public ProposalKind Kind { get; init; }

    public ProposalStatus Status { get; init; }

    /// <summary>The kind of record it was made for; null for none.</summary>
    public string? TargetType { get; init; }

    /// <summary>The record it was made for; it may not have been saved.</summary>
    public Guid? TargetId { get; init; }

    /// <summary>The person who asked.</summary>
    public long PersonId { get; init; }

    /// <summary>The name of the person; null when it is no member any more.</summary>
    public string? PersonName { get; init; }

    /// <summary>The model that answered.</summary>
    public required string Model { get; init; }

    public int TokensIn { get; init; }

    public int TokensOut { get; init; }

    /// <summary>The text; null for an invoice.</summary>
    public string? Text { get; init; }

    /// <summary>What was read in an invoice; null for a text, and when nothing could be read.</summary>
    public ReadInvoiceDto? Invoice { get; init; }

    public DateTime CreatedAt { get; init; }

    /// <summary>When it was accepted or discarded.</summary>
    public DateTime? DecidedAt { get; init; }
}

/// <summary>What the history asks for.</summary>
/// <param name="Kind">Only this kind; null for all.</param>
/// <param name="PersonId">Only this person; null for everybody.</param>
public sealed record ProposalQuery(ProposalKind? Kind = null, long? PersonId = null)
{
    public int Page { get; init; } = 1;

    /// <summary>How many on a page; 0 for the usual number.</summary>
    public int PageSize { get; init; }
}

/// <summary>The events of the module assistant, all of version 1.</summary>
public static class AssistantEvents
{
    /// <summary>A person took a proposal into a form (<see cref="ProposalEvent"/>). Whether the form was saved, the event of the record says.</summary>
    public const string ProposalAccepted = "assistant.proposal.accepted";
}

/// <summary>What <see cref="AssistantEvents.ProposalAccepted"/> says; never the text.</summary>
public sealed record ProposalEvent
{
    public required Guid ProposalId { get; init; }

    public ProposalKind Kind { get; init; }

    public string? TargetType { get; init; }

    public Guid? TargetId { get; init; }

    public required string Model { get; init; }
}

/// <summary>The rights of the module.</summary>
public static class AssistantRights
{
    /// <summary>Asking for suggestions and seeing one's own.</summary>
    public const string Use = "assistant.use";

    /// <summary>The settings, and the history of everybody.</summary>
    public const string Manage = "assistant.manage";
}

/// <summary>What a client sees in <c>GET me</c> while the module is on and the installation is connected with a service.</summary>
public static class AssistantFeatures
{
    /// <summary>Texts can be suggested.</summary>
    public const string Texts = "assistant.texts";

    /// <summary>Invoices can be read.</summary>
    public const string Documents = "assistant.documents";
}

/// <summary>The codes of the errors of the assistant.</summary>
public static class AssistantErrors
{
    /// <summary>The installation is connected with no service (409).</summary>
    public const string NotConnected = "assistant_not_connected";

    /// <summary>The person has asked as often as the company allows a day, or the service says it was asked too often (429).</summary>
    public const string Limit = "assistant_limit";

    /// <summary>The service did not answer in time, or not at all.</summary>
    public const string Unreachable = "assistant_unreachable";

    /// <summary>The service answered with an error or with nothing that can be used.</summary>
    public const string Failed = "assistant_failed";

    /// <summary>The proposal was decided the other way already (409).</summary>
    public const string Decided = "assistant_decided";

    /// <summary>The company switched this off (409).</summary>
    public const string Off = "assistant_off";
}
