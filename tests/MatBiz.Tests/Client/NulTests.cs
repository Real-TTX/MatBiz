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

        var contact = await app.CreateContactAsync(TestActors.Admin((await app.CreateCompanyAsync("Nul")).Id), ContactKit.Company("Nul GmbH"));
        using var form = new MultipartFormDataContent { { new StringContent("a\0b"), "note" }, { new ByteArrayContent(Encoding.UTF8.GetBytes("x")), "file", "x.txt" } };
        using var api = await client.PostAsync(new Uri($"{ClientKit.Api}attachments?recordType=contacts.contact&recordId={contact.Id}", UriKind.Relative), form);
        await api.ProblemAsync(HttpStatusCode.BadRequest, "invalid_value");
    }
}
