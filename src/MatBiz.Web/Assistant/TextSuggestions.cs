using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Assistant;

/// <summary>The button "Text vorschlagen" at a field (partial <c>_TextSuggestion</c>, C-06).</summary>
/// <param name="Field">The name of the field the text is for (<c>Input.IntroText</c>).</param>
/// <param name="Href">The page with its query, that answers <c>handler=Suggest</c>.</param>
public sealed record TextSuggestionField(string Field, string Href)
{
    /// <summary>The address that does <paramref name="act"/> (<c>ask</c>, <c>take</c>, <c>drop</c>).</summary>
    public string UrlOf(string act, Guid? proposal = null) =>
        Href + (Href.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "handler=Suggest&field=" + Uri.EscapeDataString(Field) + "&act=" + act
        + (proposal is { } id ? "&proposal=" + id.ToString("D") : string.Empty);

    /// <summary>The id MatUi gives the field.</summary>
    public string Id => Field.Replace('.', '_');
}

/// <summary>What a page shows at a field after the button, without the script.</summary>
/// <param name="Field">The field.</param>
/// <param name="Proposal">The suggestion to take or to drop; null for none.</param>
/// <param name="Error">Why there is none, in words.</param>
public sealed record TextSuggestionState(string Field, TextSuggestionDto? Proposal = null, string? Error = null);

/// <summary>
/// The handler <c>Suggest</c> of a form with such a button: asks for a text, puts it into the form or drops it. It never saves: the person saves the form. The script
/// <c>assistant.js</c> gets JSON, without it the page comes again with everything that was typed.
/// </summary>
public static class TextSuggestions
{
    /// <summary>The key of <see cref="TextSuggestionState"/> in the view data.</summary>
    public const string Key = "TextSuggestion";

    /// <summary>Answers the button.</summary>
    /// <param name="page">The page.</param>
    /// <param name="texts">The assistant, or the kernel's that suggests nothing.</param>
    /// <param name="field">The name of the field.</param>
    /// <param name="act"><c>take</c>, <c>drop</c>, else a text is asked for.</param>
    /// <param name="proposal">The suggestion to take or to drop.</param>
    /// <param name="ask">What the text is about.</param>
    /// <param name="take">Puts a text into the form.</param>
    /// <param name="again">Draws the form again.</param>
    /// <param name="ct">The cancellation.</param>
    public static async Task<IActionResult> AnswerAsync(
        PageModel page, ITextSuggester texts, string field, string? act, Guid? proposal, Func<TextSuggestionInput> ask, Action<string> take, Func<Task<IActionResult>> again, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(again);
        var state = new TextSuggestionState(field);
        string? taken = null;
        try
        {
            switch (act)
            {
                case "take" when proposal is { } id:
                    taken = (await texts.AcceptAsync(id, ct)).Text;
                    break;
                case "drop" when proposal is { } id:
                    await texts.DiscardAsync(id, ct);
                    break;
                default:
                    state = state with { Proposal = await texts.SuggestAsync(ask(), ct) };
                    break;
            }
        }
        catch (BizException ex)
        {
            state = state with { Error = Text.T(ex.TextKey, [.. ex.Args]) };
        }

        if (page.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            return new JsonResult(new { id = state.Proposal?.Id, text = taken ?? state.Proposal?.Text, error = state.Error });
        }

        page.ModelState.Clear();
        if (taken is not null)
        {
            take(taken);
        }

        page.ViewData[Key] = state;
        return await again();
    }
}
