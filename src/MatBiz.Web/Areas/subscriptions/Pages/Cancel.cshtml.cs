using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>The notice of a contract (<c>/subscriptions/Cancel?id=</c>): the day it came in, and the end that follows from the terms.</summary>
[RequireRight(SubscriptionsModule.Write)]
public sealed class CancelModel(SubscriptionService subscriptions, ICompanyClock clock, IBizHost host) : SubscriptionPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The day the notice came in; today when empty.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? On { get; set; }

    public SubscriptionDto Subscription { get; private set; } = null!;

    /// <summary>When the contract ends.</summary>
    public DateOnly Ends { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(SubscriptionView.Details(Id, DetailsModel.ContractTab)));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var saved = await subscriptions.CancelContractAsync(Id, On, null, ct);
            Flash(Text.T("subscriptions.Flash.Cancelled", SubscriptionView.Day(saved.EndDate)));
            return Redirect(SubscriptionView.Details(Id, DetailsModel.ContractTab));
        },
        BackTo(SubscriptionView.Details(Id, DetailsModel.ContractTab)));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await subscriptions.GetAsync(Id, ct) is not { } found)
        {
            return NotFound();
        }

        if (found.Status == SubscriptionStatus.Ended)
        {
            return Redirect(SubscriptionView.Details(Id, DetailsModel.ContractTab));
        }

        Subscription = found;
        On ??= await clock.TodayAsync(ct);
        Ends = await subscriptions.EarliestEndAsync(Id, On, ct);
        return Page();
    }
}
