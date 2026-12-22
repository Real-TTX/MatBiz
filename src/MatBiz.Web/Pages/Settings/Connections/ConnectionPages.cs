using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The base of the pages under <c>/Settings/Connections</c> (C-04): a connection holds for the whole installation, so every handler answers 403 to
/// anybody but an administrator of the installation (<see cref="BizActor.IsAdmin"/>); no right of a company is enough.
/// </summary>
public abstract class ConnectionPageModel(IBizHost host) : UiPageModel
{
    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!host.Actor.IsAdmin)
        {
            context.Result = StatusCode(StatusCodes.Status403Forbidden);
        }
    }
}

/// <summary>How a connection looks.</summary>
public static class ConnectionView
{
    /// <summary>The classes of the pill of a state.</summary>
    public static string PillClass(ConnectionState state) => state switch
    {
        ConnectionState.Connected => "mat-pill mat-pill--ok",
        ConnectionState.Problem => "mat-pill mat-pill--warn",
        _ => "mat-pill",
    };
}
