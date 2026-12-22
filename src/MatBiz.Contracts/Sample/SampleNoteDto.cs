namespace MatBiz.Contracts.Sample;

/// <summary>A note of the sample module, as pages and the API see it.</summary>
/// <param name="Id">The id of the note (its <c>AppId</c>).</param>
/// <param name="Title">The title.</param>
/// <param name="Body">The text.</param>
/// <param name="Revision">The revision: give it back when saving, a newer one in the meantime is a conflict.</param>
public sealed record SampleNoteDto(Guid Id, string Title, string Body, long Revision)
{
    /// <summary>When the note was created (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the note last changed (UTC).</summary>
    public DateTime Updated { get; init; }
}

/// <summary>What a page or a client sends to save a note.</summary>
/// <param name="Id">The note to change; null for a new one.</param>
/// <param name="Title">The title (required, at most 200 characters).</param>
/// <param name="Body">The text.</param>
public sealed record SampleNoteInput(Guid? Id, string Title, string? Body);
