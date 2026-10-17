using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Web.Pages.Share;

/// <summary>
/// The page behind a share link (the role "Anonym"): one record, read only, drawn from what its module's share provider returns. It says in words why
/// it cannot show something (a link that has run out is no secret); a password, when the link has one, comes before anything else.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting("signin")]
public sealed class IndexModel(ShareService shares, TimeProvider clock) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public Guid Token { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public ShareLink Link { get; private set; } = null!;

    public ShareState State { get; private set; } = ShareState.Unknown;

    public bool NeedsPassword { get; private set; }

    public bool Locked { get; private set; }

    public SharedResource? Resource { get; private set; }

    public string RemainingText => ShareService.Remaining(Link, clock.GetUtcNow().UtcDateTime);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await InitAsync())
        {
            Resource = await shares.LoadAsync(Link, HttpContext.RequestAborted);
            if (Resource is null)
            {
                State = ShareState.Unknown;
            }
            else
            {
                await shares.CountViewAsync(Link, HttpContext.RequestAborted);
            }
        }

        if (State != ShareState.Active)
        {
            Response.StatusCode = State == ShareState.Unknown ? StatusCodes.Status404NotFound : StatusCodes.Status410Gone;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostPasswordAsync()
    {
        await InitAsync();
        if (State != ShareState.Active)
        {
            return Page();
        }

        if (!NeedsPassword || shares.TryPassword(Link, Password, HttpContext))
        {
            return RedirectToPage(new { token = Token });
        }

        Locked = shares.IsLocked(Link);
        ModelState.AddModelError(nameof(Password), Locked ? "Zu viele falsche Versuche. Bitte warte einige Minuten." : "Das Passwort stimmt nicht.");
        return Page();
    }

    /// <summary>True when the record may be shown now.</summary>
    private async Task<bool> InitAsync()
    {
        ViewData["Title"] = "Freigabe";
        ViewData["Wide"] = true;
        var resolution = await shares.ResolveAsync(Token, HttpContext.RequestAborted);
        State = resolution.State;
        if (resolution.Link is null)
        {
            return false;
        }

        Link = resolution.Link;
        ViewData["Title"] = Link.Title;
        if (State != ShareState.Active)
        {
            return false;
        }

        NeedsPassword = shares.NeedsPassword(Link, HttpContext);
        Locked = shares.IsLocked(Link);
        return !NeedsPassword;
    }
}
