using System.Text.Encodings.Web;
using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Html;

namespace MatBiz.Host.Shell;

/// <summary>
/// The attributes of <c>&lt;html&gt;</c> on every page of the host's layouts: the language, the app (<c>data-app</c>, whose accent <c>app.css</c> sets), MatUi's
/// look <c>airy</c> and density <c>compact</c>, and the words matui.js writes itself (its dialogs, the messages of a form, the theme button) from the text
/// catalogue in the language of the request; the theme of a signed-in person (K-03) as <c>data-theme</c>. For the installable app (K-23) the version
/// of the service worker (<c>data-sw</c>: build and hash of the sprite), the words of pwa.js (<c>data-net-*</c>) and, on the sign-in page,
/// <c>data-clear-kept</c> (the kept pages of the person before go).
/// </summary>
public sealed class ShellRoot(HtmlEncoder encoder, IHttpContextAccessor accessor, Assets assets)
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
        ("data-net-back", "host.Shell.Offline.Back"),
        ("data-net-still", "host.Shell.Offline.StillOffline"),
        ("data-net-connecting", "host.Shell.Offline.Connecting"),
        ("data-net-not-saved", "host.Shell.Offline.NotSaved"),
        ("data-net-copy", "host.Shell.Offline.CopyFrom"),
    ];

    /// <summary>The version of the service worker: the build and the hash of MatUi's sprite (a new build or a new MatUi is a new worker).</summary>
    public string WorkerVersion => AppInfo.Version + "-" + assets.Hash;

    /// <summary>The attributes, encoded, for <c>&lt;html @Root.Attributes()&gt;</c>; <paramref name="clearKept"/> on the sign-in page.</summary>
    public IHtmlContent Attributes(bool clearKept = false)
    {
        var language = BizLanguages.Current;
        var parts = new List<string>
        {
            Attribute("lang", language),
            Attribute("data-app", AppPlatform.AppId),
            Attribute("data-look", Look),
            Attribute("data-density", Density),
            Attribute("data-sw", WorkerVersion),
        };
        if (clearKept)
        {
            parts.Add("data-clear-kept");
        }

        if (SessionCookie.Current(accessor.HttpContext) is { Theme: "light" or "dark" } session)
        {
            parts.Add(Attribute("data-theme", session.Theme));
        }

        parts.AddRange(Words.Select(w => Attribute(w.Attribute, Text.In(language, w.Key))));
        return new HtmlString(string.Join(' ', parts));
    }

    /// <summary>
    /// The attributes of a page for somebody without an account (V-11): in <paramref name="language"/>, the language of the document, with nothing of the installable app
    /// and nothing of a session.
    /// </summary>
    public IHtmlContent PublicAttributes(string language)
    {
        var parts = new List<string>
        {
            Attribute("lang", language),
            Attribute("data-app", AppPlatform.AppId),
            Attribute("data-look", Look),
            Attribute("data-density", Density),
        };
        parts.AddRange(Words.Where(w => w.Attribute.StartsWith("data-msg-", StringComparison.Ordinal)).Select(w => Attribute(w.Attribute, Text.In(language, w.Key))));
        return new HtmlString(string.Join(' ', parts));
    }

    private string Attribute(string name, string value) => $"{name}=\"{encoder.Encode(value)}\"";
}
