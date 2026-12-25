using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax;

/// <summary>What the pages of the module share: who acts, the period of the address, files, and what a refusal of a service becomes.</summary>
public abstract class TaxPageModel(IBizHost host) : UiPageModel
{
    /// <summary>The period of the address (<c>2026-11</c>, <c>2026-Q4</c>); empty or unreadable for the last one that is over.</summary>
    [BindProperty(SupportsGet = true, Name = "period")]
    public string? PeriodText { get; set; }

    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>The period of the address, else <paramref name="last"/>.</summary>
    protected TaxPeriod PeriodOr(TaxPeriod last) => TaxPeriod.TryParse(PeriodText?.Trim(), out var period) ? period : last;

    /// <summary>A file to take away.</summary>
    protected FileStreamResult Download((string Name, byte[] Content) file, string type)
    {
        FileDownload.Prepare(Response, new FileContent(new MemoryStream(file.Content), file.Name, type));
        return new FileStreamResult(new MemoryStream(file.Content), type);
    }

    /// <summary>Runs <paramref name="action"/>; what it refuses is shown at its field and the page comes again (<paramref name="again"/>).</summary>
    protected async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>>? again = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (host.Actor.CompanyId is null)
        {
            return Redirect("/");
        }

        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex) when (again is not null)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await again();
        }
    }
}
