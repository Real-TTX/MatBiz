namespace MatBiz.Contracts.Records;

/// <summary>A kind of record of a module that is on (K-13): what a link, a reference field or the search may point to.</summary>
/// <param name="Type">The type (<c>contacts.contact</c>).</param>
/// <param name="Label">Its name in the language of the one who asks.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="ModuleId">The module that owns it.</param>
public sealed record RecordTypeDto(string Type, string Label, string Icon, string ModuleId);

/// <summary>
/// A record in short (K-13): what a search hit, a suggestion of a reference field and the head of a tab of another module show. The module that
/// owns the kind answers it (<c>IRecordSource</c>); the kernel adds the address.
/// </summary>
/// <param name="Record">The record.</param>
/// <param name="Title">Its title (a name, a number).</param>
/// <param name="Subtitle">One line below it; null for none.</param>
/// <param name="Icon">An icon of the MatUi sprite; null takes the icon of its kind.</param>
/// <param name="Href">The page of the record; null while the kernel has not filled it in (or its module is off).</param>
public sealed record RecordSummaryDto(RecordRef Record, string Title, string? Subtitle = null, string? Icon = null, string? Href = null);

/// <summary>The hits of one kind of record in the search.</summary>
/// <param name="Type">The kind (<c>contacts.contact</c>).</param>
/// <param name="Title">The name of the kind, in the language of the one who searches.</param>
/// <param name="Icon">The icon of the kind.</param>
/// <param name="Items">The hits, as the module found them.</param>
public sealed record SearchGroupDto(string Type, string Title, string Icon, IReadOnlyList<RecordSummaryDto> Items);

/// <summary>The answer of the search over every module.</summary>
/// <param name="Text">What was searched (trimmed); empty when it was too short.</param>
/// <param name="Groups">A group per kind of record with hits, in the order of the modules.</param>
public sealed record SearchResultDto(string Text, IReadOnlyList<SearchGroupDto> Groups)
{
    /// <summary>The answer when nothing was searched.</summary>
    public static SearchResultDto Empty { get; } = new(string.Empty, []);

    /// <summary>How many hits there are in all groups.</summary>
    public int Count => Groups.Sum(g => g.Items.Count);
}

/// <summary>What an action on a record means: the page draws it (never a CSS class in a contract).</summary>
public enum RecordTone
{
    /// <summary>An ordinary action.</summary>
    Neutral = 0,

    /// <summary>The main action of the record.</summary>
    Primary = 1,

    /// <summary>An action that destroys or cannot be undone.</summary>
    Danger = 2,
}

/// <summary>An action another module offers on a record (<c>IRecordActions</c>): a button in the head of its page.</summary>
/// <param name="Key">The key, with the prefix of the module that offers it (<c>stock.book</c>).</param>
/// <param name="Title">The label, in the language of the one who acts.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Href">Where it goes: a page of the module that offers it.</param>
/// <param name="IsPost">A form that posts to <paramref name="Href"/> (with the anti-forgery field) instead of a link.</param>
/// <param name="ConfirmText">The question before it runs; null asks nothing.</param>
/// <param name="Tone">What it means.</param>
public sealed record RecordActionDto(string Key, string Title, string Icon, string Href, bool IsPost = false, string? ConfirmText = null, RecordTone Tone = RecordTone.Neutral);

/// <summary>A tab of a record (<c>IRecordTabs</c>, or the record's own): a page of its own, never a piece loaded into the page.</summary>
/// <param name="Key">The key, with the prefix of the module (<c>stock.levels</c>).</param>
/// <param name="Title">The label, in the language of the one who acts.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Href">The page of the tab.</param>
/// <param name="Count">A number beside the label; null shows none.</param>
public sealed record RecordTabDto(string Key, string Title, string Icon, string Href, int? Count = null);
