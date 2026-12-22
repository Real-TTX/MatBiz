using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Documents;
using MatBiz.Tests.Support;
using MatBiz.Web.Documents;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The fields a browser posts from the editor of a document (V-05), for the tests of the pages.</summary>
public static partial class EditorForms
{
    /// <summary>The address of the editor of the sample notes.</summary>
    public const string Edit = "/sample/Notes/Edit";

    /// <summary>The fields of the head of <paramref name="input"/> as the form holds them (numbers in <paramref name="language"/>).</summary>
    public static Dictionary<string, string> Fields(DocumentInput input, string language = "de")
    {
        ArgumentNullException.ThrowIfNull(input);
        return Fields(DocumentFormBinder.FromInput(input, [], language));
    }

    /// <summary>The fields of <paramref name="form"/> under their names (<c>Input.Lines[0].Name</c>).</summary>
    public static Dictionary<string, string> Fields(DocumentForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        void Put(string name, string? value)
        {
            if (value is not null)
            {
                fields[name] = value;
            }
        }

        Put("Id", form.Id);
        Put("Input.Id", form.Id);
        Put("Input.Revision", form.Revision?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var (name, value) in new (string, string?)[]
        {
            ("DocumentDate", form.DocumentDate), ("SupplyDate", form.SupplyDate), ("ValidUntil", form.ValidUntil), ("ContactId", form.ContactId),
            ("PriceMode", form.PriceMode), ("TaxCase", form.TaxCase), ("DiscountKind", form.DiscountKind), ("Discount", form.Discount),
            ("DiscountLabel", form.DiscountLabel), ("PaymentTerm", form.PaymentTerm), ("PaymentTermDays", form.PaymentTermDays),
            ("CashDiscountPercent", form.CashDiscountPercent), ("CashDiscountDays", form.CashDiscountDays), ("Subject", form.Subject),
            ("Reference", form.Reference), ("Contact.Name", form.Contact.Name), ("Contact.Number", form.Contact.Number),
            ("Contact.Country", form.Contact.Country), ("Contact.IsBusiness", form.Contact.IsBusiness), ("Contact.VatId", form.Contact.VatId),
            ("Billing.Name", form.Billing.Name), ("Billing.Street", form.Billing.Street), ("Billing.PostalCode", form.Billing.PostalCode),
            ("Billing.City", form.Billing.City), ("Billing.Country", form.Billing.Country), ("ContactOf", form.ContactOf), ("TermShown", form.TermShown),
            ("DueDate", form.DueDate), ("SupplyDateTo", form.SupplyDateTo),
        })
        {
            Put("Input." + name, value);
        }

        return fields;
    }

    /// <summary>The address of the page of a line of the sample notes.</summary>
    public const string LinePage = "/sample/Notes/Line";

    /// <summary>The value of the field <paramref name="name"/> in <paramref name="html"/> (an input's value); null when there is none.</summary>
    public static string? ValueOf(string html, string name)
    {
        ArgumentNullException.ThrowIfNull(html);
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*?value=\"([^\"]*)\"");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    /// <summary>The id in the address a save sent the browser to (<c>…/Edit?id=…</c>).</summary>
    public static Guid IdOf(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var location = response.Headers.Location?.ToString() ?? throw new InvalidOperationException("No redirect: " + (int)response.StatusCode);
        return Guid.Parse(IdInAddress().Match(location).Groups[1].Value);
    }

    /// <summary>
    /// The fields the form <paramref name="id"/> of <paramref name="html"/> (as the server sent it, not decoded) posts, as a browser does: inputs (boxes only
    /// when checked), textareas, the chosen option of each select (else the first); no buttons, nothing disabled; the first of two fields of one name.
    /// </summary>
    public static Dictionary<string, string> FormOf(string html, string id = "doc-form") => FormAt(html, "id=\"" + id + "\"");

    /// <summary>The fields of the form of <paramref name="html"/> that holds <paramref name="marker"/> (see <see cref="FormOf"/>).</summary>
    public static Dictionary<string, string> FormAt(string html, string marker)
    {
        ArgumentNullException.ThrowIfNull(html);
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, "no form with " + marker);
        var start = html.LastIndexOf("<form", at, StringComparison.Ordinal);
        var end = html.IndexOf("</form>", at, StringComparison.Ordinal);
        var form = html[start..end];
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match element in Element().Matches(form))
        {
            var attributes = Attributes(element.Groups["a"].Value);
            if (attributes.GetValueOrDefault("name") is not { Length: > 0 } name || attributes.ContainsKey("disabled"))
            {
                continue;
            }

            string? value;
            if (element.Value.StartsWith("<textarea", StringComparison.Ordinal))
            {
                value = WebUtility.HtmlDecode(element.Groups["t"].Value);
                value = value.StartsWith("\r\n", StringComparison.Ordinal) ? value[2..] : value.StartsWith('\n') ? value[1..] : value;
            }
            else if (element.Value.StartsWith("<select", StringComparison.Ordinal))
            {
                var options = Option().Matches(element.Groups["s"].Value).Select(o => Attributes(o.Groups["a"].Value)).ToList();
                var chosen = options.FirstOrDefault(o => o.ContainsKey("selected")) ?? options.FirstOrDefault();
                value = chosen?.GetValueOrDefault("value");
            }
            else
            {
                var type = attributes.GetValueOrDefault("type")?.ToLowerInvariant() ?? "text";
                if (type is "submit" or "button" or "reset" or "image" or "file" || (type is "checkbox" or "radio" && !attributes.ContainsKey("checked")))
                {
                    continue;
                }

                value = attributes.GetValueOrDefault("value") ?? (type is "checkbox" or "radio" ? "on" : string.Empty);
            }

            fields.TryAdd(name, value ?? string.Empty);
        }

        return fields;
    }

    /// <summary>The address of the button of <paramref name="html"/> whose <c>formaction</c> contains <paramref name="part"/> (decoded).</summary>
    public static string ActionOf(string html, string part)
    {
        ArgumentNullException.ThrowIfNull(html);
        var found = FormAction().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).FirstOrDefault(a => a.Contains(part, StringComparison.Ordinal));
        return found ?? throw new InvalidOperationException("No button with " + part);
    }

    /// <summary>The address of the first button of <paramref name="html"/> whose <c>formaction</c> ends with <paramref name="ending"/> (decoded).</summary>
    public static string ActionEnding(string html, string ending)
    {
        ArgumentNullException.ThrowIfNull(html);
        return FormAction().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).FirstOrDefault(a => a.EndsWith(ending, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("No button ending with " + ending);
    }

    /// <summary>The first submit button of the form <paramref name="id"/> of <paramref name="html"/>: what Enter in a field presses.</summary>
    public static string FirstButton(string html, string id = "doc-form")
    {
        ArgumentNullException.ThrowIfNull(html);
        var at = html.IndexOf("id=\"" + id + "\"", StringComparison.Ordinal);
        var end = html.IndexOf("</form>", at, StringComparison.Ordinal);
        return Button().Matches(html[at..end]).Select(m => m.Value).First(b => !b.Contains("type=\"button\"", StringComparison.Ordinal));
    }

    /// <summary>Posts <paramref name="fields"/> to <paramref name="postUrl"/> as the script does (it asks for JSON); the status and the answer.</summary>
    public static async Task<(HttpStatusCode Status, System.Text.Json.JsonElement Answer)> PostForJsonAsync(this HttpClient client, string pageUrl, IDictionary<string, string> fields, string postUrl)
    {
        ArgumentNullException.ThrowIfNull(client);
        var body = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = await client.TokenAsync(pageUrl) };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(postUrl, UriKind.Relative)) { Content = new FormUrlEncodedContent(body) };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, System.Text.Json.JsonDocument.Parse(text).RootElement.Clone());
    }

    private static Dictionary<string, string> Attributes(string text) =>
        Attribute().Matches(text)
            .GroupBy(m => m.Groups["n"].Value.ToLowerInvariant(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => WebUtility.HtmlDecode(g.First().Groups["v"].Value), StringComparer.Ordinal);

    [GeneratedRegex("id=([0-9a-fA-F-]{36})")]
    private static partial Regex IdInAddress();

    [GeneratedRegex("<input\\b(?<a>[^>]*)>|<textarea\\b(?<a>[^>]*)>(?<t>.*?)</textarea>|<select\\b(?<a>[^>]*)>(?<s>.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex Element();

    [GeneratedRegex("<option\\b(?<a>[^>]*)>", RegexOptions.Singleline)]
    private static partial Regex Option();

    [GeneratedRegex("(?<n>[A-Za-z_:][-A-Za-z0-9_:.]*)(?:\\s*=\\s*(?:\"(?<v>[^\"]*)\"|'(?<v>[^']*)'|(?<v>[^\\s\"'>]+)))?")]
    private static partial Regex Attribute();

    [GeneratedRegex("formaction=\"([^\"]*)\"")]
    private static partial Regex FormAction();

    [GeneratedRegex("<button\\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Button();
}
