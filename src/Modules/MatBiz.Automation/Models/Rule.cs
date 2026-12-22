using MatBiz.Contracts.Automation;
using MatBiz.Kernel.Data;

namespace MatBiz.Automation.Models;

/// <summary>
/// A rule of a company (table <c>automation.Rule</c>, port of generation 2's <c>TaskRule</c>): when an event of <see cref="EventType"/> comes
/// and its <see cref="Conditions"/> hold, its <see cref="Actions"/> run in order. The state of its runs (<see cref="RunCount"/>,
/// <see cref="LastRunDate"/>, <see cref="LastError"/>) is written with a plain update: a state of the runs, not a change of the rule (no revision,
/// no audit, no change log). The secrets of its webhooks are protected and never audited.
/// </summary>
internal sealed class Rule : CompanyEntity
{
    public const int NameLength = 100;

    public const int EventTypeLength = 200;

    public const int ErrorLength = 2000;

    public const int ReasonLength = 500;

    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>The type of event it waits for.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The conditions as JSON (<c>jsonb</c>): a list of <see cref="ConditionDto"/>.</summary>
    public string Conditions { get; set; } = "[]";

    /// <summary>The actions as JSON (<c>jsonb</c>): a list of <see cref="ActionDto"/> (id, key, parameters), never a secret.</summary>
    public string Actions { get; set; } = "[]";

    /// <summary>The secrets of its actions by their key, as JSON, protected with the key ring of the installation; empty for none.</summary>
    [NoAudit]
    public string SecretsProtected { get; set; } = string.Empty;

    [NoAudit]
    public int RunCount { get; set; }

    [NoAudit]
    public DateTime? LastRunDate { get; set; }

    [NoAudit]
    public string? LastError { get; set; }

    /// <summary>Why MatBiz switched it off (too many runs in an hour); null while nothing stopped it.</summary>
    public string? PausedReason { get; set; }

    /// <summary>
    /// When it was last switched on (made active, its trigger changed, or the module switched on): it handles only events that happened since,
    /// and the brake counts only the runs since. Null while it is off.
    /// </summary>
    [NoAudit]
    public DateTime? ActiveSince { get; set; }
}

/// <summary>
/// One run of a rule for one event (table <c>automation.RuleRun</c>): unique for rule and event, also for a deleted rule, so an event that comes
/// twice runs once. It keeps the envelope (a retry by hand and the dry run against a real event take it) and the actions it started with, so a
/// retry finishes what it began even when the rule changed meanwhile. Not audited, not in the change log; finished runs are removed after
/// <c>automation.keepRunsDays</c>, and so is the envelope of a failed one (at once when its rule is deleted).
/// </summary>
internal sealed class RuleRun : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int TypeLength = 200;

    public long CompanyId { get; set; }

    public long RuleId { get; set; }

    public Guid EventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string? RecordType { get; set; }

    public Guid? RecordId { get; set; }

    public RuleRunStatus Status { get; set; } = RuleRunStatus.Running;

    public int Attempts { get; set; }

    public DateTime StartedDate { get; set; }

    public DateTime? FinishedDate { get; set; }

    public string? Error { get; set; }

    /// <summary>The event as it came (<c>EventEnvelope.ToJson</c>, <c>jsonb</c>); null once it was removed.</summary>
    public string? Envelope { get; set; }

    /// <summary>The actions the run started with (<c>jsonb</c>, like <see cref="Rule.Actions"/>).</summary>
    public string Actions { get; set; } = "[]";

    /// <summary>The secrets of those actions, protected (like <see cref="Rule.SecretsProtected"/>); null once they were removed.</summary>
    public string? SecretsProtected { get; set; }

    public List<RuleRunStep> Steps { get; set; } = [];
}

/// <summary>Where one step of a run stands (table <c>automation.RuleRunStep</c>): unique for run and place; a retry does only the steps that are not done.</summary>
internal sealed class RuleRunStep : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int ActionLength = 100;

    public const int ResultLength = 500;

    public long CompanyId { get; set; }

    public long RuleRunId { get; set; }

    /// <summary>Its place in the rule, from 1.</summary>
    public int Position { get; set; }

    public string ActionId { get; set; } = string.Empty;

    public RuleRunStepStatus Status { get; set; }

    public string? Result { get; set; }

    public string? Error { get; set; }
}
