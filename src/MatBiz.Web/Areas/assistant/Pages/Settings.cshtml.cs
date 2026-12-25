using MatBiz.Assistant;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Settings;
using MatBiz.Web.Hosting;
using MatBiz.Web.Pages.Settings;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatBiz.Web.Areas.Assistant.Pages;

/// <summary>The settings of the assistant (<c>/assistant/Settings</c>): the form of <c>/Settings/Module</c> with the sentence that says what leaves the house, and to where.</summary>
[RequireRight(AssistantRights.Manage)]
public sealed class SettingsModel(SettingsService settings, IAiGateway gateway) : SettingsFormPageModel(settings)
{
    /// <summary>The host the data go to; null without a connection.</summary>
    public string? Target { get; private set; }

    protected override string ModuleId => ModuleIds.Assistant;

    protected override string PageUrl => AssistantModule.SettingsPage;

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        Target = (await gateway.ServiceAsync(HttpContext.RequestAborted))?.Host;
        await base.OnPageHandlerExecutionAsync(context, next);
    }
}
