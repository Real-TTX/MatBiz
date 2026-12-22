using MatBiz.Contracts.Events;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Automation;

namespace MatBiz.Contracts.Automation;

/// <summary>The events of the module "Automatisierung" (E-14).</summary>
public static class AutomationEvents
{
    /// <summary>A step of a rule failed (payload <see cref="RuleFailedEvent"/>); once per run, at its first failure.</summary>
    public const string Failed = "automation.rule.failed";

    /// <summary>A rule ran more often in an hour than allowed and was switched off (payload <see cref="RulePausedEvent"/>).</summary>
    public const string Paused = "automation.rule.paused";

    /// <summary>The version of the payloads.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="AutomationEvents.Failed"/>.</summary>
/// <param name="Id">The rule.</param>
/// <param name="Name">Its name.</param>
/// <param name="RunId">The run.</param>
/// <param name="EventId">The event it ran for.</param>
/// <param name="EventType">The type of that event.</param>
/// <param name="Error">What went wrong.</param>
public sealed record RuleFailedEvent(Guid Id, string Name, Guid RunId, Guid EventId, string EventType, string Error);

/// <summary>The payload of <see cref="AutomationEvents.Paused"/>.</summary>
/// <param name="Id">The rule.</param>
/// <param name="Name">Its name.</param>
/// <param name="Reason">Why, in the language of the company.</param>
/// <param name="RunsPerHour">The limit it went over.</param>
public sealed record RulePausedEvent(Guid Id, string Name, string Reason, int RunsPerHour);

/// <summary>One condition of a rule: a field of the event, a comparison and a value (<see cref="RuleCondition"/>).</summary>
/// <param name="Field">The name of the field.</param>
/// <param name="Operator">The comparison.</param>
/// <param name="Value">The value (none for <c>IsEmpty</c> and <c>IsNotEmpty</c>).</param>
public sealed record ConditionDto(string Field, ConditionOperator Operator, string? Value = null);

/// <summary>
/// One action of a rule: which (<see cref="ActionDefinitionDto.Id"/>) and its parameters by name. A secret (the one of a webhook) is never a
/// parameter: it is made when the action is first saved and shown once (<see cref="RuleSavedDto.Secrets"/>).
/// </summary>
/// <param name="Id">The action (<c>todo</c>, <c>mail</c>, <c>webhook</c>, <c>todo.close</c> …).</param>
/// <param name="Parameters">Its parameters by name.</param>
/// <param name="Key">
/// Its stable key inside the rule (made on the first save; the form and the API send it back so a webhook keeps its secret when the actions
/// are changed); null for a new action.
/// </param>
public sealed record ActionDto(string Id, IReadOnlyDictionary<string, string> Parameters, string? Key = null);

/// <summary>What a rule is made of (<c>POST</c>, <c>PUT</c> and the dry run).</summary>
public sealed record RuleInput
{
    /// <summary>The rule to change; null for a new one (with <c>POST</c> it may be the id the client chose).</summary>
    public Guid? Id { get; init; }

    /// <summary>Its name (up to 100 characters).</summary>
    public string? Name { get; init; }

    /// <summary>Whether it runs.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>The type of event it waits for (one of <c>GET triggers</c>).</summary>
    public string? EventType { get; init; }

    /// <summary>What the event must say; all must hold (up to ten).</summary>
    public IReadOnlyList<ConditionDto> Conditions { get; init; } = [];

    /// <summary>What it does, in this order (one to five).</summary>
    public IReadOnlyList<ActionDto> Actions { get; init; } = [];

    /// <summary>The revision the client saw (<c>PUT</c>, <c>DELETE</c>); null checks nothing.</summary>
    public long? Revision { get; init; }
}

/// <summary>A rule of the company.</summary>
/// <param name="Id">The id.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsActive">Whether it runs.</param>
/// <param name="EventType">The type of event it waits for.</param>
/// <param name="EventLabel">That event in words (in the language of the one who asks); null when its module is off.</param>
/// <param name="Conditions">What the event must say.</param>
/// <param name="Actions">What it does, in order (never with a secret).</param>
/// <param name="RunCount">How often its conditions held and it acted.</param>
/// <param name="LastRunUtc">When it last acted.</param>
/// <param name="LastError">The error of its last failed run; null after a run that went through.</param>
/// <param name="PausedReason">Why MatBiz switched it off (too many runs); null otherwise.</param>
/// <param name="Revision">The revision.</param>
/// <param name="CreatedUtc">When it was made.</param>
/// <param name="UpdatedUtc">When it was last changed.</param>
public sealed record RuleDto(
    Guid Id,
    string Name,
    bool IsActive,
    string EventType,
    string? EventLabel,
    IReadOnlyList<ConditionDto> Conditions,
    IReadOnlyList<ActionDto> Actions,
    int RunCount,
    DateTimeOffset? LastRunUtc,
    string? LastError,
    string? PausedReason,
    long Revision,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

/// <summary>A secret made for an action of a rule (a new webhook): shown in this answer only, never again.</summary>
/// <param name="Position">The place of the action, from 1.</param>
/// <param name="Key">The key of the action.</param>
/// <param name="Secret">The secret (<c>whsec_…</c>); the receiver checks <c>X-MatBiz-Signature</c> with it.</param>
public sealed record RuleSecretDto(int Position, string Key, string Secret);

/// <summary>A rule after it was saved, with the secrets made by this save (once).</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Secrets">The new secrets; empty when none was made.</param>
public sealed record RuleSavedDto(RuleDto Rule, IReadOnlyList<RuleSecretDto> Secrets) : Client.IReplayRedacted
{
    /// <summary>The answer without the secrets (what the server keeps for a repeat of the call).</summary>
    public object ForReplay() => this with { Secrets = [] };
}

/// <summary>What the list of rules asks for.</summary>
/// <param name="Search">Part of the name or the type of event; null for all.</param>
/// <param name="Active">Only active (true) or inactive (false) rules; null for all.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">Its size.</param>
public sealed record RuleQuery(string? Search = null, bool? Active = null, int Page = 1, int PageSize = 50);

/// <summary>An event a rule can wait for: of the kernel or of a module that is on, never of the automation itself.</summary>
/// <param name="Type">The type.</param>
/// <param name="Module">The module that publishes it.</param>
/// <param name="ModuleName">That module in words.</param>
/// <param name="Description">What happened, in words.</param>
/// <param name="Fields">The fields of its payload (and <c>type</c>).</param>
/// <param name="Sample">A sample payload as JSON.</param>
public sealed record TriggerDto(string Type, string Module, string ModuleName, string Description, IReadOnlyList<TriggerFieldDto> Fields, string? Sample)
{
    /// <summary>The event in words: module and description (<c>Kontakte: Ein Kontakt wurde angelegt.</c>).</summary>
    public string Label => ModuleName + ": " + Description;
}

/// <summary>A field of the payload of a trigger, as a condition and a template use it.</summary>
/// <param name="Name">Its name in the payload (<c>isCustomer</c>), written <c>{isCustomer}</c> in a template.</param>
/// <param name="Label">The field in words (<c>Kunde</c>); its name when there are none.</param>
/// <param name="Type">Its type in the event contract (<c>string</c>, <c>integer</c>, <c>number</c>, <c>boolean</c>, <c>date-time</c>, <c>array</c>, <c>object</c>).</param>
/// <param name="Nullable">Whether it may be null.</param>
/// <param name="Simple">Whether a condition and a template can use it (no list, no object).</param>
public sealed record TriggerFieldDto(string Name, string Label, string Type, bool Nullable, bool Simple);

/// <summary>How a parameter of an action is entered.</summary>
public enum ActionParameterKind
{
    /// <summary>A plain text.</summary>
    Text = 0,

    /// <summary>A line with placeholders of the event (<c>{name}</c>).</summary>
    Template = 1,

    /// <summary>A longer text with placeholders.</summary>
    LongTemplate = 2,

    /// <summary>A whole number.</summary>
    Number = 3,

    /// <summary>A person of the company (its id).</summary>
    Person = 4,

    /// <summary>An address that takes <c>http</c> or <c>https</c>.</summary>
    Url = 5,

    /// <summary>An e-mail address or a placeholder of the event that holds one (<c>{email}</c>).</summary>
    Recipient = 6,
}

/// <summary>A parameter of an action, as the form draws it.</summary>
/// <param name="Name">Its name in <see cref="ActionDto.Parameters"/>.</param>
/// <param name="Label">Its name in words.</param>
/// <param name="Kind">How it is entered.</param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="Hint">A hint below the field; null for none.</param>
/// <param name="Max">The longest text (or the highest number); null for none.</param>
public sealed record ActionParameterDto(string Name, string Label, ActionParameterKind Kind, bool Required, string? Hint, int? Max);

/// <summary>Whether an action makes something or sets the state of a record.</summary>
public enum ActionGroup
{
    /// <summary>Makes something: a point of "Zu erledigen", a mail, a call of a webhook.</summary>
    Act = 0,

    /// <summary>Sets the state of a record (a module brings it: only it knows which states a record may take).</summary>
    Status = 1,
}

/// <summary>An action a rule can take.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Module">The module that brings it.</param>
/// <param name="Label">Its name in words.</param>
/// <param name="Hint">What it does, in words; null for none.</param>
/// <param name="Group">Whether it makes something or sets a state.</param>
/// <param name="Parameters">Its parameters.</param>
/// <param name="Available">Whether it can run now (a mail needs a way out); the form leaves an unavailable one out.</param>
public sealed record ActionDefinitionDto(string Id, string Module, string Label, string? Hint, ActionGroup Group, IReadOnlyList<ActionParameterDto> Parameters, bool Available);

/// <summary>Where a run of a rule stands.</summary>
public enum RuleRunStatus
{
    /// <summary>Its steps are running, or a failed step waits for the next attempt.</summary>
    Running = 0,

    /// <summary>Every step went through.</summary>
    Done = 1,

    /// <summary>The conditions did not hold (or the rule was paused): nothing was done.</summary>
    Skipped = 2,

    /// <summary>A step failed; the next attempt (or "Erneut ausführen") does only what is missing.</summary>
    Failed = 3,
}

/// <summary>Where a step of a run stands.</summary>
public enum RuleRunStepStatus
{
    /// <summary>It went through.</summary>
    Done = 0,

    /// <summary>It failed.</summary>
    Failed = 1,
}

/// <summary>What the protocol of runs asks for.</summary>
/// <param name="RuleId">Only the runs of this rule; null for all.</param>
/// <param name="Status">Only runs in this state; null for all.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">Its size.</param>
public sealed record RunQuery(Guid? RuleId = null, RuleRunStatus? Status = null, int Page = 1, int PageSize = 50);

/// <summary>One step of a run.</summary>
/// <param name="Position">Its place, from 1.</param>
/// <param name="ActionId">The action.</param>
/// <param name="ActionLabel">The action in words.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="Result">What it made (the key of a point, the id of a mail, the answer of a webhook); null for nothing.</param>
/// <param name="Error">Why it failed; null when it did not.</param>
/// <param name="FinishedUtc">When it was last tried.</param>
/// <param name="Delivery">How the call of a webhook stands in the kernel's queue (sent later, tried again with growing pauses); null for another step.</param>
public sealed record RuleRunStepDto(
    int Position,
    string ActionId,
    string ActionLabel,
    RuleRunStepStatus Status,
    string? Result,
    string? Error,
    DateTimeOffset FinishedUtc,
    WebhookDeliveryDto? Delivery = null);

/// <summary>One run of a rule for one event.</summary>
/// <param name="Id">The id of the run.</param>
/// <param name="RuleId">The rule (it may be deleted by now).</param>
/// <param name="RuleName">Its name.</param>
/// <param name="EventId">The event.</param>
/// <param name="EventType">Its type.</param>
/// <param name="Record">The record the event is about; null when it names none.</param>
/// <param name="Status">Where the run stands.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="StartedUtc">When it started.</param>
/// <param name="FinishedUtc">When it ended; null while it runs.</param>
/// <param name="Error">Why it failed (or was skipped by the brake); null otherwise.</param>
/// <param name="CanRetry">Whether "Erneut ausführen" goes (a failed run of a rule that still exists).</param>
/// <param name="Steps">Its steps (in the list of runs: empty).</param>
/// <param name="EventLabel">The event in words (<c>Kontakte: Ein Kontakt wurde angelegt.</c>); its type when its module is off.</param>
public sealed record RuleRunDto(
    Guid Id,
    Guid RuleId,
    string RuleName,
    Guid EventId,
    string EventType,
    RecordRef? Record,
    RuleRunStatus Status,
    int Attempts,
    DateTimeOffset StartedUtc,
    DateTimeOffset? FinishedUtc,
    string? Error,
    bool CanRetry,
    IReadOnlyList<RuleRunStepDto> Steps,
    string EventLabel);

/// <summary>A rule to start from ("Neuer Kunde: Begrüßungsanruf"): offered while its event is there.</summary>
/// <param name="Key">Its key (<c>welcome</c>).</param>
/// <param name="Name">Its name in the language of the one who asks.</param>
/// <param name="Rule">The rule it makes (not saved yet).</param>
public sealed record RuleTemplateDto(string Key, string Name, RuleInput Rule);

/// <summary>A real event a dry run can be worked out against (the rules of the company ran for it).</summary>
/// <param name="EventId">The event.</param>
/// <param name="OccurredUtc">When it happened.</param>
/// <param name="Summary">What it is about in a few words (its <c>name</c>, <c>title</c> or <c>number</c>); empty when it names none.</param>
public sealed record RecentEventDto(Guid EventId, DateTimeOffset OccurredUtc, string Summary);

/// <summary>A condition of a dry run: what the field said and whether it held.</summary>
/// <param name="Field">The field.</param>
/// <param name="Operator">The comparison.</param>
/// <param name="Value">The value of the condition.</param>
/// <param name="Actual">What the event said; null when it has no such field.</param>
/// <param name="Matches">Whether it held.</param>
/// <param name="FieldLabel">The field in words.</param>
public sealed record DryRunConditionDto(string Field, ConditionOperator Operator, string? Value, string? Actual, bool Matches, string FieldLabel);

/// <summary>A step of a dry run: what the action would do, in words.</summary>
/// <param name="Position">Its place, from 1.</param>
/// <param name="ActionId">The action.</param>
/// <param name="ActionLabel">The action in words.</param>
/// <param name="Summary">What it would do.</param>
public sealed record DryRunStepDto(int Position, string ActionId, string ActionLabel, string Summary);

/// <summary>A rule worked out against an event without doing anything.</summary>
/// <param name="EventType">The type of the event.</param>
/// <param name="EventId">The real event it was worked out against; null for the sample of the catalogue.</param>
/// <param name="OccurredUtc">When the real event happened; null for the sample.</param>
/// <param name="Fields">The fields of the event as the templates see them.</param>
/// <param name="Matches">Whether all conditions held (the actions would run).</param>
/// <param name="Conditions">Each condition.</param>
/// <param name="Steps">What each action would do (also when the conditions do not hold).</param>
public sealed record DryRunDto(
    string EventType,
    Guid? EventId,
    DateTimeOffset? OccurredUtc,
    IReadOnlyDictionary<string, string> Fields,
    bool Matches,
    IReadOnlyList<DryRunConditionDto> Conditions,
    IReadOnlyList<DryRunStepDto> Steps);
