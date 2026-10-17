using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace MatBiz.Sdk.Ui;

/// <summary>The version of this build: "0.1.42-20261017", "nightly-42-20261017" or "local-20261017" (see Directory.Build.props).</summary>
public static class AppVersion
{
    public static string Current { get; } = Read();

    private static string Read()
    {
        var informational = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "local" : informational.Split('+')[0];
    }
}

/// <summary>Small helpers for the markup of the toolkit (MatUi): icons, avatars, stat tiles, status pills. Every module uses these, so all pages look alike.</summary>
public static partial class Ui
{
    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex NameRegex();

    /// <summary>An icon from the page's inline sprite. The name must exist in <c>matui-icons.svg</c> or in the app's own sprite (<c>mb-icons.svg</c>).</summary>
    public static IHtmlContent Icon(string name, string? extraClass = null)
    {
        if (!NameRegex().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is not an icon name.", nameof(name));
        }

        var cls = string.IsNullOrEmpty(extraClass) ? "mat-icon" : $"mat-icon {extraClass}";
        return new HtmlString($"<svg class=\"{cls}\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-{name}\"></use></svg>");
    }

    /// <summary>The logo tile of MatBiz: the module blocks on the accent colour.</summary>
    public static IHtmlContent Logo(string size = "md")
        => new HtmlString(
            $"<span class=\"mat-logo{(size == "md" ? "" : " mat-logo--" + size)} mb-logo\" role=\"img\" aria-label=\"MatBiz\">" +
            "<svg class=\"mat-icon\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-mb-logo\"></use></svg></span>");

    /// <summary>The first letters of a name, for an avatar.</summary>
    public static string Initials(string name) => Fmt.Initials(name);

    /// <summary>A status as a pill; <paramref name="tone"/> is ok, warn, error, info, busy, accent or plain. The text always says it, never only the colour.</summary>
    public static IHtmlContent Pill(string text, string tone = "plain")
        => new HtmlString($"<span class=\"mat-pill mat-pill--{WebUtility.HtmlEncode(tone)}\">{WebUtility.HtmlEncode(text)}</span>");

    /// <summary>A stat tile (dashboard): the label, the big number and a line below it. A tile with an address is a link.</summary>
    public static IHtmlContent Stat(string label, string value, string? note = null, string? icon = null, string? href = null, string? tone = null)
    {
        var tag = href is null ? "div" : "a";
        var link = href is null ? "" : $" href=\"{WebUtility.HtmlEncode(href)}\"";
        var cls = href is null ? "mat-card" : "mat-card mat-card--link";
        var iconHtml = icon is null ? "" : $"<span class=\"mb-stat__icon\">{Icon(icon).ToHtml()}</span>";
        var toneCls = tone is "warn" or "error" ? " mb-stat__note--" + tone : "";
        var noteHtml = string.IsNullOrWhiteSpace(note) ? "" : $"<span class=\"mat-stat__delta{toneCls}\">{WebUtility.HtmlEncode(note)}</span>";
        return new HtmlString(
            $"<{tag} class=\"{cls}\"{link}><div class=\"mat-card__body mat-stat\">{iconHtml}<span class=\"mat-stat__label\">{WebUtility.HtmlEncode(label)}</span>" +
            $"<span class=\"mat-stat__value\">{WebUtility.HtmlEncode(value)}</span>{noteHtml}</div></{tag}>");
    }

    /// <summary>Encoded text for a table cell; empty for null.</summary>
    public static IHtmlContent Text(string? text) => new HtmlString(WebUtility.HtmlEncode(text ?? string.Empty));

    /// <summary>A dash for "no value" in a cell.</summary>
    public static IHtmlContent None { get; } = new HtmlString("<span class=\"mat-muted\">–</span>");

    /// <summary>Text or the dash when it is empty.</summary>
    public static IHtmlContent TextOrNone(string? text) => string.IsNullOrWhiteSpace(text) ? None : Text(text);

    /// <summary>A link in a table cell.</summary>
    public static IHtmlContent Link(string text, string href)
        => new HtmlString($"<a href=\"{WebUtility.HtmlEncode(href)}\">{WebUtility.HtmlEncode(text)}</a>");

    /// <summary>A name with a second, quieter line below it.</summary>
    public static IHtmlContent NameWithSub(string text, string? href, string? sub)
    {
        var name = href is null ? WebUtility.HtmlEncode(text) : $"<a href=\"{WebUtility.HtmlEncode(href)}\">{WebUtility.HtmlEncode(text)}</a>";
        var small = string.IsNullOrWhiteSpace(sub) ? "" : $"<small class=\"mat-muted mb-sub\">{WebUtility.HtmlEncode(sub)}</small>";
        return new HtmlString($"<div class=\"mat-table__name mb-name\"><span>{name}</span>{small}</div>");
    }

    public static IHtmlContent Mono(string? text) => new HtmlString($"<span class=\"mat-mono\">{WebUtility.HtmlEncode(text ?? string.Empty)}</span>");

    /// <summary>Several pieces of markup after each other (a status pill and a second line, for example).</summary>
    public static IHtmlContent Concat(params IHtmlContent[] parts) => new HtmlString(string.Concat(parts.Select(p => p.ToHtml())));

    /// <summary>A meter with the value written next to it (never only on it). <paramref name="share"/> is 0 to 1.</summary>
    public static IHtmlContent Meter(decimal share, string label)
    {
        var percent = (int)Math.Round(Math.Clamp(share, 0m, 1m) * 100, MidpointRounding.AwayFromZero);
        return new HtmlString(
            $"<div class=\"mb-meter\"><div class=\"mat-meter mat-meter--sm\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"{percent}\" aria-label=\"{WebUtility.HtmlEncode(label)}\">" +
            $"<div class=\"mat-meter__fill\" data-value=\"{percent}\"></div></div><span class=\"mb-meter__text\">{percent} %</span></div>");
    }

    /// <summary>The round avatar with the initials of a person; the name is the tooltip and the label.</summary>
    public static IHtmlContent Avatar(string? name, string size = "")
    {
        var cls = string.IsNullOrEmpty(size) ? "mat-avatar" : $"mat-avatar mat-avatar--{size}";
        var shown = string.IsNullOrWhiteSpace(name) ? "Niemand" : name;
        return new HtmlString($"<span class=\"{cls}\" role=\"img\" aria-label=\"{WebUtility.HtmlEncode(shown)}\" data-tip=\"{WebUtility.HtmlEncode(shown)}\">{WebUtility.HtmlEncode(Fmt.Initials(name))}</span>");
    }

    /// <summary>A person with the avatar, for a table cell.</summary>
    public static IHtmlContent Person(string? name)
        => string.IsNullOrWhiteSpace(name)
            ? None
            : new HtmlString($"<span class=\"mb-person\">{Avatar(name, "sm").ToHtml()}<span>{WebUtility.HtmlEncode(name)}</span></span>");

    /// <summary>A yes or no with an icon and a word.</summary>
    public static IHtmlContent YesNo(bool value, string yes = "Ja", string no = "Nein")
        => value ? Pill(yes, "ok") : Pill(no, "plain");

    private static readonly Dictionary<string, string> Singulars = new(StringComparer.Ordinal)
    {
        ["Einträge"] = "Eintrag", ["Kunden"] = "Kunde", ["Ansprechpartner"] = "Ansprechpartner", ["Benutzer"] = "Benutzer", ["Mandanten"] = "Mandant",
        ["Module"] = "Modul", ["Plugins"] = "Plugin", ["Webhooks"] = "Webhook", ["Schlüssel"] = "Schlüssel", ["Pläne"] = "Plan", ["Ziele"] = "Ziel",
        ["Freigaben"] = "Freigabe", ["Sicherungen"] = "Sicherung", ["Ereignisse"] = "Ereignis", ["Notizen"] = "Notiz", ["Artikel"] = "Artikel", ["Kategorien"] = "Kategorie",
    };

    /// <summary>The name of the things in a list for a count: "1 Kunde", "3 Kunden". Names that are not known keep their plural.</summary>
    public static string CountNoun(long count, string plural) => $"{Fmt.Integer(count)} {(count == 1 && Singulars.TryGetValue(plural, out var one) ? one : plural)}";

    /// <summary>A phrase with a count in German: "1 Kunde", "3 Kunden".</summary>
    public static string Plural(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    /// <summary>The markup of a content as text (a cell that is made of other cells).</summary>
    public static string ToHtml(this IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        return writer.ToString();
    }

    /// <summary>A key-value list (<c>mat-kv</c>) from pairs; empty values show the dash.</summary>
    public static IHtmlContent KeyValues(IEnumerable<(string Key, string? Value)> pairs)
    {
        var sb = new StringBuilder("<dl class=\"mat-kv\">");
        foreach (var (key, value) in pairs)
        {
            sb.Append("<dt>").Append(WebUtility.HtmlEncode(key)).Append("</dt><dd>")
              .Append(string.IsNullOrWhiteSpace(value) ? None.ToHtml() : WebUtility.HtmlEncode(value)).Append("</dd>");
        }

        return new HtmlString(sb.Append("</dl>").ToString());
    }
}
