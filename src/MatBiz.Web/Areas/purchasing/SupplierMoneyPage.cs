using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What the forms share that book money at a paper of a supplier (W-04): the document they are about and what a refusal becomes.</summary>
public abstract class SupplierMoneyPage(PayablesService payables, ICompanyClock clock, IBizHost host) : PurchasingPage(host)
{
    /// <summary>The document (or the booking) the form is about.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The id of the booking this form makes: sent twice, it books once.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    /// <summary>What is open of the document.</summary>
    public PayableDto Balance { get; private set; } = null!;

    /// <summary>The services of the open items.</summary>
    protected PayablesService Payables => payables;

    /// <summary>The page of the document.</summary>
    public string BackHref => SupplierInvoiceView.Href(Balance.TypeId, Balance.InvoiceId);

    /// <summary>What the document is called: the number of the supplier.</summary>
    public string DocumentNumber => Balance.ExternalNumber ?? Balance.Number ?? string.Empty;

    /// <summary>Today, where the company is.</summary>
    protected Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    /// <summary>403.</summary>
    protected StatusCodeResult Forbidden() => StatusCode(StatusCodes.Status403Forbidden);

    /// <summary>Loads what is open of <paramref name="document"/>; false for a draft and for no such document.</summary>
    protected async Task<bool> LoadBalanceAsync(Guid document, CancellationToken ct)
    {
        if (await payables.GetAsync(document, ct) is not { } found)
        {
            return false;
        }

        Balance = found.Balance;
        Key = Key == Guid.Empty ? Guid.CreateVersion7() : Key;
        Date ??= await clock.TodayAsync(ct);
        return true;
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
    /// Runs <paramref name="action"/>; what it refuses stands at its field and the form comes again (<paramref name="again"/>). A form sent twice leads to the
    /// document, which says that it was booked already.
    /// </summary>
    protected async Task<IActionResult> BookAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>> again)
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
        catch (BizException ex) when (ex.Code is "not_found" or "no_company" or "not_approved")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Code == "id_taken" ? null : ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return ex.Code is "id_taken" or "nothing_open" && Balance is not null ? Leave(BackHref) : await again();
        }
    }
}
