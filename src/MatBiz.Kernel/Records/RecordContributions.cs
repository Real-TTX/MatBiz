using MatBiz.Contracts.Records;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Records;

/// <summary>
/// What the modules that are on add to a record of another module (K-13): actions for the head of its page and tabs beside its own, in the
/// order of the modules. A contribution that fails is logged and left out; each one checks its own right. A record that is a document (V-04,
/// <c>DocumentTypeDefinition.RecordType</c>) gets what is offered on every document (<c>kernel.document</c>), too.
/// </summary>
public interface IRecordContributions
{
    /// <summary>The actions on <paramref name="record"/> (<see cref="IRecordActions"/>).</summary>
    Task<IReadOnlyList<RecordActionDto>> ActionsAsync(RecordRef record, CancellationToken ct = default);

    /// <summary>The tabs on <paramref name="record"/> (<see cref="IRecordTabs"/>).</summary>
    Task<IReadOnlyList<RecordTabDto>> TabsAsync(RecordRef record, CancellationToken ct = default);
}

/// <summary><see cref="IRecordContributions"/> over the manifests of the modules that are on.</summary>
internal sealed class RecordContributions(IBizHost host, IModules modules, IServiceProvider services, ILogger<RecordContributions> logger) : IRecordContributions
{
    public Task<IReadOnlyList<RecordActionDto>> ActionsAsync(RecordRef record, CancellationToken ct = default) =>
        CollectAsync<RecordActionsDefinition, IRecordActions, RecordActionDto>(
            record, d => d.ModuleId, d => d.Implementation, a => a.RecordType, (a, r, c) => a.ForAsync(r, c), ct);

    public Task<IReadOnlyList<RecordTabDto>> TabsAsync(RecordRef record, CancellationToken ct = default) =>
        CollectAsync<RecordTabsDefinition, IRecordTabs, RecordTabDto>(
            record, d => d.ModuleId, d => d.Implementation, t => t.RecordType, (t, r, c) => t.ForAsync(r, c), ct);

    private async Task<IReadOnlyList<TItem>> CollectAsync<TDefinition, TPart, TItem>(
        RecordRef record,
        Func<TDefinition, string> moduleOf,
        Func<TDefinition, Type> typeOf,
        Func<TPart, string> recordTypeOf,
        Func<TPart, RecordRef, CancellationToken, Task<IReadOnlyList<TItem>>> ask,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (host.Actor.CompanyId is not { } company)
        {
            return [];
        }

        var document = record.Type != DocumentRecord.Type && modules.Contributions<DocumentTypeContribution>(company).Any(t => t.Definition.RecordType == record.Type)
            ? new RecordRef(DocumentRecord.Type, record.Id)
            : null;
        var items = new List<TItem>();
        foreach (var definition in RecordParts.Of(modules, company, moduleOf))
        {
            try
            {
                var part = RecordParts.Make<TPart>(services, typeOf(definition));
                if (recordTypeOf(part) == record.Type)
                {
                    items.AddRange(await ask(part, record, ct));
                }
                else if (document is not null && recordTypeOf(part) == document.Type)
                {
                    items.AddRange(await ask(part, document, ct));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The contribution {Contribution} of module {Module} to {Record} failed and is left out", typeOf(definition).Name, moduleOf(definition), record);
            }
        }

        return items;
    }
}
