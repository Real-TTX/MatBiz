using MatBiz.Contracts.Records;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>A subscription (<c>/subscriptions/Details?id=</c>, or <c>?run=</c> for the one of a run) with the tabs template, contract and runs.</summary>
[RequireRight(SubscriptionsModule.Read)]
public sealed class DetailsModel(SubscriptionService subscriptions, SubscriptionRunner runner, IRecordContributions contributions, IBizHost host) : SubscriptionPageModel(host)
{
    public const string TemplateTab = "template";

    public const string ContractTab = "contract";

    public const string RunsTab = "runs";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>The date the person saw when it ran the subscription.</summary>
    [BindProperty]
    public DateOnly? Date { get; set; }

    public SubscriptionDto Subscription { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public IReadOnlyList<SubscriptionRunDto> Runs { get; private set; } = [];

    public IReadOnlyList<DateOnly> Upcoming { get; private set; } = [];

    /// <summary>When the contract ends if it is cancelled today.</summary>
    public DateOnly? EarliestEnd { get; private set; }

    /// <summary>The language of the person.</summary>
    public string PageLanguage => Language;

    public Task<IActionResult> OnGetAsync(Guid? run, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (run is { } of)
            {
                return await runner.OfRunAsync(of, ct) is { } found ? Redirect(SubscriptionView.Details(found.SubscriptionId, RunsTab)) : NotFound();
            }

            if (await subscriptions.GetAsync(Id, ct) is not { } subscription)
            {
                return NotFound();
            }

            Subscription = subscription;
            Tab = Tab is ContractTab or RunsTab ? Tab : TemplateTab;
            RecordTabDto Own(string key, string icon) => new(key, Text.T("subscriptions.Tab." + key), icon, SubscriptionView.Details(Id, key == TemplateTab ? null : key), null);
            Tabs = await RecordView.TabsAsync(
                contributions,
                new RecordRef(SubscriptionsNames.SubscriptionRecord, Id),
                [Own(TemplateTab, "file-text"), Own(ContractTab, "edit"), Own(RunsTab, "clock")],
                Tab,
                ct);
            switch (Tab)
            {
                case RunsTab:
                    Runs = await runner.RunsAsync(Id, ct);
                    break;
                case ContractTab when subscription.Status != SubscriptionStatus.Ended:
                    EarliestEnd = await subscriptions.EarliestEndAsync(Id, null, ct);
                    break;
                case TemplateTab when subscription.Lines.Count > 0:
                    Upcoming = await subscriptions.UpcomingAsync(Id, 6, ct);
                    break;
            }

            return Page();
        },
        BackTo(SubscriptionsModule.Pages));

    /// <summary>"Jetzt ausf\u00fchren", "Erneut ausf\u00fchren": the invoice of the date the person saw, once.</summary>
    public Task<IActionResult> OnPostRunAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await runner.RunAsync(Id, manual: true, Date, ct);
            if (result.Error is { } error)
            {
                FlashError(error);
                return Redirect(SubscriptionView.Details(Id));
            }

            Flash(result.DocumentNumber is { } number ? Text.T("subscriptions.Flash.Issued", number) : result.Note ?? Text.T("subscriptions.Flash.Drafted"));
            return Redirect(SubscriptionView.Details(Id, RunsTab));
        },
        BackTo(SubscriptionView.Details(Id)));

    public Task<IActionResult> OnPostPauseAsync(CancellationToken ct) => DoAsync(() => subscriptions.PauseAsync(Id, null, ct), "subscriptions.Flash.Paused");

    public Task<IActionResult> OnPostResumeAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            Flash(Text.T("subscriptions.Flash.Started", SubscriptionView.Day((await subscriptions.ResumeAsync(Id, null, ct)).NextRunDate)));
            return Redirect(SubscriptionView.Details(Id));
        },

        // the form has the field that is missing
        ex => BackTo(ex.Field is nameof(SubscriptionInput.ExemptionReason) or nameof(SubscriptionInput.ContactId) ? SubscriptionView.Edit(Id) : SubscriptionView.Details(Id))(ex));

    public Task<IActionResult> OnPostEndAsync(CancellationToken ct) => DoAsync(() => subscriptions.EndAsync(Id, null, ct), "subscriptions.Flash.Ended");

    private Task<IActionResult> DoAsync(Func<Task> action, string flash) => TryAsync(
        async () =>
        {
            await action();
            Flash(Text.T(flash));
            return Redirect(SubscriptionView.Details(Id));
        },
        BackTo(SubscriptionView.Details(Id)));
}
