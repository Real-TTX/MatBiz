using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments;

/// <summary>What the forms of the module share: who acts, amounts as a person types them, and what a refusal of a service becomes.</summary>
public abstract class PaymentPageModel(IBizHost host) : UiPageModel
{
    /// <summary>The id of the booking this form makes: sent twice, it books once.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    /// <summary>Who acts.</summary>
    protected BizActor Actor => host.Actor;

    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>Whether no <paramref name="right"/> is missing; the page answers 403 else.</summary>
    protected bool May(params string[] rights) => rights.All(host.Actor.Has);

    /// <summary>403.</summary>
    protected StatusCodeResult Forbidden() => StatusCode(StatusCodes.Status403Forbidden);

    /// <summary>A form starts with an id of its own.</summary>
    protected void NewKey() => Key = Key == Guid.Empty ? Guid.CreateVersion7() : Key;

    /// <summary>The amount a person typed; an error at <paramref name="field"/> when it is none.</summary>
    protected decimal? ReadAmount(string? text, string field)
    {
        if (DocumentFormat.TryRead(text, Language, out var amount))
        {
            return amount;
        }

        AddError(field, Text.T("payments.Error.InvalidAmount"));
        return null;
    }

    /// <summary>Leads on to <paramref name="href"/> because there is nothing to do here any more; what a service refused goes along and is said there.</summary>
    protected RedirectResult Leave(string href)
    {
        if (ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault() is { } error)
        {
            FlashError(error.ErrorMessage);
        }

        return Redirect(href);
    }

    /// <summary>
    /// Runs <paramref name="action"/>; what it refuses is shown at its field and the form comes again (<paramref name="again"/>). A form sent twice leads where the
    /// first one went (<paramref name="twice"/>), which says that it was booked already.
    /// </summary>
    protected async Task<IActionResult> BookAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>> again, Func<string>? twice = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(again);
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return Forbidden();
        }
        catch (BizException ex) when (ex.Code is "not_found" or "item_not_found")
        {
            return NotFound();
        }
        catch (BizException ex) when (ex.Code == "id_taken" && twice is not null)
        {
            // nothing new was booked, whatever stands in the form now
            AddError(null, Text.T(ex.TextKey));
            return Leave(twice());
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await again();
        }
    }
}
