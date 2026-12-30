using System.Net;
using System.Text;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Client;

/// <summary>The character NUL in a query or a form answers 400, never the 500 of the database that stores no text with one (D-04).</summary>
[Collection(AppCollection.Name)]
public sealed class NulTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_query_with_NUL_answers_400_on_every_page_and_in_the_API()
    {
        var client = app.ClientAs(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id));
        foreach (var page in new[] { "/contacts?q=%00", "/Search?q=a%00b", "/Settings/Companies?q=%00", "/Settings/Audit?q=%00" })
        {
            using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{page} answered {(int)response.StatusCode}");
        }

        foreach (var call in new[] { "contacts?q=%00", "search?q=a%00", "sample/notes?q=%00" })
        {
            using var response = await client.GetAsync(new Uri(ClientKit.Api + call, UriKind.Relative));
            var problem = await response.ProblemAsync(HttpStatusCode.BadRequest, "invalid_value");
            Assert.Equal("Die Anfrage enth\u00e4lt ein Zeichen, das hier nicht erlaubt ist.", problem.GetProperty("detail").GetString());
            Assert.True(response.Headers.CacheControl?.NoStore);
        }

        // the text "%00" is no NUL
        await client.AssertPageAsync("/contacts?q=%2500");
    }

    [DatabaseFact]
    public async Task JSON_with_NUL_answers_400_wherever_it_stands()
    {
        var client = app.ClientAs(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id));
        const string nul = "\\u0000";
        foreach (var json in new[]
        {
            $$"""{ "kind": "Company", "name": "a{{nul}}b" }""",
            $$"""{ "kind": "Company", "name": "a\\\\{{nul}}" }""",
            $$"""{ "kind": "Company", "name": "a", "customFields": { "x": "{{nul}}" } }""",
        })
        {
            foreach (var once in new[] { false, true })
            {
                using var refused = await PostAsync(json, once);
                await refused.ProblemAsync(HttpStatusCode.BadRequest, "invalid_value");
            }
        }

        // the text of the escape is no NUL, and broken JSON is called what it is
        using (var text = await PostAsync("""{ "kind": "Company", "name": "a\\u0000b" }"""))
        {
            Assert.Equal(HttpStatusCode.Created, text.StatusCode);
        }

        using var broken = await PostAsync("""{ "kind": """);
        await broken.ProblemAsync(HttpStatusCode.BadRequest, "invalid_json");

        async Task<HttpResponseMessage> PostAsync(string json, bool once = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ClientKit.Api + "contacts", UriKind.Relative)) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (once)
            {
                request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            }

            return await client.SendAsync(request);
        }
    }

    [DatabaseFact]
    public async Task JSON_in_another_charset_answers_415()
    {
        var client = app.ClientAs(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id));
        foreach (var (charset, encoding, status) in new[]
        {
            ("utf-16", Encoding.Unicode, HttpStatusCode.UnsupportedMediaType),
            ("\"UTF-16\"", Encoding.Unicode, HttpStatusCode.UnsupportedMediaType),
            ("iso-8859-1", Encoding.Latin1, HttpStatusCode.UnsupportedMediaType),
            ("\"UTF-8\"", Encoding.UTF8, HttpStatusCode.Created),
            ("us-ascii", Encoding.ASCII, HttpStatusCode.Created),
        })
        {
            var name = status == HttpStatusCode.Created ? "a" : "a\\u0000b";
            using var content = new ByteArrayContent(encoding.GetBytes($$"""{ "kind": "Company", "name": "{{name}}" }"""));
            Assert.True(content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=" + charset));
            using var answer = await client.PostAsync(new Uri(ClientKit.Api + "contacts", UriKind.Relative), content);
            if (status == HttpStatusCode.Created)
            {
                Assert.True(answer.StatusCode == status, $"{charset}: {(int)answer.StatusCode}");
            }
            else
            {
                await answer.ProblemAsync(status, "http_415");
            }
        }
    }

    [DatabaseFact]
    public async Task A_form_with_NUL_answers_400()
    {
        await app.EnsureAdministratorAsync();
        var client = app.ClientAs(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id));
        using (var page = await client.PostFormAsync("/contacts/Edit", new Dictionary<string, string> { ["Kind"] = "Company", ["Name"] = "a\0b" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        }

        // in front of the sign-in too
        using (var signIn = await app.NewClient().PostFormAsync("/Account/Login", new Dictionary<string, string> { ["Email"] = "a\0@example.test", ["Password"] = "x" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, signIn.StatusCode);
        }

        // the character itself, unescaped: with the token as a field and in the header, where the check of the token reads no form
        foreach (var (http, address, field) in new[] { (app.NewClient(), "/Account/Login", "Email"), (client, "/contacts/Edit", "Name") })
        {
            var token = await http.TokenAsync(address);
            foreach (var inHeader in new[] { false, true })
            {
                using var raw = new MultipartFormDataContent { { new StringContent("a\0b"), field } };
                if (inHeader)
                {
                    raw.Headers.Add("RequestVerificationToken", token);
                }
                else
                {
                    raw.Add(new StringContent(token), "__RequestVerificationToken");
                }

                using var answer = await http.PostAsync(new Uri(address, UriKind.Relative), raw);
                Assert.True(answer.StatusCode == HttpStatusCode.BadRequest, $"{address}, token in the header {inHeader}: {(int)answer.StatusCode}");
            }
        }

        var contact = await app.CreateContactAsync(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id), ContactKit.Company("Nul GmbH"));
        using var form = new MultipartFormDataContent { { new StringContent("a\0b"), "note" }, { new ByteArrayContent(Encoding.UTF8.GetBytes("x")), "file", "x.txt" } };
        using var api = await client.PostAsync(new Uri($"{ClientKit.Api}attachments?recordType=contacts.contact&recordId={contact.Id}", UriKind.Relative), form);
        await api.ProblemAsync(HttpStatusCode.BadRequest, "invalid_value");
    }
}
