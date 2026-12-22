using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>
/// The fields of the extensions of lines (K-13) in the editor (V-05) with the test extension <c>vtest.serial</c>: the field is on the page of the line, an
/// error of the draft stands at the field, a refusal of the issue shows at the action.
/// </summary>
[Collection(EditorCollection.Name)]
public sealed class LineExtensionEditorTests(EditorFactory app)
{
    private const string Field = "Line.Ext[vtest.serial.serial]";

    [DatabaseFact]
    public async Task The_field_of_an_extension_is_in_the_line_and_its_errors_at_the_field_or_the_action()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);

        // the field of the extension is on the page of the line, with its label
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var page = await client.AssertPageAsync(url);
        Assert.Contains("name=\"" + Field + "\"", page, StringComparison.Ordinal);
        Assert.Contains("Seriennummer", page, StringComparison.Ordinal);

        // a value the draft refuses: saved (a draft may have problems), the error stands at the field and in the table of the document
        await SaveAsync("bad");
        var withError = await client.AssertPageAsync(url);
        Assert.Contains("id=\"Line_Ext[vtest_serial_serial]-error\" aria-live=\"polite\">Seriennummer ungueltig", withError, StringComparison.Ordinal);
        Assert.Contains("Seriennummer ungueltig", await client.AssertPageAsync(EditorForms.Edit + "?id=" + draft.Id), StringComparison.Ordinal);

        // a good value lies at the line under the id of the extension
        await SaveAsync("SN-4711");

        var stored = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!;
        Assert.Equal("SN-4711", stored.Lines[0].Extensions["vtest.serial"].GetProperty("serial").GetString());
        Assert.DoesNotContain(stored.Problems, p => p.Code.StartsWith("ext.", StringComparison.Ordinal));

        // "pending" passes in the draft; the issue refuses it, and the view shows it at the action
        await SaveAsync("pending");

        stored = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!;
        Assert.Equal("pending", stored.Lines[0].Extensions["vtest.serial"].GetProperty("serial").GetString());
        Assert.DoesNotContain(stored.Problems, p => p.Code.StartsWith("ext.", StringComparison.Ordinal));
        var details = "/sample/Notes/Details?id=" + draft.Id;
        var view = await client.AssertPageAsync(details);
        Assert.Contains("data-action=\"issue\"", view, StringComparison.Ordinal);
        using var issue = await client.PostFormAsync(details, new Dictionary<string, string> { ["action"] = "issue", ["revision"] = stored.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) }, details + "&handler=Action");
        Assert.Equal(HttpStatusCode.OK, issue.StatusCode);
        var refused = WebUtility.HtmlDecode(await issue.Content.ReadAsStringAsync());
        Assert.Contains("Seriennummer offen", refused, StringComparison.Ordinal);
        Assert.Equal(Domain.Documents.DocumentPhase.Draft, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Phase);

        async Task SaveAsync(string serial)
        {
            using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            var html = await response.Content.ReadAsStringAsync();
            var fields = EditorForms.FormOf(html, "line-form");
            fields[Field] = serial;
            using var saved = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save"));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }
    }
}
