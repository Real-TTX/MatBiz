using MatBiz.Web.Services;
using MatBiz.Sdk.Ui;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Services.Auth;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Account;

public sealed class LogoutModel(SignInService signIn, IAuditLog audit) : PageModelBase
{
    /// <summary>Signing out changes state, so it is a POST (with the anti-forgery token of the menu): a link from another site cannot do it.</summary>
    public IActionResult OnGet() => RedirectToPage("/Index");

    public async Task<IActionResult> OnPostAsync()
    {
        await audit.WriteAsync("signout");
        await signIn.EndSessionAsync(HttpContext);
        return RedirectToPage("/Account/Login");
    }
}
