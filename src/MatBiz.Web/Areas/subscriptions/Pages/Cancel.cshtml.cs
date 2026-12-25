using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>
/// The notice of a contract (<c>/subscriptions/Cancel?id=</c>): the day it came in, and the end that follows from the terms. The day in the field counts: when it leads
/// to another end than the one the page shows, the page says so and nothing is cancelled yet.
/// </summary>
[RequireRight(SubscriptionsModule.Write)]
public sealed class CancelModel(SubscriptionService subscriptions, ICompanyClock clock, IBizHost host) : SubscriptionPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The day the notice came in, as the field has it.</summary>
    [BindProperty]
    public string? On { get; set; }

    /// <summary>The end the page showed.</summary>
    [BindProperty]
    public string? Shown { get; set; }

    public SubscriptionDto Subscription { get; private set; } = null!;

    /// <summary>When the contract ends; null while the day in the field is none.</summary>
    public DateOnly? Ends { get; private set; }

    /// <summary>The last period when the contract ends within it: its invoice stays a draft.</summary>
    public (DateOnly From, DateOnly To)? Shortened { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => DoAsync(
        async () =>
        {
            On = DocumentFormat.Iso(await clock.TodayAsync(ct));
            await WorkOutAsync(ct);
            return Page();
        },
        ct);

    /// <summary>"Ende berechnen": nothing is saved.</summary>
    public Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => DoAsync(
        async () =>
        {
            await WorkOutAsync(ct);
            return Page();
        },
        ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => DoAsync(
        async () =>
        {
            if (await WorkOutAsync(ct) is not { } day)
            {
                return Page();
            }

            if (DocumentFormat.Iso(Ends) != Shown)
            {
                AddError("On", Text.T("subscriptions.Cancel.Changed"));
                return Page();
            }

            var saved = await subscriptions.CancelContractAsync(Id, day, null, ct);
            Flash(Text.T("subscriptions.Flash.Cancelled", SubscriptionView.Day(saved.EndDate)));
            return Redirect(SubscriptionView.Details(Id, DetailsModel.ContractTab));
        },
        ct);

    private Task<IActionResult> DoAsync(Func<Task<IActionResult>> action, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await subscriptions.GetAsync(Id, ct) is not { } found)
            {
                return NotFound();
            }

            Subscription = found;
            return found.Status == SubscriptionStatus.Ended ? Redirect(SubscriptionView.Details(Id, DetailsModel.ContractTab)) : await action();
        },
        BackTo(SubscriptionView.Details(Id, DetailsModel.ContractTab)));

    /// <summary>The end that follows from the day in the field; null, with the reason at the field, when that is no day.</summary>
    private async Task<DateOnly?> WorkOutAsync(CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(On, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            AddError("On", Text.T("subscriptions.Error.Date"));
            return null;
        }

        try
        {
            var ends = await subscriptions.EarliestEndAsync(Id, day, ct);
            (Ends, Shortened) = (ends, await subscriptions.ShortenedByAsync(Id, ends, ct));
            return day;
        }
        catch (BizException ex) when (ex.Field == nameof(CancelContractInput.CancelledOn))
        {
            AddError("On", Said(ex));
            return null;
        }
    }
}
