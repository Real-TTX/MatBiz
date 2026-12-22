using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Automation.Pages;

/// <summary>
/// The rules of the company (<c>/automation</c>): name, trigger, how often each ran, its last run and its state (on, off, paused, an error), with a
/// search and a filter by state; a rule is switched on or off right here (<c>?handler=Activate</c>, <c>?handler=Deactivate</c>).
/// </summary>
[RequireRight(AutomationModule.Read)]
public sealed class IndexModel(IBizHost host, RuleService rules) : UiPageModel
{
    /// <summary>The address of the list.</summary>
    public const string Href = "/automation";

    /// <summary>The rule to switch.</summary>
    [BindProperty]
    public Guid? Id { get; set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<RuleDto> Items { get; private set; } = [];

    /// <summary>Whether the person may change rules.</summary>
    public bool CanManage => host.Actor.Has(AutomationModule.Manage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        var search = ListQuery.Text(Request, "q");
        var state = ListQuery.Choice(Request, "state", ["on", "off"]);
        var page = await rules.ListAsync(new RuleQuery(search, state switch { "on" => true, "off" => false, _ => null }, ListQuery.Page(Request)), ct);
        Items = page.Items;
        Toolbar = new ToolbarModel
        {
            Id = "rules",
            Action = Href,
            Label = Text.T("automation.Title"),
            Search = search,
            SearchPlaceholder = Text.T("automation.Search"),
            Noun = Text.T("automation.Noun"),
            NounOne = Text.T("automation.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters =
            [
                new FilterField("state", Text.T("automation.Filter.State"), [new FilterOption("on", Text.T("automation.State.On")), new FilterOption("off", Text.T("automation.State.Off"))], state),
            ],
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public Task<IActionResult> OnPostActivateAsync(CancellationToken ct) => SwitchAsync(true, ct);

    public Task<IActionResult> OnPostDeactivateAsync(CancellationToken ct) => SwitchAsync(false, ct);

    /// <summary>The tone and the text key of a rule's state.</summary>
    public static (string Tone, string Key) StateOf(RuleDto rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.PausedReason is not null)
        {
            return ("warn", "automation.State.Paused");
        }

        if (!rule.IsActive)
        {
            return ("plain", "automation.State.Off");
        }

        return rule.LastError is null ? ("ok", "automation.State.On") : ("error", "automation.State.Error");
    }

    private async Task<IActionResult> SwitchAsync(bool active, CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            var rule = await rules.SetActiveAsync(id, active, ct);
            Flash(Text.T(active ? "automation.Activated" : "automation.Deactivated", rule.Name));
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }

        return Redirect(Href);
    }
}
