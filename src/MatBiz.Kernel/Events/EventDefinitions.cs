using MatBiz.Contracts.Events;

namespace MatBiz.Kernel.Events;

/// <summary>
/// An event a module publishes (<c>Event&lt;TPayload&gt;(…)</c> in its manifest): the type with the prefix of the module, the version of the
/// payload's contract, the text key of its description and the type of the payload. Laid out by K-05; the catalogue and the delivery are K-07.
/// </summary>
/// <param name="Type">The type (<c>contacts.contact.created</c>).</param>
/// <param name="Version">The version of the payload, from 1.</param>
/// <param name="DescriptionKey">The text key of its description.</param>
/// <param name="PayloadType">The type of the payload.</param>
/// <param name="ModuleId">The module that publishes it.</param>
/// <param name="Right">
/// The right that guards its data when it is not the one of its kind of record, also one of another module (V-10: what a payment says about invoices); null for
/// <see cref="IEventCatalog.RightOf"/> as it finds it.
/// </param>
public sealed record EventDefinition(string Type, int Version, string DescriptionKey, Type PayloadType, string ModuleId, string? Right = null);

/// <summary>A handler of a module and the type of event it receives (<c>*</c> for every type): <c>On&lt;THandler&gt;(type)</c> in the manifest.</summary>
/// <param name="HandlerType">The handler (<see cref="IEventHandler"/>), registered scoped by the kernel.</param>
/// <param name="EventType">The type of event, or <c>*</c>.</param>
/// <param name="ModuleId">The module of the handler: while it is off in a company, the handler gets nothing of that company (K-07).</param>
public sealed record EventSubscription(Type HandlerType, string EventType, string ModuleId);

/// <summary>
/// Receives events after they were stored, at least once: a handler tolerates the same event twice (<see cref="EventEnvelope.Id"/> tells).
/// Laid out by K-05; the delivery comes with K-07.
/// </summary>
public interface IEventHandler
{
    /// <summary>Handles <paramref name="envelope"/>.</summary>
    Task HandleAsync(EventEnvelope envelope, CancellationToken ct);
}
