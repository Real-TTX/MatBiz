using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents;

/// <summary>The paper of a document type in the client API (<c>pdf</c>, <c>preview</c>, <c>files</c>; V-07) and on the page <c>/doc/File</c>, at <c>test.note</c>.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentOutputApiTests(DocumentsFactory app)
{
    private const string Notes = ClientKit.Api + "test/notes";

    [DatabaseFact]
    public async Task Pdf_preview_and_files_answer_through_the_api_and_the_page()
    {
        var company = await app.CompanyAsync("Papier");
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 50m)));
        var client = app.ClientAs(TestActors.Admin(company));

        using (var pdf = await client.GetAsync(new Uri($"{Notes}/{issued.Id}/pdf", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            Assert.Contains("TN-0001.pdf", pdf.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
        }

        using (var preview = await client.GetAsync(new Uri($"{Notes}/{issued.Id}/preview?page=1&dpi=72", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal("image/png", preview.Content.Headers.ContentType?.MediaType);
            Assert.Equal("1", preview.Headers.GetValues("X-Page-Count").Single());
        }

        using (var tooFar = await client.GetAsync(new Uri($"{Notes}/{issued.Id}/preview?page=3", UriKind.Relative)))
        {
            await tooFar.ProblemAsync((HttpStatusCode)422, "invalid");
        }

        var files = await client.GetJsonAsync<List<DocumentArtifactDto>>($"{Notes}/{issued.Id}/files");
        Assert.Equal([DocumentArtifactKind.Pdf, DocumentArtifactKind.PrintModel], files.Select(f => f.Kind));

        // the page for the browser: the same PDF, and a page image
        using (var page = await client.GetAsync(new Uri($"/doc/File?id={issued.Id}&kind=pdf", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal("application/pdf", page.Content.Headers.ContentType?.MediaType);
            Assert.Equal(files[0].Sha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await page.Content.ReadAsByteArrayAsync())));
        }

        using (var image = await client.GetAsync(new Uri($"/doc/File?handler=Preview&id={issued.Id}&page=1", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        }

        using (var missing = await client.GetAsync(new Uri($"/doc/File?id={Guid.NewGuid()}&kind=pdf", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task The_page_handler_draws_the_page_asked_for()
    {
        var company = await app.CompanyAsync("Papier");
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, [.. Enumerable.Repeat((1m, 10m), 60)]));
        var client = app.ClientAs(TestActors.Admin(company));

        async Task<(HttpStatusCode Status, string? Pages, string Hash)> Page(string query)
        {
            using var answer = await client.GetAsync(new Uri($"/doc/File?handler=Preview&id={issued.Id}{query}", UriKind.Relative));
            return (answer.StatusCode, answer.Headers.TryGetValues("X-Page-Count", out var count) ? count.Single() : null,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await answer.Content.ReadAsByteArrayAsync())));
        }

        var first = await Page("&page=1");
        var second = await Page("&page=2");
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.Status, second.Status));
        Assert.True(int.Parse(first.Pages!, System.Globalization.CultureInfo.InvariantCulture) >= 2);
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.Equal(first.Hash, (await Page(string.Empty)).Hash);
        Assert.Equal(HttpStatusCode.BadRequest, (await Page("&page=99")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Page("&page=zwei")).Status);
    }

    [DatabaseFact]
    public async Task A_switched_off_module_answers_404_and_without_the_right_403()
    {
        var company = await app.CompanyAsync("Papier");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));
        var admin = app.ClientAs(TestActors.Admin(company));

        using (var ok = await admin.GetAsync(new Uri($"{Notes}/{draft.Id}/pdf", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        await app.WhileOffAsync(company, async () =>
        {
            foreach (var path in new[] { "pdf", "preview", "files" })
            {
                using var off = await admin.GetAsync(new Uri($"{Notes}/{draft.Id}/{path}", UriKind.Relative));
                await off.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
            }

            using var page = await admin.GetAsync(new Uri($"/doc/File?id={draft.Id}&kind=pdf", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        });

        var nobody = app.ClientAs(TestActors.Person(company));
        foreach (var path in new[] { "pdf", "preview", "files" })
        {
            using var forbidden = await nobody.GetAsync(new Uri($"{Notes}/{draft.Id}/{path}", UriKind.Relative));
            await forbidden.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }

        using (var page = await nobody.GetAsync(new Uri($"/doc/File?id={draft.Id}&kind=pdf", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        // whoever may read notes gets them
        var reader = app.ClientAs(TestActors.Person(company, TestDocumentsModule.Read));
        using var read = await reader.GetAsync(new Uri($"{Notes}/{draft.Id}/files", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }
}
