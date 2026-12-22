using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Sample;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>What helps to write a document in the API (V-05): <c>POST prepare</c>, <c>POST line</c>, <c>POST price-mode</c> answer and save nothing.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentEditorApiTests(EditorFactory app)
{
    private const string Notes = ClientKit.Api + "sample/doc-notes";

    [DatabaseFact]
    public async Task Prepare_line_and_price_mode_answer_and_save_nothing()
    {
        var company = await app.CompanyAsync();
        using var client = app.ClientAs(TestActors.Admin(company));
        var contact = Guid.NewGuid();
        var address = new ContactAddressRef(null, null, "Hafenkneipe", null, "Kai 1", "20457", "Hamburg", "DE", true);
        app.Probe.Contacts[contact] = new ContactSnapshot(contact, "K-9", "Hafenkneipe", null, null, null, null, true, null, null, null, null, 30, null, null, address, address);
        var item = Guid.NewGuid();
        app.Probe.Items[item] = new FakeItem("A-00700", "Kabel", "Rolle", "standard", 20m, 10m, (5m, 18m, null));

        var prepared = await client.PostJsonAsync<PrepareInput, DocumentInput>(Notes + "/prepare", new PrepareInput(contact));
        Assert.Equal((contact, "Hafenkneipe", "Hamburg", 30), (prepared.ContactId, prepared.Contact!.Name, prepared.BillingAddress!.City, prepared.PaymentTermDays));
        Assert.Equal(DateOnly.FromDateTime(BizFactory.Start.UtcDateTime), prepared.DocumentDate);

        var line = await client.PostJsonAsync<LineRequest, DocumentLineInput>(Notes + "/line", new LineRequest(prepared, item, 5m));
        Assert.Equal(("Kabel", "Rolle", 18m, 5m), (line.Name, line.Unit, line.UnitPrice, line.Quantity));
        var typed = await client.PostJsonAsync<LineRequest, DocumentLineInput>(Notes + "/line", new LineRequest(prepared, item, 5m, 16.5m));
        Assert.Equal(16.5m, typed.UnitPrice);

        var document = prepared with { Lines = [line, typed with { Id = Guid.NewGuid() }] };
        var switched = await client.PostJsonAsync<PriceModeInput, PriceModeResult>(Notes + "/price-mode", new PriceModeInput(document, PriceMode.Gross));
        Assert.Equal(PriceMode.Gross, switched.Input.PriceMode);
        Assert.Equal([21.42m, 16.5m], switched.Input.Lines.Select(l => l.UnitPrice));
        Assert.Single(switched.Kept);

        // an unknown item is a problem of the field
        using (var unknown = await client.PostAsJsonAsync(Notes + "/line", new LineRequest(prepared, Guid.NewGuid(), 1m), PageKit.Json))
        {
            await unknown.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        var page = await client.GetJsonAsync<DocumentPage>(Notes);
        Assert.Equal(0, page.Total);
    }

    [DatabaseFact]
    public async Task Without_the_right_to_write_the_editor_answers_403()
    {
        var company = await app.CompanyAsync();
        using var reader = app.ClientAs(TestActors.Person(company, SampleModule.NotesRead));
        using (var prepare = await reader.PostAsJsonAsync(Notes + "/prepare", new PrepareInput(), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, prepare.StatusCode);
        }

        using (var line = await reader.PostAsJsonAsync(Notes + "/line", new LineRequest(new DocumentInput(), Guid.NewGuid(), 1m), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, line.StatusCode);
        }

        using (var mode = await reader.PostAsJsonAsync(Notes + "/price-mode", new PriceModeInput(new DocumentInput(), PriceMode.Gross), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, mode.StatusCode);
        }
    }
}
