using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Automation.Pages;

/// <summary>
/// The protocol of the runs (<c>/automation/Runs</c>): newest first, filtered by rule and state; <c>?id=</c> shows one run with its steps, and a
/// failed run can be run again (<c>?handler=Retry</c>, "Erneut ausführen"), which does only the steps that are missing.
/// </summary>
[RequireRight(AutomationModule.Read)]
public sealed class RunsModel(IBizHost host, RuleRunService runs, RuleService rules, IRecordLinks links) : UiPageModel
{
    /// <summary>The address of the protocol.</summary>
    public const string Href = "/automation/Runs";

    /// <summary>The run to show (or to run again).</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<RuleRunDto> Items { get; private set; } = [];

    /// <summary>The run of <see cref="Id"/> with its steps; null for none.</summary>
    public RuleRunDto? Run { get; private set; }

    /// <summary>Whether the person may run a run again.</summary>
    public bool CanManage => host.Actor.Has(AutomationModule.Manage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            Run = await runs.FindAsync(id, ct);
            if (Run is null)
            {
                return NotFound();
            }
        }

        var ruleText = ListQuery.Text(Request, "rule");
        var rule = Guid.TryParse(ruleText, out var ruleId) ? ruleId : (Guid?)null;
        var statusText = ListQuery.Choice(Request, "status", [.. Enum.GetNames<RuleRunStatus>()]);
        var status = Enum.TryParse<RuleRunStatus>(statusText, out var parsed) ? parsed : (RuleRunStatus?)null;
        var page = await runs.ListAsync(new RunQuery(rule, status, ListQuery.Page(Request)), ct);
        Items = page.Items;
        var all = (await rules.ListAsync(new RuleQuery(PageSize: 200), ct)).Items;
        Toolbar = new ToolbarModel
        {
            Id = "runs",
            Action = Href,
            Label = Text.T("automation.Runs.Title"),
            Noun = Text.T("automation.Runs.Noun"),
            NounOne = Text.T("automation.Runs.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters =
            [
                new FilterField("rule", Text.T("automation.Runs.Filter.Rule"), [.. all.Select(r => new FilterOption(r.Id.ToString(), r.Name))], rule?.ToString()),
                new FilterField("status", Text.T("automation.Runs.Filter.Status"), [.. Enum.GetValues<RuleRunStatus>().Select(s => new FilterOption(s.ToString(), Text.T("automation.Run." + s)))], statusText),
            ],
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public async Task<IActionResult> OnPostRetryAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || Id is not { } id)
        {
            return NotFound();
        }

        if (!CanManage)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            var run = await runs.RetryAsync(id, ct);
            if (run.Status == RuleRunStatus.Failed)
            {
                FlashError(Text.T("automation.Runs.RetryFailed", run.Error ?? string.Empty));
            }
            else
            {
                Flash(Text.T("automation.Runs.Retried"));
            }
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(Href + "?id=" + id.ToString("D"));
    }

    /// <summary>The page of the record a run is about; null when there is none (or its module is off).</summary>
    public string? HrefOf(RecordRef? record) => record is null ? null : links.HrefOf(record);

    /// <summary>The tone of the pill of a webhook's delivery.</summary>
    public static string Tone(MatBiz.Contracts.Events.DeliveryState state) => state switch
    {
        MatBiz.Contracts.Events.DeliveryState.Delivered => "ok",
        MatBiz.Contracts.Events.DeliveryState.Failed => "error",
        _ => "busy",
    };

    /// <summary>The tone of a run's pill.</summary>
    public static string Tone(RuleRunStatus status) => status switch
    {
        RuleRunStatus.Done => "ok",
        RuleRunStatus.Failed => "error",
        RuleRunStatus.Skipped => "plain",
        _ => "busy",
    };
}
