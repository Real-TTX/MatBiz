using MatBiz.Contracts.Assistant;

namespace MatBiz.Assistant.Business;

/// <summary><see cref="ITextSuggester"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest).</summary>
internal sealed class TextSuggester(AssistantAccess access, AssistantService assistant) : ITextSuggester
{
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => access.IsAvailableAsync(AssistantModule.TextsKey, ct);

    public Task<TextSuggestionDto> SuggestAsync(TextSuggestionInput input, CancellationToken ct = default) => assistant.SuggestTextAsync(input, ct);

    public async Task<TextSuggestionDto> AcceptAsync(Guid id, CancellationToken ct = default)
    {
        var proposal = await assistant.AcceptAsync(id, ct);
        return proposal.Text is { } text ? new TextSuggestionDto(proposal.Id, proposal.Kind, text, proposal.Model) : throw AssistantService.NotFound();
    }

    public Task DiscardAsync(Guid id, CancellationToken ct = default) => assistant.DiscardAsync(id, ct);
}
