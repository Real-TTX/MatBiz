namespace MatBiz.Contracts.Sample;

/// <summary>A note of the sample module, as pages and the API see it.</summary>
/// <param name="Id">The id of the note.</param>
/// <param name="Title">The title, in the language of the one who asks.</param>
/// <param name="Text">The text, in the language of the one who asks.</param>
public sealed record SampleNoteDto(long Id, string Title, string Text);
