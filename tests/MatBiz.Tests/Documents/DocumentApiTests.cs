using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents;

/// <summary>The endpoints of a document type (<c>DocumentApi.MapDocumentType</c>) and of the payment terms, at the test type <c>test.note</c>.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentApiTests(DocumentsFactory app)
{
    private const string Notes = ClientKit.Api + "test/notes";

    private static readonly bool Update = Environment.GetEnvironmentVariable("MATBIZ_UPDATE_CONTRACTS") == "1";

    [DatabaseFact]
    public async Task A_note_goes_through_the_api_from_draft_to_counter_document()
    {
        var company = await app.CompanyAsync();
        var client = app.ClientAs(TestActors.Admin(company));
        var id = Guid.NewGuid();

        // create with an id of the client's own; the same id again answers the document that is there
        var input = DocumentsFactory.Input((2m, 50m)) with { Id = id };
        using (var created = await client.PostAsJsonAsync(Notes, input, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.EndsWith("test/notes/" + id, created.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        using (var again = await client.PostAsJsonAsync(Notes, input, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var draft = await client.GetJsonAsync<DocumentDto>(Notes + "/" + id);
        Assert.Equal((100m, 19m, "issue"), (draft.Totals.Net, draft.Totals.Tax, draft.Actions.Single().Action));

        var calculated = await client.PostJsonAsync<DocumentInput, DocumentDto>(Notes + "/calculate", DocumentsFactory.Input((3m, 50m)));
        Assert.Equal(178.50m, calculated.Totals.Gross);

        // a change with an old revision: 409 with the document as it is now
        using (var changed = await client.PutAsJsonAsync(Notes + "/" + id, DocumentsFactory.Input((3m, 50m)) with { Revision = draft.Revision }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(Notes + "/" + id, DocumentsFactory.Input((4m, 50m)) with { Revision = draft.Revision }, PageKit.Json))
        {
            var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
            Assert.Equal(150m, problem.GetProperty("current").GetProperty("totals").GetProperty("net").GetDecimal());
        }

        var current = await client.GetJsonAsync<DocumentDto>(Notes + "/" + id);
        var issued = await client.PostJsonAsync<DocumentActionInput, DocumentDto>(Notes + "/" + id + "/actions/issue", new DocumentActionInput(current.Revision));
        Assert.Equal("TN-0001", issued.Number);
        using (var unknown = await client.PostAsJsonAsync(Notes + "/" + id + "/actions/issue", new DocumentActionInput(issued.Revision), PageKit.Json))
        {
            await unknown.ProblemAsync((HttpStatusCode)422, "action_not_allowed");
        }

        using (var fixedPut = await client.PutAsJsonAsync(Notes + "/" + id, DocumentsFactory.Input((1m, 1m)) with { Revision = issued.Revision }, PageKit.Json))
        {
            await fixedPut.ProblemAsync((HttpStatusCode)422, "document_issued");
        }

        using (var counterResponse = await client.PostAsJsonAsync(Notes + "/" + id + "/counter", new CounterInput(), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Created, counterResponse.StatusCode);
            var counter = (await counterResponse.Content.ReadFromJsonAsync<DocumentDto>(PageKit.Json))!;
            Assert.Equal(-178.50m, counter.Totals.Gross);
            var chain = await client.GetJsonAsync<DocumentChainDto>(Notes + "/" + id + "/chain");
            Assert.Equal(counter.Id, chain.Counters.Single().Id);

            using var delete = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, Notes + "/" + counter.Id) { Content = JsonContent.Create(new DocumentActionInput(counter.Revision)) });
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        var open = await client.GetJsonAsync<List<DocumentOpenQuantity>>(Notes + "/" + id + "/open-quantities?target=test.bill");
        Assert.Equal(3m, open.Single().Open);
        var bill = await client.PostJsonAsync<SuccessorInput, DocumentDto>(ClientKit.Api + "test/bills/from", new SuccessorInput("ignored", [id]));
        Assert.Equal((TestDocumentsModule.Bill, 3m), (bill.TypeId, bill.Lines.Single().Quantity));

        var page = await client.GetJsonAsync<DocumentPage>(Notes + "?q=TN-0001");
        Assert.Equal(id, page.Items.Single().Id);

        // a note is no bill
        using (var wrongType = await client.GetAsync(ClientKit.Api + "test/bills/" + id))
        {
            await wrongType.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.NotFound);
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_the_api_answers_403()
    {
        var company = await app.CompanyAsync();
        var reader = app.ClientAs(TestActors.Person(company, TestDocumentsModule.Read));
        Assert.Equal(0, (await reader.GetJsonAsync<DocumentPage>(Notes)).Total);
        using var create = await reader.PostAsJsonAsync(Notes, DocumentsFactory.Input((1m, 1m)), PageKit.Json);
        await create.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
    }

    [DatabaseFact]
    public async Task A_type_of_a_switched_off_module_answers_module_off()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m));
        var client = app.ClientAs(TestActors.Admin(company));

        await app.WhileOffAsync(company, async () =>
        {
            var off = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.GetAsync(draft.Id)));
            Assert.Equal(ApiCodes.ModuleOff, off.Code);
            Assert.Equal(ApiCodes.ModuleOff, (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input())))).Code);
            Assert.DoesNotContain(await app.DocsAsync(company, d => d.TypesAsync()), t => t.Id == TestDocumentsModule.Note);

            using var response = await client.GetAsync(Notes + "/" + draft.Id);
            await response.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.ModuleOff);
        });

        // its data stay: on again, the draft is there
        Assert.NotNull(await app.DocsAsync(company, d => d.GetAsync(draft.Id)));
        Assert.Contains(await app.DocsAsync(company, d => d.TypesAsync()), t => t.Id == TestDocumentsModule.Note && t.CanIssue);
    }

    [DatabaseFact]
    public async Task A_counter_document_sent_again_answers_the_one_that_is_there()
    {
        var company = await app.CompanyAsync();
        var client = app.ClientAs(TestActors.Admin(company));
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var other = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));

        // a part: the second call would find 6 of 10 open and must not make another one
        var part = new CounterInput([new CounterLineInput(issued.Lines[0].Id, 4m)], Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, await SendAsync(issued.Id, part, part.Id!.Value));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(issued.Id, part, part.Id!.Value));

        // everything that is left: the second call would find nothing open
        var rest = new CounterInput(Id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, await SendAsync(issued.Id, rest, rest.Id!.Value));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(issued.Id, rest, rest.Id!.Value));

        // the id belongs to a counter document of another note, or to no counter document at all: taken
        foreach (var id in new[] { part.Id!.Value, issued.Id })
        {
            using var taken = await client.PostAsJsonAsync(Notes + "/" + other.Id + "/counter", new CounterInput(Id: id), PageKit.Json);
            Assert.Equal("Id", (await taken.ProblemAsync((HttpStatusCode)422, "invalid")).GetProperty("field").GetString());
        }

        using var successor = await client.PostAsJsonAsync(ClientKit.Api + "test/bills/from", new SuccessorInput("ignored", [other.Id], Id: other.Id), PageKit.Json);
        await successor.ProblemAsync((HttpStatusCode)422, "invalid");

        async Task<HttpStatusCode> SendAsync(Guid original, CounterInput input, Guid expected)
        {
            using var response = await client.PostAsJsonAsync(Notes + "/" + original + "/counter", input, PageKit.Json);
            Assert.Equal(expected, (await response.Content.ReadFromJsonAsync<DocumentDto>(PageKit.Json))!.Id);
            return response.StatusCode;
        }
    }

    [DatabaseFact]
    public async Task Sources_with_a_discount_as_an_amount_are_refused_in_words()
    {
        var company = await app.CompanyAsync();
        var client = app.ClientAs(TestActors.Admin(company));
        var plain = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1000m)));
        var less = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1000m)) with { DiscountAmount = 100m })));

        using (var refused = await client.PostAsJsonAsync(ClientKit.Api + "test/bills/from", new SuccessorInput("ignored", [plain.Id, less.Id]), PageKit.Json))
        {
            var problem = await refused.ProblemAsync((HttpStatusCode)422, "sources_differ");
            Assert.Equal("Sources", problem.GetProperty("field").GetString());
            Assert.Contains("einzeln", problem.GetRawText(), StringComparison.Ordinal);
        }

        var bill = await client.PostJsonAsync<SuccessorInput, DocumentDto>(ClientKit.Api + "test/bills/from", new SuccessorInput("ignored", [less.Id]));
        Assert.Equal((100m, 900m), (bill.DiscountAmount!.Value, bill.Totals.Net));
    }

    [DatabaseFact]
    public async Task Payment_terms_go_through_the_api()
    {
        var company = await app.CompanyAsync();
        var client = app.ClientAs(TestActors.Admin(company));

        var terms = await client.GetJsonAsync<List<PaymentTermDto>>(ClientKit.Api + "payment-terms");
        Assert.Equal(4, terms.Count);
        var net30 = terms[2];
        var saved = await client.PutAsJsonAsync(ClientKit.Api + "payment-terms", new PaymentTermInput(net30.Id, "30 Tage", 30, Revision: net30.Revision), PageKit.Json);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using (var stale = await client.PutAsJsonAsync(ClientKit.Api + "payment-terms", new PaymentTermInput(net30.Id, "Alt", 30, Revision: net30.Revision), PageKit.Json))
        {
            await stale.ProblemAsync(HttpStatusCode.Conflict, ApiCodes.Conflict);
        }

        using var delete = await client.DeleteAsync(ClientKit.Api + "payment-terms/" + net30.Id);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(3, (await client.GetJsonAsync<List<PaymentTermDto>>(ClientKit.Api + "payment-terms")).Count);

        using var person = await app.ClientAs(TestActors.Person(company)).DeleteAsync(ClientKit.Api + "payment-terms/" + terms[0].Id);
        await person.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
    }

    /// <summary>
    /// The endpoints of a document type and the shapes of the document as a contract (K-16): the accepted state is in
    /// <c>tests/contracts/documents.json</c>; what is there must stay (the paths relative to the type, the fields and their types), adding is
    /// fine. After a deliberate, compatible change: <c>MATBIZ_UPDATE_CONTRACTS=1</c>.
    /// </summary>
    [DatabaseFact]
    public async Task The_api_of_a_document_type_stays_backward_compatible()
    {
        using var client = app.ApiClient();
        var openApi = JsonNode.Parse(await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative)))!;
        var prefix = "/api/apps/v1/test/notes";
        var operations = new JsonObject();
        foreach (var (route, methods) in openApi["paths"]!.AsObject().Where(p => p.Key == prefix || p.Key.StartsWith(prefix + "/", StringComparison.Ordinal)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            foreach (var (method, operation) in methods!.AsObject().OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                Assert.Equal("test", operation?["tags"]?[0]?.GetValue<string>());
                Assert.False(string.IsNullOrEmpty(operation?["operationId"]?.GetValue<string>()));
                operations[method.ToUpperInvariant() + " {type}" + route[prefix.Length..]] = true;
            }
        }

        var schemas = new JsonObject();
        foreach (var name in new[] { "DocumentDto", "DocumentLineDto", "DocumentTotalsDto", "DocumentInput", "DocumentLineInput", "DocumentPage", "DocumentChainDto", "DocumentOpenQuantity", "PaymentTermDto", "DocumentArtifactDto", "PrepareInput", "LineRequest", "PriceModeInput", "PriceModeResult" })
        {
            var properties = openApi["components"]?["schemas"]?[name]?["properties"]?.AsObject() ?? throw new InvalidOperationException($"The schema {name} is missing.");
            schemas[name] = new JsonObject(properties.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)(p.Value?["type"]?.DeepClone() ?? JsonValue.Create("ref")))));
        }

        var current = new JsonObject { ["operations"] = operations, ["schemas"] = schemas };
        var path = Path.Combine(SourceTree.Root, "tests", "contracts", "documents.json");
        if (Update || !File.Exists(path))
        {
            await File.WriteAllTextAsync(path, current.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        var accepted = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        var problems = new List<string>();
        foreach (var (operation, _) in accepted["operations"]!.AsObject())
        {
            if (current["operations"]?[operation] is null)
            {
                problems.Add($"{operation} was removed");
            }
        }

        foreach (var (schema, properties) in accepted["schemas"]!.AsObject())
        {
            foreach (var (property, type) in properties!.AsObject())
            {
                var now = current["schemas"]?[schema]?[property];
                if (now is null)
                {
                    problems.Add($"{schema}.{property} was removed");
                }
                else if (!JsonNode.DeepEquals(now, type))
                {
                    problems.Add($"{schema}.{property} changed its type from {type?.ToJsonString()} to {now.ToJsonString()}");
                }
            }
        }

        Assert.True(problems.Count == 0, "Incompatible change of the API of document types:\n" + string.Join("\n", problems));
        Assert.Equal(18, operations.Count);
    }
}
