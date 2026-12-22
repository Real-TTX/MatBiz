using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Sample.Data;

namespace MatBiz.Sample.Business;

/// <summary>The business layer of the sample module: what pages and the API call. It speaks DTOs only and asks <see cref="IBizHost"/> who acts.</summary>
public sealed class SampleService
{
    private readonly IBizHost _host;
    private readonly SampleStore _store;

    // The store (later the module's DbContext) is internal, so the constructor is too: the container cannot call an internal constructor by
    // itself, the module registers a factory (SampleServices.AddSampleModule). Nobody outside the module builds the service.
    internal SampleService(IBizHost host, SampleStore store)
    {
        _host = host;
        _store = store;
    }

    /// <summary>The notes, in the language of the one who acts.</summary>
    public async Task<IReadOnlyList<SampleNoteDto>> ListAsync(CancellationToken ct = default)
    {
        var language = _host.Actor.Language;
        var notes = await _store.AllAsync(ct);
        return [.. notes.Select(n => ToDto(n, language))];
    }

    /// <summary>Adds a note from the keys of its texts (catalogue file <c>sample</c>), so it reads in every language.</summary>
    public async Task<SampleNoteDto> AddAsync(string titleKey, string textKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        var note = await _store.AddAsync(titleKey, textKey, ct);
        return ToDto(note, _host.Actor.Language);
    }

    private static SampleNoteDto ToDto(Models.SampleNote note, string language) =>
        new(note.Id, Text.In(language, note.TitleKey), Text.In(language, note.TextKey));
}
