using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Documents;

/// <summary>The way a document went to the customer (V-11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DispatchChannel>))]
public enum DispatchChannel
{
    /// <summary>A mail MatBiz sent.</summary>
    Mail = 0,

    /// <summary>A letter, noted by hand.</summary>
    Post = 1,

    /// <summary>Handed over in person, noted by hand.</summary>
    Handover = 2,

    /// <summary>A mail of the client's own mail program, noted by hand or by the client.</summary>
    Client = 3,
}

/// <summary>What became of a dispatch.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DispatchState>))]
public enum DispatchState
{
    /// <summary>The mail waits for its (next) attempt; nothing else is sent meanwhile.</summary>
    Waiting = 0,

    /// <summary>It went out.</summary>
    Sent = 1,

    /// <summary>It did not go out; <see cref="DispatchDto.Error"/> says why.</summary>
    Failed = 2,

    /// <summary>Nobody knows whether the mail arrived: it is never sent again by itself, a person decides.</summary>
    Unclear = 3,
}

/// <summary>A file that goes (or went) with a document: the stored bytes, named by their hash.</summary>
/// <param name="FileName">The name the customer sees (<c>Rechnung-RE-2026-0431.pdf</c>).</param>
/// <param name="ContentType">Its type (<c>application/pdf</c>, <c>application/xml</c>).</param>
/// <param name="Length">Its size in bytes.</param>
/// <param name="Sha256">The hash of its bytes, the same as of the file stored at the issue.</param>
public sealed record DispatchAttachmentDto(string FileName, string ContentType, long Length, string Sha256);

/// <summary>A dispatch of a document: a mail, or a note that it went out another way.</summary>
public sealed record DispatchDto
{
    /// <summary>Its id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The way.</summary>
    public DispatchChannel Channel { get; init; }

    /// <summary>What became of it.</summary>
    public DispatchState State { get; init; }

    /// <summary>The recipients of the mail; null for another way.</summary>
    public string? To { get; init; }

    /// <summary>The copies.</summary>
    public string? Cc { get; init; }

    /// <summary>The subject of the mail.</summary>
    public string? Subject { get; init; }

    /// <summary>The note of the one who noted it by hand.</summary>
    public string? Note { get; init; }

    /// <summary>What went with it.</summary>
    public IReadOnlyList<DispatchAttachmentDto> Attachments { get; init; } = [];

    /// <summary>Why it did not go out (yet), in words.</summary>
    public string? Error { get; init; }

    /// <summary>How often the mail was tried.</summary>
    public int Attempts { get; init; }

    /// <summary>Whether MatBiz sent it by itself (a series of invoices, E-04).</summary>
    public bool IsAutomatic { get; init; }

    /// <summary>The mail in the mail log; null for another way.</summary>
    public Guid? MailId { get; init; }

    /// <summary>The share whose link was in the mail; null for none.</summary>
    public Guid? ShareId { get; init; }

    /// <summary>When it was asked for (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When it went out (UTC); null while it did not.</summary>
    public DateTime? Sent { get; init; }
}

/// <summary>What a mail with a document would be now (<c>GET {id}/mail</c>): recipients, subject and text from the template of its type in the language of the document.</summary>
public sealed record DispatchProposalDto
{
    /// <summary>The document.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>The recipients; null when neither the document nor its contact has an address.</summary>
    public string? To { get; init; }

    /// <summary>The copies (the setting <c>doc.mail.copyTo</c>).</summary>
    public string? Cc { get; init; }

    /// <summary>The subject.</summary>
    public required string Subject { get; init; }

    /// <summary>The text; <c>{Link}</c> in it stands for the link.</summary>
    public required string Body { get; init; }

    /// <summary>The language of the document and of the text.</summary>
    public required string Language { get; init; }

    /// <summary>The files that go with it.</summary>
    public IReadOnlyList<DispatchAttachmentDto> Attachments { get; init; } = [];

    /// <summary>Whether a link can go with it: the installation has a public address.</summary>
    public bool CanLink { get; init; }

    /// <summary>Whether a link goes with it when nobody says otherwise (the setting <c>doc.mail.includeLink</c>).</summary>
    public bool IncludeLink { get; init; }

    /// <summary>Whether mails go out in the company at all.</summary>
    public bool CanMail { get; init; }

    /// <summary>
    /// Whether the mail goes to <see cref="To"/> and <see cref="Cc"/> as they stand here and to nobody else: the paper shows prices the person may not see.
    /// </summary>
    public bool RecipientFixed { get; init; }

    /// <summary>
    /// Which mail with the document this would be: 1 for the first, then a number that grows with every mail and when an earlier one went out after all or may have. Sent
    /// back in <see cref="DispatchInput.Attempt"/> it makes sure that two people or two clicks
    /// never send the same mail twice.
    /// </summary>
    public int Attempt { get; init; }

    /// <summary>
    /// The mail that decides whether another one follows: one that waits (no other one is sent meanwhile), else the newest that went out or is unclear, else the newest that
    /// failed; null when there was none.
    /// </summary>
    public DispatchDto? Last { get; init; }

    /// <summary>The mail that was tried last and did not go out, while <see cref="Last"/> is an earlier one that did or may have; else null.</summary>
    public DispatchDto? Failed { get; init; }
}

/// <summary>A mail with a document (<c>POST {id}/send</c>). What is null is taken from the proposal.</summary>
/// <param name="To">The recipients, separated by comma or semicolon.</param>
/// <param name="Cc">The copies; empty for none.</param>
/// <param name="Subject">The subject; an empty one is refused (<c>required</c>).</param>
/// <param name="Body">The text; <c>{Link}</c> in it stands for the link. An empty one is sent empty.</param>
/// <param name="IncludeLink">Whether a link to the document goes with it; null for the setting of the company.</param>
/// <param name="AttachFiles">Whether the files go with it; without them the link has to.</param>
/// <param name="Attempt">
/// The <see cref="DispatchProposalDto.Attempt"/> the person saw: a mail that was sent meanwhile refuses this one (<c>mail_changed</c>). Null sends only while no
/// mail of the document went out or is unclear (<c>mail_sent</c>, <c>mail_unclear</c>).
/// </param>
public sealed record DispatchInput(
    string? To = null,
    string? Cc = null,
    string? Subject = null,
    string? Body = null,
    bool? IncludeLink = null,
    bool AttachFiles = true,
    int? Attempt = null);

/// <summary>A document that went out another way (<c>POST {id}/sent</c>).</summary>
/// <param name="Channel">The way: <see cref="DispatchChannel.Post"/>, <see cref="DispatchChannel.Handover"/> or <see cref="DispatchChannel.Client"/>.</param>
/// <param name="Note">A note (at most 500 characters); null for none.</param>
public sealed record MarkSentInput(DispatchChannel Channel, string? Note = null);

/// <summary>Where a share stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ShareState>))]
public enum ShareState
{
    /// <summary>There is no such share, or its module is off.</summary>
    Unknown = 0,

    /// <summary>The link shows the document.</summary>
    Active = 1,

    /// <summary>Its days are over.</summary>
    Expired = 2,

    /// <summary>Somebody revoked it.</summary>
    Revoked = 3,

    /// <summary>The document was cancelled meanwhile.</summary>
    Cancelled = 4,
}

/// <summary>A new share of a document (<c>POST {id}/shares</c>).</summary>
/// <param name="Title">The title above the document; null for its type and number.</param>
/// <param name="Message">A message to the reader; null for none.</param>
/// <param name="RecipientName">Who it is for, only seen in the company; null for nobody in particular.</param>
/// <param name="Days">How long it works (1 to 365); null for the setting <c>doc.share.days</c>.</param>
/// <param name="Password">A password the reader has to enter (at least 6 characters); null for none.</param>
public sealed record ShareInput(string? Title = null, string? Message = null, string? RecipientName = null, int? Days = null, string? Password = null);

/// <summary>A share of a document.</summary>
public sealed record ShareDto
{
    /// <summary>Its id (not the token of the link).</summary>
    public required Guid Id { get; init; }

    /// <summary>The document.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>Where it stands.</summary>
    public ShareState State { get; init; }

    /// <summary>The title above the document; null for its type and number.</summary>
    public string? Title { get; init; }

    /// <summary>The message to the reader.</summary>
    public string? Message { get; init; }

    /// <summary>Who it is for.</summary>
    public string? RecipientName { get; init; }

    /// <summary>Whether it asks for a password.</summary>
    public bool HasPassword { get; init; }

    /// <summary>
    /// The link; null for a person without the right to write the type or to see the prices on the paper (whoever has the link reads the document), for a share that does
    /// not work any more and while the installation has no public address.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>When it was made (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>Until when it works (UTC).</summary>
    public DateTime Expires { get; init; }

    /// <summary>When it was revoked (UTC).</summary>
    public DateTime? Revoked { get; init; }

    /// <summary>How often the document was opened with it.</summary>
    public int ViewCount { get; init; }

    /// <summary>When it was opened last (UTC).</summary>
    public DateTime? LastView { get; init; }
}

/// <summary>A share in the list of the company; it never shows the link.</summary>
public sealed record ShareListItem
{
    /// <summary>Its id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The document.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>The name of the type of the document (<c>Rechnung</c>).</summary>
    public required string TypeName { get; init; }

    /// <summary>The number of the document; null when the person may not read its type.</summary>
    public string? Number { get; init; }

    /// <summary>The page of the document; null when the person may not read its type.</summary>
    public string? Href { get; init; }

    /// <summary>Who it is for.</summary>
    public string? RecipientName { get; init; }

    /// <summary>Where it stands.</summary>
    public ShareState State { get; init; }

    /// <summary>Whether it asks for a password.</summary>
    public bool HasPassword { get; init; }

    /// <summary>When it was made (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>Until when it works (UTC).</summary>
    public DateTime Expires { get; init; }

    /// <summary>How often the document was opened with it.</summary>
    public int ViewCount { get; init; }

    /// <summary>When it was opened last (UTC).</summary>
    public DateTime? LastView { get; init; }
}

/// <summary>What a link leads to, for the page without sign-in. Only <see cref="Document"/> names anything of the document.</summary>
public sealed record SharedDocumentDto
{
    /// <summary>What the page gets for a token nobody has.</summary>
    public static SharedDocumentDto Unknown { get; } = new();

    /// <summary>Where the share stands.</summary>
    public ShareState State { get; init; }

    /// <summary>The language of the document, in which the page speaks.</summary>
    public string Language { get; init; } = "de";

    /// <summary>The company that shared it.</summary>
    public string CompanyName { get; init; } = string.Empty;

    /// <summary>Whether the company has a logo.</summary>
    public bool HasLogo { get; init; }

    /// <summary>Whether the reader has to enter the password first.</summary>
    public bool NeedsPassword { get; init; }

    /// <summary>How many minutes the link takes no password after too many wrong ones; null when it takes one.</summary>
    public int? LockedMinutes { get; init; }

    /// <summary>The document; null while the share is not active or the password is missing.</summary>
    public SharedDocumentContentDto? Document { get; init; }
}

/// <summary>The document behind a link: what its paper says at a glance, nothing internal.</summary>
public sealed record SharedDocumentContentDto
{
    /// <summary>The title: the one of the share, else type and number.</summary>
    public required string Title { get; init; }

    /// <summary>The message to the reader.</summary>
    public string? Message { get; init; }

    /// <summary>The date of the document.</summary>
    public required string Date { get; init; }

    /// <summary>The amount to pay or of the offer; null for a type without prices.</summary>
    public string? Amount { get; init; }

    /// <summary>The day it falls due.</summary>
    public string? DueDate { get; init; }

    /// <summary>The day it holds until.</summary>
    public string? ValidUntil { get; init; }

    /// <summary>How many pages the paper has.</summary>
    public int PageCount { get; init; }

    /// <summary>Whether there is the XML of an e-invoice beside the PDF.</summary>
    public bool HasXml { get; init; }
}

/// <summary>The answer to a password.</summary>
/// <param name="Passed">Whether it was right.</param>
/// <param name="LockedMinutes">How many minutes the link takes no password after too many wrong ones; null when it takes one.</param>
/// <param name="Ticket">What the page keeps in a cookie, so that nobody is asked twice; null when it was wrong.</param>
/// <param name="ValidFor">How long the ticket holds.</param>
public sealed record ShareGate(bool Passed, int? LockedMinutes = null, string? Ticket = null, TimeSpan ValidFor = default);

/// <summary>The payload of <see cref="DocumentEvents.Sent"/>; it names no address.</summary>
/// <param name="AppId">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">Its number.</param>
/// <param name="Channel">The way it went.</param>
/// <param name="IsAutomatic">Whether MatBiz sent it by itself.</param>
public sealed record DocumentSentEvent(Guid AppId, string TypeId, string? Number, DispatchChannel Channel, bool IsAutomatic);

/// <summary>The payload of <see cref="DocumentEvents.Shared"/>; it never names the link.</summary>
/// <param name="AppId">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">Its number.</param>
/// <param name="ShareId">The share.</param>
/// <param name="Expires">Until when it works (UTC).</param>
/// <param name="HasPassword">Whether it asks for a password.</param>
public sealed record DocumentSharedEvent(Guid AppId, string TypeId, string? Number, Guid ShareId, DateTime Expires, bool HasPassword);
