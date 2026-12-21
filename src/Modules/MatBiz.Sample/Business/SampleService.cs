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
        return [.. notes.Select(n => new SampleNoteDto(n.Id, Text.In(language, n.TitleKey), Text.In(language, n.TextKey)))];
    }
}
