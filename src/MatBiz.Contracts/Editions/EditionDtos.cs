using MatBiz.Contracts.Modules;

namespace MatBiz.Contracts.Editions;

/// <summary>An industry (edition) of the installation as the actor's company sees it (K-06).</summary>
/// <param name="Id">The id (<c>handel</c>).</param>
/// <param name="Name">The name in the language of the reader.</param>
/// <param name="Text">The short text in the language of the reader.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Order">The place among the industries: lower first.</param>
/// <param name="Version">The version of the file; it rises with every change.</param>
/// <param name="IsCurrent">Whether it is the company's industry now.</param>
public sealed record EditionDto(string Id, string Name, string Text, string Icon, int Order, int Version, bool IsCurrent);

/// <summary>The industry a company chose (the row <c>kernel.CompanyEdition</c>).</summary>
/// <param name="Id">The id of the industry; empty for "own choice".</param>
/// <param name="Name">Its name in the language of the reader ("Eigene Auswahl" for own choice).</param>
/// <param name="Version">The version of the file when it was applied.</param>
/// <param name="AppliedDate">When it was applied (UTC).</param>
/// <param name="IsOwnChoice">Whether the company chose no industry.</param>
/// <param name="IsKnown">Whether the installation still has the industry (false when its file is gone).</param>
public sealed record CompanyEditionDto(string Id, string Name, int Version, DateTime AppliedDate, bool IsOwnChoice, bool IsKnown);

/// <summary>One section of a preview: what applying it would do.</summary>
/// <param name="Section">The section of the file (<c>modules</c>, <c>numbers</c> …).</param>
/// <param name="Title">The section in words, in the language of the reader.</param>
/// <param name="IsApplied">Whether a step applies the section; false: "not applied yet" (the package that owns it has not come yet).</param>
/// <param name="Changes">What applying does to each entry, in the order of the file.</param>
public sealed record EditionSectionDto(string Section, string Title, bool IsApplied, IReadOnlyList<EditionChangeDto> Changes);

/// <summary>What applying an industry (or "own choice") to the actor's company would do.</summary>
/// <param name="Id">The industry; empty for own choice.</param>
/// <param name="Name">Its name in the language of the reader.</param>
/// <param name="Text">Its short text.</param>
/// <param name="Icon">Its icon.</param>
/// <param name="IsCurrent">Whether it is the company's industry already.</param>
/// <param name="Sections">The sections in the order they are applied.</param>
public sealed record EditionPreviewDto(string Id, string Name, string Text, string Icon, bool IsCurrent, IReadOnlyList<EditionSectionDto> Sections)
{
    /// <summary>Every change of every section.</summary>
    public IEnumerable<EditionChangeDto> Changes => Sections.SelectMany(s => s.Changes);
}

/// <summary>Something applying could not do.</summary>
/// <param name="Section">The section.</param>
/// <param name="Key">The entry; null for the whole section.</param>
/// <param name="Message">Why, in the language of the reader.</param>
public sealed record EditionProblemDto(string Section, string? Key, string Message);

/// <summary>What applying an industry did.</summary>
/// <param name="Id">The industry; empty for own choice.</param>
/// <param name="Version">The version of the file that was applied.</param>
/// <param name="Changes">What was done (the preview of the moment it was applied, without what was skipped).</param>
/// <param name="Problems">What could not be done; the rest stays done.</param>
public sealed record EditionResultDto(string Id, int Version, IReadOnlyList<EditionChangeDto> Changes, IReadOnlyList<EditionProblemDto> Problems)
{
    /// <summary>Whether everything went through.</summary>
    public bool Succeeded => Problems.Count == 0;
}

/// <summary>A module as the page "Module" shows it (K-06).</summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name in the language of the reader.</param>
/// <param name="Description">The description.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Tier">Core module or extension.</param>
/// <param name="Area">The area of the menu.</param>
/// <param name="IsOn">Whether it is on in the company.</param>
/// <param name="LockedBy">The names of the modules that are on and require it: while there is one, it cannot be switched off.</param>
/// <param name="Requires">The names of the modules it requires.</param>
/// <param name="Missing">The ids of the modules it requires (and theirs) that are off: switching on takes them along.</param>
/// <param name="MissingNames">The names of <paramref name="Missing"/>.</param>
/// <param name="IsRecommended">Whether the company's industry recommends it.</param>
/// <param name="HasSettings">Whether it has settings of the company (<c>/Settings/Module?id=…</c>).</param>
public sealed record ModuleCardDto(
    string Id,
    string Name,
    string Description,
    string Icon,
    ModuleTier Tier,
    ModuleArea Area,
    bool IsOn,
    IReadOnlyList<string> LockedBy,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> MissingNames,
    bool IsRecommended,
    bool HasSettings);
