using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Payments;

/// <summary>A dunning level of the company.</summary>
/// <param name="Level">Its place, from 1.</param>
/// <param name="Name">Its name: the title of the letter and the state of an invoice.</param>
/// <param name="DaysAfter">The days after the due date for the first level, after the letter before for every other one.</param>
/// <param name="Fee">The fee of its letter.</param>
/// <param name="ChargeInterest">Whether an invoice that gets this level is charged interest (at <c>payments.dunning.interestPercent</c>); in a letter over several levels each by its own.</param>
/// <param name="PaymentDays">The days to pay the letter gives.</param>
/// <param name="MailTemplate">The key of the mail template.</param>
/// <param name="Text">The text of the letter for customers in the language of the company; null for the text of MatBiz, which every other customer gets in their language.</param>
public sealed record DunningLevelDto(int Level, string Name, int DaysAfter, decimal Fee, bool ChargeInterest, int PaymentDays, string MailTemplate, string? Text = null);

/// <summary>The dunning levels of the company with their revision.</summary>
/// <param name="Levels">The levels, the first one first.</param>
/// <param name="Revision">Rises with every change of any level.</param>
public sealed record DunningLevelsDto(IReadOnlyList<DunningLevelDto> Levels, long Revision);

/// <summary>What a dunning run would write, contact by contact; nothing is stored.</summary>
/// <param name="AsOf">The day it is for.</param>
/// <param name="Contacts">One letter each, by name.</param>
public sealed record DunningProposalDto(DateOnly AsOf, IReadOnlyList<DunningCandidateDto> Contacts);

/// <summary>The letter one contact would get.</summary>
public sealed record DunningCandidateDto
{
    /// <summary>The contact; null for invoices written without one (each is a letter of its own).</summary>
    public Guid? ContactAppId { get; init; }

    public string? ContactNumber { get; init; }

    /// <summary>Its name; null without the right to read contacts.</summary>
    public string? ContactName { get; init; }

    public required string Currency { get; init; }

    /// <summary>The level of the letter: the highest its items get.</summary>
    public int Level { get; init; }

    public required string LevelName { get; init; }

    /// <summary>What the letter asks for of the invoices.</summary>
    public decimal Open { get; init; }

    /// <summary>What the company owes the contact and was taken off.</summary>
    public decimal Credit { get; init; }

    public decimal Fee { get; init; }

    public decimal Interest { get; init; }

    /// <summary>Everything the letter asks for.</summary>
    public decimal Total { get; init; }

    /// <summary>The day until which it is to be paid.</summary>
    public DateOnly PayUntil { get; init; }

    public IReadOnlyList<DunningCandidateItemDto> Items { get; init; } = [];
}

/// <summary>An invoice in a dunning letter.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="DocumentAppId">The invoice.</param>
/// <param name="DocumentNumber">Its number.</param>
/// <param name="DocumentDate">Its date.</param>
/// <param name="DueDate">The day it was due.</param>
/// <param name="Level">The level it gets.</param>
/// <param name="LevelName">Its name.</param>
/// <param name="Open">What is asked for of it: what is open less the credit taken off.</param>
/// <param name="Interest">The interest on that.</param>
public sealed record DunningCandidateItemDto(
    Guid ItemId,
    Guid DocumentAppId,
    string? DocumentNumber,
    DateOnly DocumentDate,
    DateOnly DueDate,
    int Level,
    string LevelName,
    decimal Open,
    decimal Interest);

/// <summary>What a person confirmed of a proposal.</summary>
/// <param name="ItemIds">The items to dun. What is no longer due when the run is confirmed is left out and named in the answer.</param>
/// <param name="AsOf">The day of the proposal the person saw; it must be today (null for today).</param>
/// <param name="SendMail">Whether the letters go out by mail where that is possible; else they are only written. Needs the right to read contacts, as sending one letter does.</param>
public sealed record DunningSelection(IReadOnlyList<Guid> ItemIds, DateOnly? AsOf = null, bool SendMail = false);

/// <summary>What a run did.</summary>
/// <param name="Notices">The letters it wrote.</param>
/// <param name="LeftOut">The numbers of the chosen invoices that are no longer due (paid, blocked or dunned in the meantime).</param>
/// <param name="NotSent">How many letters could not go out by mail and are there to print.</param>
public sealed record DunningRunDto(IReadOnlyList<DunningNoticeDto> Notices, IReadOnlyList<string> LeftOut, int NotSent)
{
    /// <summary>Those of <see cref="LeftOut"/> that already have a letter of today: the same run came twice.</summary>
    public IReadOnlyList<string> AlreadyDunned { get; init; } = [];

    /// <summary>The numbers of the chosen invoices whose letter could not be written: they are still due, and the next run takes them again.</summary>
    public IReadOnlyList<string> Failed { get; init; } = [];
}

/// <summary>Where the mail of a letter stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DunningMailState>))]
public enum DunningMailState
{
    /// <summary>No mail was asked for: the letter is there to print.</summary>
    None,

    /// <summary>The mail waits for the way out.</summary>
    Waiting,

    /// <summary>The mail went out.</summary>
    Sent,

    /// <summary>The mail did not go out.</summary>
    Failed,

    /// <summary>Nobody can say whether the mail arrived: it is not sent again by itself.</summary>
    Unclear,
}

/// <summary>A dunning letter in a list.</summary>
public record DunningNoticeDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required string Number { get; init; }

    public Guid? ContactAppId { get; init; }

    /// <summary>The name of the contact; null without the right to read contacts.</summary>
    public string? ContactName { get; init; }

    public DateOnly Date { get; init; }

    public int Level { get; init; }

    public required string LevelName { get; init; }

    public required string Currency { get; init; }

    /// <summary>What it asks for of the invoices.</summary>
    public decimal Open { get; init; }

    public decimal Fee { get; init; }

    public decimal Interest { get; init; }

    public decimal Total { get; init; }

    public DateOnly PayUntil { get; init; }

    /// <summary>Where its mail stands.</summary>
    public DunningMailState Mail { get; init; }

    /// <summary>The address the mail went to; null for none or without the right to read contacts.</summary>
    public string? MailTo { get; init; }
}

/// <summary>A dunning letter with its invoices.</summary>
public sealed record DunningNoticeDetailDto : DunningNoticeDto
{
    /// <summary>What the company owed the contact and was taken off.</summary>
    public decimal Credit { get; init; }

    /// <summary>The invoices it names.</summary>
    public IReadOnlyList<DunningCandidateItemDto> Items { get; init; } = [];

    /// <summary>The address a mail would go to; null when the contact has none or without the right to read contacts.</summary>
    public string? Email { get; init; }

    /// <summary>Why the mail did not go out, or what it waits for; it may name the address, so null without the right to read contacts.</summary>
    public string? MailError { get; init; }

    /// <summary>Whether a mail may be sent now: there is a way for mail, none is on its way, went out or is unclear, and what the letter asks for is still open.</summary>
    public bool CanSend { get; init; }

    /// <summary>Whether a letter of now would ask for less for its invoices (something was paid or credited since then): it is not sent any more, the next run asks for what is open.</summary>
    public bool Changed { get; init; }

    /// <summary>Of a letter that <see cref="Changed"/>: whether no run asks for its invoices again, for they have the last level.</summary>
    public bool IsLast { get; init; }

    /// <summary>Whether the PDF is stored.</summary>
    public bool HasPdf { get; init; }
}

/// <summary>A dunning letter named at an item.</summary>
/// <param name="Id">The letter.</param>
/// <param name="Number">Its number.</param>
/// <param name="Date">Its day.</param>
/// <param name="LevelName">The name of its level.</param>
/// <param name="Mail">Where its mail stands.</param>
public sealed record DunningNoticeRefDto(Guid Id, string Number, DateOnly Date, string LevelName, DunningMailState Mail);

/// <summary>Sends a letter by mail.</summary>
/// <param name="To">The address; null for that of the contact.</param>
public sealed record DunningMailInput(string? To = null);
