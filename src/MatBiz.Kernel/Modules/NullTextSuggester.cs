using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="ITextSuggester"/> while the module <c>assistant</c> is off in the company (or not installed): no form shows a button.</summary>
public sealed class NullTextSuggester : ITextSuggester
{
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(false);

    public Task<TextSuggestionDto> SuggestAsync(TextSuggestionInput input, CancellationToken ct = default) => throw Off();

    public Task<TextSuggestionDto> AcceptAsync(Guid id, CancellationToken ct = default) => throw Off();

    public Task DiscardAsync(Guid id, CancellationToken ct = default) => throw Off();

    private static BizException Off() => new("module_off", "modules.Error.Off");
}
