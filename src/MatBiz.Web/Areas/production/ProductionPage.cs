using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production;

/// <summary>What the pages of the module share: who acts, reading a quantity, and what a refusal of a service becomes.</summary>
public abstract class ProductionPage(IBizHost host) : UiPageModel
{
    /// <summary>Whether the one who acts may make orders and work on them.</summary>
    public bool CanWrite => host.Actor.Has(ProductionModule.Write);

    /// <summary>Whether the one who acts may change bills of materials.</summary>
    public bool CanBoms => host.Actor.Has(ProductionModule.Boms);

    /// <summary>A quantity typed into the form; text that is no number stands as an error at <paramref name="field"/>.</summary>
    protected decimal? Number(string? text, string field)
    {
        var value = ProductionView.Read(text, out var valid);
        if (!valid)
        {
            AddError(field, Text.T("production.Error.Number"));
        }

        return value;
    }

    /// <summary>
    /// Runs <paramref name="action"/>: without the right 403, what is not there 404; everything else it refuses is <paramref name="refused"/>'s, which draws the form again
    /// or goes back with a message.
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

    /// <summary>Goes to <paramref name="href"/>, which says why nothing was done.</summary>
    protected Func<BizException, Task<IActionResult>> BackTo(string href) => ex =>
    {
        FlashError(Said(ex));
        return Task.FromResult<IActionResult>(Redirect(href));
    };

    /// <summary>A refusal in the language of the person.</summary>
    protected static string Said(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return Text.T(ex.TextKey, [.. ex.Args.Select(a => a is decimal number ? ProductionView.Quantity(number) : a)]);
    }
}
