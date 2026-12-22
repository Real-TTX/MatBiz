using System.Net;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>The XML of the e-invoice in the client API (V-08): <c>GET …/{id}/xml</c> at <c>test.bill</c>.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class EInvoiceApiTests(DocumentsFactory app)
{
    private const string Bills = ClientKit.Api + "test/bills";

    [DatabaseFact]
    public async Task The_xml_answers_with_the_stored_bytes_and_otherwise_with_its_reason()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, master.ToInput() with { Street = "Weg 1", PostalCode = "10115", City = "Berlin", VatId = "DE123456789" }, master.Revision);
        });
        var input = DocumentsFactory.Input((1m, 100m)) with { EInvoiceFormat = EInvoiceFormat.Zugferd };
        var draft = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input));
        var admin = app.ClientAs(TestActors.Admin(company));

        // a draft has no e-invoice yet
        using (var early = await admin.GetAsync(new Uri($"{Bills}/{draft.Id}/xml", UriKind.Relative)))
        {
            await early.ProblemAsync((HttpStatusCode)422, "no_einvoice");
        }

        var issued = await app.IssueAsync(company, draft);
        var files = await admin.GetJsonAsync<List<DocumentArtifactDto>>($"{Bills}/{issued.Id}/files");
        var stored = files.Single(f => f.Kind == DocumentArtifactKind.Xml);
        Assert.Equal(EInvoiceFormats.ZugferdProfile, stored.Profile);
        using (var xml = await admin.GetAsync(new Uri($"{Bills}/{issued.Id}/xml", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, xml.StatusCode);
            Assert.Equal("application/xml", xml.Content.Headers.ContentType?.MediaType);
            Assert.Contains("TB-0001.xml", xml.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
            Assert.Equal(stored.Sha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await xml.Content.ReadAsByteArrayAsync())));
        }

        // the module off: 404; without the right to read the type: 403
        await app.WhileOffAsync(company, async () =>
        {
            using var off = await admin.GetAsync(new Uri($"{Bills}/{issued.Id}/xml", UriKind.Relative));
            await off.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
        });

        using (var forbidden = await app.ClientAs(TestActors.Person(company)).GetAsync(new Uri($"{Bills}/{issued.Id}/xml", UriKind.Relative)))
        {
            await forbidden.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }

        using var reader = await app.ClientAs(TestActors.Person(company, TestDocumentsModule.ReadBills)).GetAsync(new Uri($"{Bills}/{issued.Id}/xml", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, reader.StatusCode);
    }
}
