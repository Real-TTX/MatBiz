using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Records;

/// <summary>
/// Where a record of any module lives (K-13): its page from the manifest of the module that declared its kind (<c>RecordType(…)</c>), and the
/// record in short from that module's <see cref="IRecordSource"/>. Everything here is for the company of <c>IBizHost.Actor</c>: a kind whose
/// module is off there is unknown. Notifications, mails, reference fields and the desktop client point to a record through this (or through
/// the page <c>/Open/{type}/{id}</c>) without knowing the addresses of the modules.
/// </summary>
public interface IRecordLinks
{
    /// <summary>The page of <paramref name="record"/>; null when its kind is unknown or its module is off.</summary>
    string? HrefOf(RecordRef record);

    /// <summary>
    /// The record in short, with its page; null when its kind is unknown or its module is off, when the one who acts may not read the kind, or
    /// when the company has no such record.
    /// </summary>
    Task<RecordSummaryDto?> FindAsync(RecordRef record, CancellationToken ct = default);

    /// <summary>The kinds of record of the modules that are on, in the order of the modules, named in the language of the one who acts.</summary>
    IReadOnlyList<RecordTypeDto> Types();

    /// <summary>The kind <paramref name="type"/> while its module is on; null otherwise.</summary>
    RecordTypeDto? TypeOf(string? type);

    /// <summary>Whether records of the kind <paramref name="type"/> are for a contact (<see cref="IRecordContacts"/>), also while their module is off; false for a document.</summary>
    bool IsForContact(string? type);

    /// <summary>
    /// The contacts of the records <paramref name="ids"/> of a kind; empty when nobody answers the kind or its module is off. It checks no right: whoever shows them checks
    /// the one to read the records.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, RecordContact>> ContactsAsync(string? type, IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

/// <summary>
/// The kinds of record and their sources in the scope of one call (shared by <see cref="RecordLinks"/> and <see cref="SourceSearch"/>): the
/// sources are made once per company and kept for the scope.
/// </summary>
internal sealed class RecordSources(IBizHost host, IModules modules, IServiceProvider services)
{
    private readonly Dictionary<(long? Company, string Type), IRecordSource?> _sources = [];

    public BizActor Actor => host.Actor;

    /// <summary>The kinds of the modules that are on, ordered.</summary>
    public IReadOnlyList<RecordTypeDefinition> Definitions() =>
        RecordParts.Of<RecordTypeDefinition>(modules, host.Actor.CompanyId, d => d.ModuleId);

    /// <summary>The kind <paramref name="type"/> while its module is on.</summary>
    public RecordTypeDefinition? Definition(string? type) =>
        type is null ? null : modules.Contributions<RecordTypeDefinition>(host.Actor.CompanyId).FirstOrDefault(d => d.Type == type);

    /// <summary>Whether the one who acts may read records of <paramref name="definition"/>.</summary>
    public bool MayRead(RecordTypeDefinition definition) => definition.Right is not { } right || host.Actor.Has(right);

    /// <summary>The source of <paramref name="definition"/>: one of its own module that answers its kind; null when the module brings none.</summary>
    public IRecordSource? SourceOf(RecordTypeDefinition definition)
    {
        var key = (host.Actor.CompanyId, definition.Type);
        if (_sources.TryGetValue(key, out var known))
        {
            return known;
        }

        IRecordSource? found = null;
        foreach (var declared in modules.Contributions<RecordSourceDefinition>(host.Actor.CompanyId).Where(s => s.ModuleId == definition.ModuleId))
        {
            var source = RecordParts.Make<IRecordSource>(services, declared.Implementation);
            if (source.RecordType == definition.Type)
            {
                found = source;
                break;
            }
        }

        _sources[key] = found;
        return found;
    }

    /// <summary>Whether a module, on or off, says whom records of <paramref name="type"/> are for.</summary>
    public bool IsForContact(string? type) => type is not null && modules.AllContributions<RecordContactsDefinition>().Any(d => d.RecordType == type);

    /// <summary>What says whom records of <paramref name="type"/> are for; null when nothing does or its module is off.</summary>
    public IRecordContacts? ContactsOf(string type) =>
        modules.Contributions<RecordContactsDefinition>(host.Actor.CompanyId).FirstOrDefault(d => d.RecordType == type) is { } found
            ? RecordParts.Make<IRecordContacts>(services, found.Implementation)
            : null;

    /// <summary>Works as the system of the company.</summary>
    public IDisposable AsSystem(long company) => host.RunAs(BizActor.System(company));

    /// <summary>The page of a record of <paramref name="definition"/> below the host's address.</summary>
    public string Href(RecordTypeDefinition definition, Guid id) =>
        host.BasePath.TrimEnd('/') + definition.HrefTemplate.Replace("{id}", id.ToString("D"), StringComparison.Ordinal);

    /// <summary><paramref name="summary"/> as the kernel gives it out: the record it was asked for, its page, an icon.</summary>
    public RecordSummaryDto Complete(RecordTypeDefinition definition, RecordSummaryDto summary)
    {
        var record = summary.Record.Type == definition.Type ? summary.Record : new RecordRef(definition.Type, summary.Record.Id);
        return summary with
        {
            Record = record,
            Icon = string.IsNullOrEmpty(summary.Icon) ? definition.Icon : summary.Icon,
            Href = Href(definition, record.Id),
        };
    }

    /// <summary><paramref name="definition"/> named in the language of the one who acts.</summary>
    public RecordTypeDto Dto(RecordTypeDefinition definition) =>
        new(definition.Type, Text.In(host.Actor.Language, definition.LabelKey), definition.Icon, definition.ModuleId);
}

/// <summary><see cref="IRecordLinks"/> over the manifests and the sources of the modules that are on.</summary>
internal sealed class RecordLinks(RecordSources sources) : IRecordLinks
{
    public string? HrefOf(RecordRef record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return sources.Definition(record.Type) is { } definition ? sources.Href(definition, record.Id) : null;
    }

    public async Task<RecordSummaryDto?> FindAsync(RecordRef record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (sources.Actor.CompanyId is null
            || sources.Definition(record.Type) is not { } definition
            || !sources.MayRead(definition)
            || sources.SourceOf(definition) is not { } source)
        {
            return null;
        }

        return await source.FindAsync(record.Id, ct) is { } found ? sources.Complete(definition, found with { Record = record }) : null;
    }

    public IReadOnlyList<RecordTypeDto> Types() => [.. sources.Definitions().Select(sources.Dto)];

    public RecordTypeDto? TypeOf(string? type) => sources.Definition(type) is { } definition ? sources.Dto(definition) : null;

    public bool IsForContact(string? type) => sources.IsForContact(type);

    public async Task<IReadOnlyDictionary<Guid, RecordContact>> ContactsAsync(string? type, IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (type is null || ids.Count == 0 || sources.Actor.CompanyId is not { } company || sources.ContactsOf(type) is not { } contacts)
        {
            return new Dictionary<Guid, RecordContact>();
        }

        using var system = sources.AsSystem(company);
        return await contacts.ForAsync(ids, ct);
    }
}
