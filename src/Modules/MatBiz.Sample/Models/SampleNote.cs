namespace MatBiz.Sample.Models;

/// <summary>
/// A note as the module keeps it. Internal like every entity: pages and the API only ever see <c>SampleNoteDto</c>. It holds the keys of its
/// texts, not the texts, so it reads in every language (the module gets a table in K-01).
/// </summary>
internal sealed record SampleNote(long Id, string TitleKey, string TextKey);
