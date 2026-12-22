namespace MatBiz.Tests.Architecture;

/// <summary>The assertion of the architecture tests: no violation, else every violation in full, one per line (xUnit would cut them short).</summary>
public static class Expect
{
    /// <summary>Fails with every entry of <paramref name="violations"/> when there is one.</summary>
    public static void None(IEnumerable<string> violations)
    {
        var list = violations.ToList();
        Assert.True(list.Count == 0, $"{list.Count} violation(s):{Environment.NewLine}{string.Join(Environment.NewLine, list)}");
    }
}
