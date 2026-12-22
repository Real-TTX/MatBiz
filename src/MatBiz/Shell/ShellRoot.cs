using System.Text.Encodings.Web;
using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Html;

namespace MatBiz.Host.Shell;

/// <summary>
/// The attributes of <c>&lt;html&gt;</c> on every page of the host's layouts: the language, the app (<c>data-app</c>, whose accent <c>app.css</c> sets), MatUi's
/// look <c>airy</c> and density <c>compact</c>, and the words matui.js writes itself (its dialogs, the messages of a form, the theme button) from the text
/// catalogue in the language of the request; the theme of a signed-in person (K-03) as <c>data-theme</c>.
/// </summary>
public sealed class ShellRoot(HtmlEncoder encoder, IHttpContextAccessor accessor)
{
    /// <summary>MatUi's look of every page.</summary>
    public const string Look = "airy";

    /// <summary>MatUi's density of every page.</summary>
    public const string Density = "compact";

    private static readonly (string Attribute, string Key)[] Words =
    [
        ("data-dlg-ok", "host.Dialog.Ok"),
        ("data-dlg-cancel", "host.Dialog.Cancel"),
        ("data-dlg-close", "host.Dialog.Close"),
        ("data-dlg-confirm", "host.Dialog.Confirm"),
        ("data-dlg-notice", "host.Dialog.Notice"),
        ("data-dlg-input", "host.Dialog.Input"),
        ("data-msg-required", "host.Message.Required"),
        ("data-msg-type", "host.Message.Type"),
        ("data-msg-pattern", "host.Message.Pattern"),
        ("data-msg-range", "host.Message.Range"),
        ("data-copied", "host.Dialog.Copied"),
        ("data-theme-label", "host.Theme.Label"),
        ("data-theme-name-system", "host.Theme.System"),
        ("data-theme-name-light", "host.Theme.Light"),
        ("data-theme-name-dark", "host.Theme.Dark"),
    ];

    /// <summary>The attributes, encoded, for <c>&lt;html @Root.Attributes()&gt;</c>.</summary>
    public IHtmlContent Attributes()
    {
        var language = BizLanguages.Current;
        var parts = new List<string>
        {
            Attribute("lang", language),
            Attribute("data-app", AppPlatform.AppId),
            Attribute("data-look", Look),
            Attribute("data-density", Density),
        };
        if (SessionCookie.Current(accessor.HttpContext) is { Theme: "light" or "dark" } session)
        {
            parts.Add(Attribute("data-theme", session.Theme));
        }

        parts.AddRange(Words.Select(w => Attribute(w.Attribute, Text.In(language, w.Key))));
        return new HtmlString(string.Join(' ', parts));
    }

    private string Attribute(string name, string value) => $"{name}=\"{encoder.Encode(value)}\"";
}
