using MatBiz.Rendering;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// What the stationery of a company is before it chooses (V-07). The host registers it with its accent (MatBiz: <c>AppPlatform.Accent</c>, the
/// one place of the colour); without one the paper's own default holds.
/// </summary>
public sealed class StationeryDefaults
{
    /// <summary>The accent of documents of a company that chose none.</summary>
    public string AccentColor { get; init; } = DocumentDesigns.DefaultAccent;
}
