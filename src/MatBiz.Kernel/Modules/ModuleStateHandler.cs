using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// Keeps the register right when another process switched a module: <c>--demo</c> beside a running app makes a company with an industry, and the running app, which
/// delivers the events, would take it for one with every core module. What this process switched itself is in the register already and reads nothing.
/// </summary>
internal sealed class ModuleStateHandler(IBizHost host, ModuleRegistry modules, ModuleDefaults defaults, EditionState editions) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (host.Actor.CompanyId is not { } company
            || (modules.StateOf(company).TryGetValue(envelope.DataAs<ModuleEventPayload>().ModuleId, out var on) && on == (envelope.Type == ModuleEvents.Enabled)))
        {
            return;
        }

        editions.Forget(company);
        await defaults.LoadAsync(company, ct);
    }
}
