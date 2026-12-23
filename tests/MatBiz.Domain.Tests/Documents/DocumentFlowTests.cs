using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

public sealed class DocumentFlowTests
{
    private static readonly DocumentState[] States =
    [
        new("draft", DocumentPhase.Draft, "x.State.Draft"),
        new("open", DocumentPhase.Issued, "x.State.Open", DocumentTone.Info),
        new("paid", DocumentPhase.Issued, "x.State.Paid", DocumentTone.Success),
        new("cancelled", DocumentPhase.Cancelled, "x.State.Cancelled", DocumentTone.Danger),
    ];

    private static readonly DocumentTransition[] Transitions =
    [
        new("issue", "draft", "open", DocumentEffect.Issue),
        new("pay", "open", "paid"),
        new("reopen", "paid", "open"),
        new("void", "open", "cancelled", DocumentEffect.Cancel, RequiresReason: true),
    ];

    [Fact]
    public void A_good_flow_names_its_initial_state_and_the_allowed_actions()
    {
        var flow = new DocumentFlow(States, Transitions, "cancelled");

        Assert.Equal("draft", flow.Initial.Key);
        Assert.Equal(["issue"], flow.Allowed("draft").Select(t => t.Action));
        Assert.Equal(["pay", "void"], flow.Allowed("open").Select(t => t.Action));
        Assert.Empty(flow.Allowed("cancelled"));
        Assert.Equal("paid", flow.Find("open", "pay")!.To);
        Assert.Null(flow.Find("draft", "pay"));
        Assert.Equal(DocumentPhase.Issued, flow.State("paid")!.Phase);
        Assert.Null(flow.State("unknown"));
    }

    [Fact]
    public void Exactly_one_draft_state_is_the_initial_state()
    {
        Assert.Contains(DocumentFlow.Problems([.. States.Skip(1)], []), p => p.Contains("exactly one state of phase Draft", StringComparison.Ordinal));
        Assert.NotEmpty(DocumentFlow.Problems([.. States, new("draft2", DocumentPhase.Draft, "x")], []));
        Assert.Throws<ArgumentException>(() => new DocumentFlow([.. States.Skip(1)], []));
    }

    [Fact]
    public void Keys_and_actions_are_unique()
    {
        Assert.NotEmpty(DocumentFlow.Problems([.. States, new("open", DocumentPhase.Issued, "x")], Transitions));
        Assert.NotEmpty(DocumentFlow.Problems(States, [.. Transitions, new("pay", "open", "cancelled", DocumentEffect.Cancel)]));
        Assert.NotEmpty(DocumentFlow.Problems(States, [new("go", "draft", "nowhere", DocumentEffect.Issue)]));
        Assert.NotEmpty(DocumentFlow.Problems(States, [new(" ", "draft", "open", DocumentEffect.Issue)]));
    }

    [Theory]
    [InlineData("draft", "open", DocumentEffect.None)]
    [InlineData("open", "paid", DocumentEffect.Issue)]
    [InlineData("open", "paid", DocumentEffect.Cancel)]
    [InlineData("cancelled", "cancelled", DocumentEffect.Cancel)]
    [InlineData("draft", "cancelled", DocumentEffect.None)]
    [InlineData("open", "draft", DocumentEffect.None)]
    [InlineData("cancelled", "open", DocumentEffect.None)]
    public void A_transition_changes_the_phase_only_through_its_effect(string from, string to, DocumentEffect effect)
    {
        // so no way through the states issues twice: once issued, nothing leads back to a draft
        Assert.NotEmpty(DocumentFlow.Problems(States, [new("go", from, to, effect)]));
    }

    [Fact]
    public void A_draft_can_be_cancelled_and_never_comes_back()
    {
        var flow = new DocumentFlow(States, [.. Transitions, new("drop", "draft", "cancelled", DocumentEffect.Cancel, RequiresReason: true)], "cancelled");

        Assert.Equal(["issue", "drop"], flow.Allowed("draft").Select(t => t.Action));
        Assert.Empty(flow.Allowed("cancelled"));
    }

    [Fact]
    public void The_cancelled_state_must_be_of_phase_cancelled()
    {
        Assert.NotEmpty(DocumentFlow.Problems(States, Transitions, "paid"));
        Assert.NotEmpty(DocumentFlow.Problems(States, Transitions, "gone"));
        Assert.Empty(DocumentFlow.Problems(States, Transitions, "cancelled"));
    }
}
