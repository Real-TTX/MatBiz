using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Automation;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Automation;

/// <summary>
/// An action a rule of the module "Automatisierung" (E-14) can take: the seam through which modules bring theirs. The automation brings
/// <c>todo</c>, <c>mail</c>, <c>webhook</c> and <c>todo.close</c>; a module adds what only it knows, above all the states its records may take
/// (<see cref="ActionGroup.Status"/>). An action of a module that is off is not offered and does not run.
/// <para>
/// A run calls <see cref="ExecuteAsync"/> as the system of the company (its name is the rule's, so the audit shows which rule acted), at least
/// once per rule and event: an action passes <see cref="AutomationContext.Key"/> on (as the key of a point, the <c>DedupKey</c> of a mail,
/// the <c>Idempotency-Key</c> of a request) so a second call does nothing twice. A failure is an exception; the run tries again later.
/// </para>
/// </summary>
public interface IAutomationAction
{
    /// <summary>The id (<c>todo</c>; a module's own start with its id: <c>sales.order.complete</c>).</summary>
    string Id { get; }

    /// <summary>The module that brings it (<c>automation</c> for the four that come along).</summary>
    string Module { get; }

    /// <summary>The text key of its name.</summary>
    string LabelKey { get; }

    /// <summary>The text key of what it does; null for none.</summary>
    string? HintKey { get; }

    /// <summary>Whether it makes something or sets a state.</summary>
    ActionGroup Group { get; }

    /// <summary>Its parameters, as the form draws them.</summary>
    IReadOnlyList<AutomationParameter> Parameters { get; }

    /// <summary>
    /// Whether it needs a secret of its own (a webhook signs with it): the rule makes one when the action is first saved, shows it once and
    /// keeps it protected; <see cref="AutomationContext.Secret"/> carries it.
    /// </summary>
    bool HasSecret => false;

    /// <summary>
    /// The rights the person needs who saves or switches on a rule with this action and <paramref name="parameters"/> (the rule runs as the
    /// system later): a webhook sends data outside (<c>kernel.webhooks.manage</c>), closing a point needs the rights of its module.
    /// </summary>
    IReadOnlyList<string> RequiredRights(IReadOnlyDictionary<string, string> parameters) => [];

    /// <summary>Whether it can run in the actor's company now (a mail needs a way out); an unavailable action is left out of the form.</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct);

    /// <summary>
    /// Checks the parameters of a rule beyond <see cref="Parameters"/> (required, length, number, address, person); null when they are fine,
    /// else the problem with the name of the parameter and the text key.
    /// </summary>
    Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct);

    /// <summary>What it would do for <paramref name="context"/>, in the language of the one who acts (the dry run); does nothing.</summary>
    Task<string> DescribeAsync(AutomationContext context, CancellationToken ct);

    /// <summary>Does it; returns what it made (an id, a key, an answer) for the protocol, or null.</summary>
    Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct);
}

/// <summary>A parameter of an action.</summary>
/// <param name="Name">Its name (in <see cref="ActionDto.Parameters"/>): letters and digits.</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="Kind">How it is entered.</param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="HintKey">The text key of a hint; null for none.</param>
/// <param name="Max">The longest text (or highest number); null for none.</param>
public sealed record AutomationParameter(string Name, string LabelKey, ActionParameterKind Kind, bool Required = false, string? HintKey = null, int? Max = null);

/// <summary>A problem of a parameter (<see cref="IAutomationAction.ValidateAsync"/>).</summary>
/// <param name="Parameter">The parameter.</param>
/// <param name="TextKey">The text key of the message.</param>
/// <param name="Args">The values of its placeholders.</param>
public sealed record AutomationProblem(string Parameter, string TextKey, params object[] Args);

/// <summary>What an action gets when a rule runs (or is worked out in a dry run).</summary>
/// <param name="RuleId">The rule.</param>
/// <param name="RuleName">Its name.</param>
/// <param name="Envelope">The event.</param>
/// <param name="Fields">The simple fields of the event in the language of the company (<see cref="RuleTemplate.Render"/> takes them).</param>
/// <param name="Parameters">The parameters of this action in the rule.</param>
/// <param name="Key">
/// The key of this step: rule, event and place (<c>automation.rule:&lt;rule&gt;:&lt;event&gt;:&lt;step&gt;</c>); the same for every attempt.
/// </param>
/// <param name="Record">The record the event is about (its type is the event's without the last part, its id the field <c>id</c> or <c>appId</c>); null when it names none.</param>
/// <param name="Language">The language of the company.</param>
/// <param name="TimeZone">The time zone of the company ("in three days" is counted there).</param>
/// <param name="Secret">The secret of this action in the rule (a webhook); null for none.</param>
public sealed record AutomationContext(
    Guid RuleId,
    string RuleName,
    EventEnvelope Envelope,
    RuleFields Fields,
    IReadOnlyDictionary<string, string> Parameters,
    string Key,
    RecordRef? Record,
    string Language,
    string TimeZone,
    string? Secret = null)
{
    /// <summary>The value of the parameter <paramref name="name"/>, trimmed; null when it is empty or missing.</summary>
    public string? Parameter(string name) =>
        Parameters.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    /// <summary>The parameter <paramref name="name"/> as a template with the fields of the event; empty when it is missing.</summary>
    public string Render(string name) => RuleTemplate.Render(Parameter(name), Fields);
}

/// <summary>Registering actions of rules.</summary>
public static class AutomationActions
{
    /// <summary>An action of rules (scoped, in the module's <c>ConfigureServices</c>).</summary>
    public static IServiceCollection AddAutomationAction<T>(this IServiceCollection services)
        where T : class, IAutomationAction
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IAutomationAction, T>();
    }

    /// <summary>An action made by <paramref name="factory"/> (an action with an internal constructor: it takes the module's context).</summary>
    public static IServiceCollection AddAutomationAction<T>(this IServiceCollection services, Func<IServiceProvider, T> factory)
        where T : class, IAutomationAction
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(factory);
        return services.AddScoped<IAutomationAction>(factory);
    }
}
