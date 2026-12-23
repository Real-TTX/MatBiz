namespace MatBiz.Domain.Documents;

/// <summary>A state of a document type (<c>draft</c>, <c>sent</c>, <c>paid</c>): its key, its phase, the key of its name and its colour.</summary>
/// <param name="Key">The key, lower case (contract: stored in documents, sent in events).</param>
/// <param name="Phase">The phase the state belongs to.</param>
/// <param name="LabelKey">The text key of its name.</param>
/// <param name="Tone">The colour of its badge.</param>
public sealed record DocumentState(string Key, DocumentPhase Phase, string LabelKey, DocumentTone Tone = DocumentTone.Neutral);

/// <summary>
/// A transition of a document type: the action <paramref name="Action"/> leads from <paramref name="From"/> to <paramref name="To"/>, with an
/// effect, maybe a reason and a right of its own.
/// </summary>
/// <param name="Action">The action, lower case (<c>issue</c>, <c>send</c>); the API calls it as <c>POST …/{id}/actions/{action}</c>.</param>
/// <param name="From">The state it starts in.</param>
/// <param name="To">The state it leads to.</param>
/// <param name="Effect">What it does besides the state.</param>
/// <param name="RequiresReason">Whether the one who acts must give a reason (stored as the reason of the state).</param>
/// <param name="Permission">The right it needs; null takes the right of the document type (write, or issue for <see cref="DocumentEffect.Issue"/>).</param>
/// <param name="LabelKey">The text key of the button; null shows the action.</param>
/// <param name="OffersReason">Whether the pages ask for a reason that may stay empty (one that must be given says <paramref name="RequiresReason"/>).</param>
public sealed record DocumentTransition(
    string Action,
    string From,
    string To,
    DocumentEffect Effect = DocumentEffect.None,
    bool RequiresReason = false,
    string? Permission = null,
    string? LabelKey = null,
    bool OffersReason = false);

/// <summary>
/// The states and transitions of a document type, checked: every state has a phase and a unique key, there is exactly one state of phase
/// <see cref="DocumentPhase.Draft"/> (the state a new document starts in), every action is unique per state it starts from, a transition
/// with <see cref="DocumentEffect.Issue"/> leads from a draft to an issued state, one with <see cref="DocumentEffect.Cancel"/> from a draft or an
/// issued state to a cancelled one (an order nobody confirmed is given up and keeps its number, V-06), one with
/// <see cref="DocumentEffect.Counter"/> from an issued state to the cancelled state of the type, and one without an effect stays in its phase. So no
/// way through the states has more than one issue.
/// </summary>
public sealed class DocumentFlow
{
    /// <summary>The flow of <paramref name="states"/> and <paramref name="transitions"/>.</summary>
    /// <exception cref="ArgumentException">The flow has problems (<see cref="Problems"/>): a programming error of the document type.</exception>
    public DocumentFlow(IEnumerable<DocumentState> states, IEnumerable<DocumentTransition> transitions, string? cancelledState = null)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(transitions);
        States = [.. states];
        Transitions = [.. transitions];
        var problems = Problems(States, Transitions, cancelledState);
        if (problems.Count > 0)
        {
            throw new ArgumentException("The states of the document type are wrong: " + string.Join(" ", problems), nameof(states));
        }

        Initial = States.Single(s => s.Phase == DocumentPhase.Draft);
    }

    /// <summary>The states, in their order.</summary>
    public IReadOnlyList<DocumentState> States { get; }

    /// <summary>The transitions, in their order.</summary>
    public IReadOnlyList<DocumentTransition> Transitions { get; }

    /// <summary>The state a new document starts in: the one state of phase <see cref="DocumentPhase.Draft"/>.</summary>
    public DocumentState Initial { get; }

    /// <summary>The state <paramref name="key"/>; null when the type has none.</summary>
    public DocumentState? State(string? key) => States.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal));

    /// <summary>The transitions that start in <paramref name="state"/>, in their order.</summary>
    public IReadOnlyList<DocumentTransition> Allowed(string? state) =>
        [.. Transitions.Where(t => string.Equals(t.From, state, StringComparison.Ordinal))];

    /// <summary>The transition of <paramref name="action"/> from <paramref name="state"/>; null when the action is not allowed there.</summary>
    public DocumentTransition? Find(string? state, string? action) =>
        Transitions.FirstOrDefault(t => string.Equals(t.From, state, StringComparison.Ordinal) && string.Equals(t.Action, action, StringComparison.Ordinal));

    /// <summary>What is wrong with a flow, as sentences for the developer of the type; empty when all is well.</summary>
    /// <param name="states">The states.</param>
    /// <param name="transitions">The transitions.</param>
    /// <param name="cancelledState">The state a document takes when a counter document took it back completely; null when the type has none.</param>
    public static IReadOnlyList<string> Problems(IReadOnlyList<DocumentState> states, IReadOnlyList<DocumentTransition> transitions, string? cancelledState = null)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(transitions);
        var problems = new List<string>();
        var byKey = new Dictionary<string, DocumentState>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            if (string.IsNullOrWhiteSpace(state.Key))
            {
                problems.Add("A state has no key.");
            }
            else if (!byKey.TryAdd(state.Key, state))
            {
                problems.Add($"The state '{state.Key}' is there twice.");
            }

            if (!Enum.IsDefined(state.Phase))
            {
                problems.Add($"The state '{state.Key}' has no phase.");
            }
        }

        var drafts = states.Count(s => s.Phase == DocumentPhase.Draft);
        if (drafts != 1)
        {
            problems.Add($"A document type needs exactly one state of phase Draft (the initial state), not {drafts}.");
        }

        var seen = new HashSet<(string, string)>();
        foreach (var t in transitions)
        {
            if (string.IsNullOrWhiteSpace(t.Action))
            {
                problems.Add($"A transition from '{t.From}' has no action.");
                continue;
            }

            if (!seen.Add((t.From, t.Action)))
            {
                problems.Add($"The action '{t.Action}' leaves the state '{t.From}' twice.");
            }

            if (!byKey.TryGetValue(t.From, out var from) || !byKey.TryGetValue(t.To, out var to))
            {
                problems.Add($"The action '{t.Action}' names an unknown state ('{t.From}' -> '{t.To}').");
                continue;
            }

            var expected = t.Effect switch
            {
                DocumentEffect.Issue => (DocumentPhase.Draft, DocumentPhase.Issued),
                DocumentEffect.Cancel => (from.Phase == DocumentPhase.Draft ? DocumentPhase.Draft : DocumentPhase.Issued, DocumentPhase.Cancelled),
                DocumentEffect.Counter => (DocumentPhase.Issued, DocumentPhase.Cancelled),
                _ => (from.Phase, from.Phase),
            };
            if ((from.Phase, to.Phase) != expected)
            {
                problems.Add($"The action '{t.Action}' ({t.Effect}) leads from {from.Phase} to {to.Phase}; it must lead from {expected.Item1} to {expected.Item2}.");
            }
            else if (t.Effect == DocumentEffect.Counter && t.To != cancelledState)
            {
                problems.Add($"The action '{t.Action}' ({t.Effect}) must lead to the cancelled state of the type ('{cancelledState}'), not to '{t.To}'.");
            }
        }

        if (cancelledState is not null && (!byKey.TryGetValue(cancelledState, out var cancelled) || cancelled.Phase != DocumentPhase.Cancelled))
        {
            problems.Add($"The cancelled state '{cancelledState}' must be a state of phase Cancelled.");
        }

        return problems;
    }
}
