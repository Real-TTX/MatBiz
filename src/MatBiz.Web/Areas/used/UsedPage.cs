using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used;

/// <summary>What the pages of used goods share: rights, amounts as a person types them, and what a refusal of a service becomes.</summary>
public abstract class UsedPage(IBizHost host) : UiPageModel
{
    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>The amount typed into <paramref name="field"/>; null for an empty field, an error at the field for text that is none.</summary>
    protected decimal? ReadAmount(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DocumentFormat.TryRead(text, Language, out var value))
        {
            return value;
        }

        AddError(field, Text.T("used.Error.Amount"));
        return null;
    }

    /// <summary>Runs <paramref name="action"/> unless the form has an error already; null when it went through, else the answer: the page with what was refused at its field.</summary>
    protected async Task<IActionResult?> TryAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            await action();
            return null;
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found" && ex.Field is null)
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Field is { } field && ModelState.ContainsKey(field) ? field : null, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }
    }
}
