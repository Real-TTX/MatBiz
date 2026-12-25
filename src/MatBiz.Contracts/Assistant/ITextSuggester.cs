namespace MatBiz.Contracts.Assistant;

/// <summary>
/// What a form asks for a text (C-06). While the module <c>assistant</c> is off or the installation is connected with no service it is not available, and the form
/// shows no button. A suggestion fills at most one field of the open form; saving is up to the person.
/// </summary>
public interface ITextSuggester
{
    /// <summary>Whether the one who acts gets suggestions here: module on, connected, switched on, allowed. Asks nobody outside.</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct = default);

    /// <summary>A text for a field.</summary>
    /// <param name="input">What is on the screen.</param>
    /// <param name="ct">Stops waiting.</param>
    /// <exception cref="BizException">A code of <see cref="AssistantErrors"/>, <c>forbidden</c>, <c>invalid</c>.</exception>
    Task<TextSuggestionDto> SuggestAsync(TextSuggestionInput input, CancellationToken ct = default);

    /// <summary>The person takes it: the text the server kept, to be set in the form. Again gives the same.</summary>
    /// <exception cref="BizException"><c>not_found</c> (none, or of somebody else), <see cref="AssistantErrors.Decided"/>.</exception>
    Task<TextSuggestionDto> AcceptAsync(Guid id, CancellationToken ct = default);

    /// <summary>The person does not want it. Again is no error.</summary>
    /// <exception cref="BizException"><c>not_found</c> (none, or of somebody else), <see cref="AssistantErrors.Decided"/>.</exception>
    Task DiscardAsync(Guid id, CancellationToken ct = default);
}
