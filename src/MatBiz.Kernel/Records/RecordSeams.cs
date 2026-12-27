using MatBiz.Contracts.Records;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Records;

/// <summary>
/// The source of one kind of record (K-13): the module that owns the kind answers it, declared in its manifest with
/// <see cref="RecordManifest.RecordSource{TSource}"/>. The global search, the suggestions of reference fields (K-10), <c>/Open/{type}/{id}</c> and
/// the head of a tab another module contributes all come through this one seam. A source works in the company of <c>IBizHost.Actor</c>
/// (its module's context filters by it) and checks the reading right of its module itself.
/// </summary>
public interface IRecordSource
{
    /// <summary>The kind it answers (<c>contacts.contact</c>): one its module declared with <c>RecordType(…)</c>.</summary>
    string RecordType { get; }

    /// <summary>The record <paramref name="id"/> (its <c>AppId</c>) in short; null when the company has none, or the one who acts may not read it.</summary>
    Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// At most <paramref name="max"/> records that match <paramref name="text"/> (at least two characters, trimmed), best first. A source reads
    /// with an index and no more than <paramref name="max"/> rows (<c>ILIKE</c> over a few columns); without the right it finds nothing.
    /// </summary>
    Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct);
}

/// <summary>
/// Actions a module offers on the records of another module (K-13; <see cref="RecordManifest.RecordActions{T}"/> in its manifest): buttons in the
/// head of the record's page. Each checks the right of its own module and offers nothing without it.
/// </summary>
public interface IRecordActions
{
    /// <summary>The kind of record it adds to (<c>catalog.item</c>).</summary>
    string RecordType { get; }

    /// <summary>The actions on <paramref name="record"/>, for the one who acts.</summary>
    Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct);
}

/// <summary>
/// Tabs a module adds to the records of another module (K-13; <see cref="RecordManifest.RecordTabs{T}"/> in its manifest). A tab is a page in the
/// area of the module that adds it, which draws the record's head with <c>_RecordHead</c>. Each checks the right of its own module.
/// </summary>
public interface IRecordTabs
{
    /// <summary>The kind of record it adds to (<c>catalog.item</c>).</summary>
    string RecordType { get; }

    /// <summary>The tabs on <paramref name="record"/>, for the one who acts.</summary>
    Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct);
}

/// <summary>
/// Whom the records of a kind are for (E-09; <see cref="RecordManifest.RecordContacts{T}"/> in the manifest of the module that owns the kind): goods that leave the stock
/// for such a record go to somebody outside the company, so a recall list names it. A kind without one (a production order) stays in the house. Documents need none,
/// the core knows their contacts. It is asked as the system: whoever shows the answer checks the right to read the record.
/// </summary>
public interface IRecordContacts
{
    /// <summary>The kind it answers: one its module declared with <c>RecordType(…)</c>.</summary>
    string RecordType { get; }

    /// <summary>The contacts of the records <paramref name="ids"/> (their <c>AppId</c>); one that is gone or names nobody is left out.</summary>
    Task<IReadOnlyDictionary<Guid, RecordContact>> ForAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);
}

/// <summary>Whom a record is for.</summary>
/// <param name="ContactId">The contact (of the module contacts).</param>
/// <param name="Name">Its name as the record keeps it.</param>
public sealed record RecordContact(Guid ContactId, string? Name);

/// <summary>A source of a kind of record in a manifest (<see cref="RecordManifest.RecordSource{TSource}"/>).</summary>
/// <param name="Implementation">The <see cref="IRecordSource"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record RecordSourceDefinition(Type Implementation, string ModuleId);

/// <summary>Whom the records of a kind are for, in a manifest (<see cref="RecordManifest.RecordContacts{T}"/>).</summary>
/// <param name="RecordType">The kind: known also while the module is off.</param>
/// <param name="Implementation">The <see cref="IRecordContacts"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record RecordContactsDefinition(string RecordType, Type Implementation, string ModuleId);

/// <summary>Actions on records of another module in a manifest (<see cref="RecordManifest.RecordActions{T}"/>).</summary>
/// <param name="Implementation">The <see cref="IRecordActions"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record RecordActionsDefinition(Type Implementation, string ModuleId);

/// <summary>Tabs on records of another module in a manifest (<see cref="RecordManifest.RecordTabs{T}"/>).</summary>
/// <param name="Implementation">The <see cref="IRecordTabs"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record RecordTabsDefinition(Type Implementation, string ModuleId);

/// <summary>
/// The declarations of K-13 in a module's manifest, through <see cref="ModuleBuilder.Add{T}"/>. The kernel makes the classes per request in the
/// scope of the call (registered by the module, else built from their public constructor) and asks them only while their module is on.
/// </summary>
public static class RecordManifest
{
    /// <summary>The source of a kind of record the module declared with <c>RecordType(…)</c>.</summary>
    public static ModuleBuilder RecordSource<TSource>(this ModuleBuilder module)
        where TSource : class, IRecordSource
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new RecordSourceDefinition(typeof(TSource), module.ModuleId));
    }

    /// <summary>Records of the kind <paramref name="recordType"/> are for a contact: what leaves the stock for one goes to it.</summary>
    public static ModuleBuilder RecordContacts<TContacts>(this ModuleBuilder module, string recordType)
        where TContacts : class, IRecordContacts
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordType);
        return module.Add(new RecordContactsDefinition(recordType, typeof(TContacts), module.ModuleId));
    }

    /// <summary>Actions on records (of another module), offered while the module is on.</summary>
    public static ModuleBuilder RecordActions<TActions>(this ModuleBuilder module)
        where TActions : class, IRecordActions
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new RecordActionsDefinition(typeof(TActions), module.ModuleId));
    }

    /// <summary>Tabs on records (of another module), shown while the module is on.</summary>
    public static ModuleBuilder RecordTabs<TTabs>(this ModuleBuilder module)
        where TTabs : class, IRecordTabs
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new RecordTabsDefinition(typeof(TTabs), module.ModuleId));
    }
}
