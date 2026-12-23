using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MatBiz.Tests.Support;

/// <summary>
/// Talking to the pages and the API of a running <see cref="BizFactory"/> (after <c>AppFixture</c> of generation 2): the antiforgery field of
/// a form, posting a form, the text of a page, and a quick look that a page is whole. The clients come from <see cref="BizFactory.NewClient"/>,
/// <see cref="BizFactory.ClientAs"/> and <see cref="BizFactory.ApiClient"/>.
/// </summary>
public static partial class PageKit
{
    /// <summary>The JSON of the API: names in camel case, as ASP.NET Core writes them.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenField();

    [GeneratedRegex("<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Title();

    /// <summary>The antiforgery value of the first form on <paramref name="url"/>.</summary>
    /// <exception cref="InvalidOperationException">The page has no form with one.</exception>
    public static async Task<string> TokenAsync(this HttpClient client, string url)
    {
        ArgumentNullException.ThrowIfNull(client);
        var html = await client.GetStringAsync(Relative(url));
        return TokenField().Match(html) is { Success: true } match
            ? WebUtility.HtmlDecode(match.Groups[1].Value)
            : throw new InvalidOperationException("No form with an antiforgery field on " + url);
    }

    /// <summary>Loads <paramref name="pageUrl"/> for its antiforgery value and posts <paramref name="fields"/> to it (or to <paramref name="postUrl"/>).</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string pageUrl, IDictionary<string, string> fields, string? postUrl = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var token = await client.TokenAsync(pageUrl);
        var body = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        using var content = new FormUrlEncodedContent(body);
        return await client.PostAsync(Relative(postUrl ?? pageUrl), content);
    }

    /// <summary>
    /// Where the browser sends the form with <paramref name="marker"/> in its tag (its id, its class) of the page that stands at <paramref name="address"/>: its action, or the
    /// address of the page itself, <c>?handler=…</c> included.
    /// </summary>
    public static string TargetOf(string html, string marker, string address)
    {
        var tag = FormTag().Matches(html).Select(m => m.Value).First(t => t.Contains(marker, StringComparison.Ordinal));
        return ActionField().Match(tag) is { Success: true } match ? WebUtility.HtmlDecode(match.Groups[1].Value) : address;
    }

    [GeneratedRegex("<form\\b[^>]*>")]
    private static partial Regex FormTag();

    [GeneratedRegex("\\baction=\"([^\"]+)\"")]
    private static partial Regex ActionField();

    /// <summary>The HTML of <paramref name="url"/> with its entities decoded (<c>&amp;auml;</c> → ä), for <c>Assert.Contains</c>.</summary>
    public static async Task<string> TextAsync(this HttpClient client, string url)
    {
        ArgumentNullException.ThrowIfNull(client);
        return WebUtility.HtmlDecode(await client.GetStringAsync(Relative(url)));
    }

    /// <summary>
    /// Asserts that <paramref name="url"/> answers 200 with a page that has a title (and <paramref name="title"/> in it, when given) and no
    /// "Exception" anywhere; returns its text (entities decoded).
    /// </summary>
    public static async Task<string> AssertPageAsync(this HttpClient client, string url, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var response = await client.GetAsync(Relative(url));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} answered {(int)response.StatusCode}");
        var match = Title().Match(html);
        Assert.True(match.Success && match.Groups[1].Value.Trim().Length > 0, $"{url} has no title");
        if (title is not null)
        {
            Assert.Contains(title, match.Groups[1].Value, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Exception", html, StringComparison.Ordinal);
        return html;
    }

    /// <summary>GETs <paramref name="url"/>, asserts a success status and reads the JSON.</summary>
    public static async Task<T> GetJsonAsync<T>(this HttpClient client, string url)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var response = await client.GetAsync(Relative(url));
        Assert.True(response.IsSuccessStatusCode, $"GET {url} answered {(int)response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<T>(Json) ?? throw new InvalidOperationException($"GET {url} answered null");
    }

    /// <summary>POSTs <paramref name="body"/> as JSON to <paramref name="url"/>; the caller looks at the answer.</summary>
    public static Task<HttpResponseMessage> PostJsonAsync<TBody>(this HttpClient client, string url, TBody body)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync(Relative(url), body, Json);
    }

    /// <summary>POSTs <paramref name="body"/> as JSON, asserts a success status and reads the answer.</summary>
    public static async Task<TResult> PostJsonAsync<TBody, TResult>(this HttpClient client, string url, TBody body)
    {
        using var response = await client.PostJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, $"POST {url} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<TResult>(Json) ?? throw new InvalidOperationException($"POST {url} answered null");
    }

    // "/sample" is an absolute file URI on Linux with RelativeOrAbsolute: only http(s) counts as absolute
    private static Uri Relative(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var absolute) && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps)
            ? absolute
            : new Uri(url, UriKind.Relative);
}
