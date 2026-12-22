using MatBiz.Sample.Models;

namespace MatBiz.Sample.Data;

/// <summary>
/// Where the notes come from: two fixed notes and those added since the start, in memory until the module gets its database in K-01.
/// Internal: only the business layer reads it.
/// </summary>
internal sealed class SampleStore
{
    private readonly Lock _gate = new();

    private readonly List<SampleNote> _notes =
    [
        new(1, "sample.Note.First.Title", "sample.Note.First.Text"),
        new(2, "sample.Note.Second.Title", "sample.Note.Second.Text"),
    ];

    public Task<IReadOnlyList<SampleNote>> AllAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<SampleNote>>([.. _notes]);
        }
    }

    public Task<SampleNote> AddAsync(string titleKey, string textKey, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var note = new SampleNote(_notes.Max(n => n.Id) + 1, titleKey, textKey);
            _notes.Add(note);
            return Task.FromResult(note);
        }
    }
}
