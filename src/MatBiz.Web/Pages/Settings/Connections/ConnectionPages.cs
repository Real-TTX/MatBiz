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
    /// <summary>The class of the room a card takes in the grid (C-10); nothing for a normal one.</summary>
    public static string? SizeClass(ConnectionCardSize size) => size switch
    {
        ConnectionCardSize.Wide => "mat-col-sm-2",
        ConnectionCardSize.Tall => "biz-tall",
        _ => null,
    };

    /// <summary>The classes of the box of a day.</summary>
    public static string DayClass(ConnectionDayState state) => state switch
    {
        ConnectionDayState.Ok => "mat-item__tile mat-item__tile--ok",
        ConnectionDayState.Failed => "mat-item__tile mat-item__tile--error",
        _ => "mat-item__tile",
    };

    /// <summary>The icon of a day: a state is never a colour alone.</summary>
    public static string DayIcon(ConnectionDayState state) => state switch
    {
        ConnectionDayState.Ok => "check",
        ConnectionDayState.Failed => "x",
        _ => "minus",
    };

    /// <summary>Whether an address leaves MatBiz: it opens beside it.</summary>
    public static bool IsOutside(string href)
    {
        ArgumentNullException.ThrowIfNull(href);
        return !href.StartsWith('/');
    }

    /// <summary>The classes of the pill of a state.</summary>
    public static string PillClass(ConnectionState state) => state switch
    {
        ConnectionState.Connected => "mat-pill mat-pill--ok",
        ConnectionState.Problem => "mat-pill mat-pill--warn",
        _ => "mat-pill",
    };
}
