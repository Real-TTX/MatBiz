using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions;

/// <summary>What the pages of the module share: who acts, and what a refusal of a service becomes.</summary>
public abstract class SubscriptionPageModel(IBizHost host) : UiPageModel
{
    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>
    /// Runs <paramref name="action"/>: without the right 403, what is not there 404; everything else it refuses is <paramref name="refused"/>'s, which draws the
    /// form again or goes back with a message.
    /// </summary>
    protected async Task<IActionResult> TryAsync(Func<Task<IActionResult>> action, Func<BizException, Task<IActionResult>> refused)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(refused);
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code is "not_found" or "no_company" && ex.Field is null)
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            return await refused(ex);
        }
    }

    /// <summary>Goes back to <paramref name="href"/>, which says why nothing was done.</summary>
    protected Func<BizException, Task<IActionResult>> BackTo(string href) => ex =>
    {
        FlashError(Said(ex));
        return Task.FromResult<IActionResult>(Redirect(href));
    };

    /// <summary>A refusal in the language of the person.</summary>
    protected static string Said(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return Text.T(ex.TextKey, [.. ex.Args]);
    }
}
