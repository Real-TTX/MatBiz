using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Events;

/// <summary>An outbox the dispatcher empties: the context whose schema has it and the module that publishes through it.</summary>
/// <param name="ContextType">The context (a <see cref="BizDbContext"/>).</param>
/// <param name="Source">The module (or <c>kernel</c>): <c>EventEnvelope.Source</c> of its events.</param>
public sealed record OutboxDefinition(Type ContextType, string Source);

/// <summary>
/// What the delivery of events needs to know about the modules: the outboxes, the events, the handlers and which module is on in which
/// company. <see cref="ModuleEventTopology"/> reads it from the register (K-05); a test puts its own in.
/// </summary>
public interface IEventTopology
{
    /// <summary>Every outbox: the kernel's first, then the host's, then the modules' in the order of the register.</summary>
    IReadOnlyList<OutboxDefinition> Outboxes { get; }

    /// <summary>Every event the kernel and the installed modules publish.</summary>
    IReadOnlyList<EventDefinition> Events { get; }

    /// <summary>Every handler of the kernel and the installed modules.</summary>
    IReadOnlyList<EventSubscription> Subscriptions { get; }

    /// <summary>Whether <paramref name="moduleId"/> is on in <paramref name="companyId"/>; a source that is no module (the kernel, the host) always.</summary>
    bool IsEnabled(string moduleId, long? companyId);
}

/// <summary>
/// <see cref="IEventTopology"/> from the register of the modules: <c>Event(…)</c> and <c>On&lt;THandler&gt;(…)</c> of every manifest (the
/// kernel's included) and <see cref="IModules.IsOn"/>. The outboxes are those of every registered database in the order of the migrator: the
/// kernel's, then those that belong to no module (the host's own, schema <c>host</c>, with its schema as the source), then the modules'. A
/// source that is no module (the kernel, the host) is always on.
/// </summary>
internal sealed class ModuleEventTopology(IModules modules, IEnumerable<BizContextType> contexts, IServiceScopeFactory scopes) : IEventTopology
{
    private readonly Lazy<IReadOnlyList<OutboxDefinition>> _outboxes = new(() => Find(modules, contexts, scopes));

    public IReadOnlyList<OutboxDefinition> Outboxes => _outboxes.Value;

    public IReadOnlyList<EventDefinition> Events => modules.AllContributions<EventDefinition>();

    public IReadOnlyList<EventSubscription> Subscriptions => modules.AllContributions<EventSubscription>();

    public bool IsEnabled(string moduleId, long? companyId) => modules.Find(moduleId) is null || modules.IsOn(moduleId, companyId);

    private static List<OutboxDefinition> Find(IModules modules, IEnumerable<BizContextType> contexts, IServiceScopeFactory scopes)
    {
        var ofModules = modules.All.SelectMany(m => m.Of<DatabaseDefinition>()).ToList();
        var outboxes = new List<OutboxDefinition>();
        using (var scope = scopes.CreateScope())
        {
            // the schema is a property of the context: one instance each tells it (nothing is read from the database)
            foreach (var context in contexts.Select((c, i) => (c, i)).OrderBy(x => x.c.Order).ThenBy(x => x.i).Select(x => x.c.Type).Distinct())
            {
                if (ofModules.All(d => d.ContextType != context))
                {
                    var source = context == typeof(KernelDbContext)
                        ? KernelManifest.ModuleId
                        : ((BizDbContext)scope.ServiceProvider.GetRequiredService(context)).Schema;
                    outboxes.Add(new OutboxDefinition(context, source));
                }
            }
        }

        outboxes.AddRange(ofModules.Select(d => new OutboxDefinition(d.ContextType, d.ModuleId)).DistinctBy(o => o.ContextType));
        return outboxes;
    }
}
