namespace MatBiz.Contracts.Editions;

/// <summary>What applying a section of an edition does to one entry (K-06 shows it in the preview).</summary>
public enum EditionChangeKind
{
    /// <summary>A module is switched on.</summary>
    SwitchOn = 0,

    /// <summary>Something is created (a value list, a field, a number range).</summary>
    Create = 1,

    /// <summary>A value is set.</summary>
    Set = 2,

    /// <summary>There already, as the edition wants it.</summary>
    Skip = 3,

    /// <summary>The edition names something that does not exist (yet): applying leaves it out.</summary>
    Unavailable = 4,

    /// <summary>Exists, but the edition does not need it.</summary>
    Unused = 5,

    /// <summary>The company has another value of its own: it stays, and <see cref="EditionChangeDto.Value"/> is the one of the company.</summary>
    Keep = 6,
}

/// <summary>One change of a step of an edition (<c>IEditionStep.PreviewAsync</c>); the type is laid out by K-05, used by K-06 and the steps.</summary>
/// <param name="Section">The section of the edition (<c>numbers</c>).</param>
/// <param name="Kind">What happens.</param>
/// <param name="Key">The entry (<c>invoicing.invoice</c>).</param>
/// <param name="Label">The entry in words, in the language of the reader; null to show <paramref name="Key"/>.</param>
/// <param name="Value">The value after applying, when there is one.</param>
public sealed record EditionChangeDto(string Section, EditionChangeKind Kind, string Key, string? Label = null, string? Value = null);
