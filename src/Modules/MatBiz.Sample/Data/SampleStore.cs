using MatBiz.Sample.Models;

namespace MatBiz.Sample.Data;

/// <summary>Where the notes come from: two fixed notes until the module gets its database in K-01. Internal: only the business layer reads it.</summary>
internal sealed class SampleStore
{
    private static readonly IReadOnlyList<SampleNote> Notes =
    [
        new(1, "sample.Note.First.Title", "sample.Note.First.Text"),
        new(2, "sample.Note.Second.Title", "sample.Note.Second.Text"),
    ];

    public Task<IReadOnlyList<SampleNote>> AllAsync(CancellationToken ct = default) => Task.FromResult(Notes);
}
