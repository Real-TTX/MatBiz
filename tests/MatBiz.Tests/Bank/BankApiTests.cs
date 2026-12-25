using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Records;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Bank.BankFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Bank;

/// <summary>The API and the pages of the bank: who may do what, another company, the module switched off, files that are none.</summary>
[Collection(BankCollection.Name)]
public sealed class BankApiTests(BankFactory app)
{
    private static readonly string[] Books = [BankRights.Read, BankRights.Import, BankRights.Match, "invoicing.read", "payments.read", "payments.record"];

    [DatabaseFact]
    public async Task A_statement_is_previewed_taken_over_and_assigned()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, Books));
        var file = Csv((Today, "Unbekannt", null, "Lieferung", 238m), (Today, "Vermieter", null, "Miete", -900m));
        var preview = await ReadAsync<StatementPreviewDto>(await UploadAsync(client, $"accounts/{account.Id}/imports/preview", file, "juni.csv"));
        Assert.Equal((true, 2, 2), (preview.CanImport, preview.Total, preview.Added));
        var import = await client.PostJsonAsync<object, StatementImportDto>($"{BankApi}accounts/{account.Id}/imports", new { token = preview.Token });
        Assert.Equal((2, 2, 0), (import.Total, import.Added, import.Duplicates));
        Assert.Equal(0, (await ReadAsync<StatementImportDto>(await UploadAsync(client, $"accounts/{account.Id}/imports", file, "juni.csv"))).Added);
        Assert.Equal(2, (await client.GetJsonAsync<List<StatementImportDto>>($"{BankApi}accounts/{account.Id}/imports")).Count);

        var open = await client.GetJsonAsync<PageResult<BankTransactionDto>>(BankApi + "transactions?state=Open&direction=in");
        var movement = Assert.Single(open.Items);
        var match = Assert.Single(await client.GetJsonAsync<List<BankMatchDto>>($"{BankApi}transactions/{movement.Id}/candidates"));
        Assert.Equal(invoice.Id, match.DocumentId);

        // the name of the customer needs the right for contacts
        Assert.Null(match.PartnerName);
        var proposal = await client.GetJsonAsync<BankProposalDto>($"{BankApi}transactions/{movement.Id}/proposal?item={match.ItemId}");
        Assert.Equal(238m, proposal.Items[0].SuggestedAmount);
        var input = new BankAssignInput([new BankAllocationInput { Id = Guid.CreateVersion7(), Kind = match.Kind, ItemId = match.ItemId, Amount = 238m }]);
        for (var i = 0; i < 2; i++)
        {
            var done = await client.PostJsonAsync<BankAssignInput, BankTransactionDto>($"{BankApi}transactions/{movement.Id}/assign", input);
            Assert.Equal((BankTransactionState.Matched, 1), (done.State, done.Allocations.Count));
        }

        using (var again = await client.PostJsonAsync($"{BankApi}transactions/{movement.Id}/assign", new BankAssignInput([input.Allocations[0] with { Id = null }])))
        {
            await again.ProblemAsync(HttpStatusCode.Conflict, "already_matched");
        }

        Assert.Equal(BankTransactionState.Open, (await client.PostJsonAsync<BankUnassignInput, BankTransactionDto>($"{BankApi}transactions/{movement.Id}/unassign", new BankUnassignInput())).State);
        Assert.Equal("Umbuchung", (await client.PostJsonAsync<BankIgnoreInput, BankTransactionDto>($"{BankApi}transactions/{movement.Id}/ignore", new BankIgnoreInput("Umbuchung"))).Note);
        Assert.Equal(BankTransactionState.Open, (await client.PostJsonAsync<object, BankTransactionDto>($"{BankApi}transactions/{movement.Id}/reopen", new { })).State);
        Assert.Equal(0, (await client.PostJsonAsync<AutoMatchInput, AutoMatchDto>(BankApi + "transactions/auto-match", new AutoMatchInput(account.Id))).Matched);
    }

    [DatabaseFact]
    public async Task Without_the_right_the_answer_is_403_and_nothing_happens()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Lieferung");
        var company = admin.CompanyId!.Value;
        using (var nobody = app.ClientAs(TestActors.Person(company, "invoicing.read", "payments.read", "payments.record")))
        {
            foreach (var address in new[] { "accounts", $"accounts/{account.Id}", $"accounts/{account.Id}/imports", "transactions", $"transactions/{movement.Id}", $"transactions/{movement.Id}/candidates" })
            {
                using var response = await nobody.GetAsync(new Uri(BankApi + address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            foreach (var page in new[] { "/bank", "/bank/Transaction?id=" + movement.Id, "/bank/Import", "/bank/Assign?id=" + movement.Id, "/bank/Ignore?id=" + movement.Id, "/bank/Accounts/Edit?id=" + account.Id, "/bank/Document?kind=Invoice&id=" + invoice.Id })
            {
                using var response = await nobody.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        }

        // reading is not matching, and matching needs the right to book payments where the invoice lives
        var item = (await app.ItemAsync(admin, invoice.Id)).Item.Id;
        var input = new BankAssignInput([new BankAllocationInput { Kind = BankItemKind.Invoice, ItemId = item, Amount = 238m }]);
        foreach (var rights in new string[][] { [BankRights.Read, "invoicing.read", "payments.record"], [BankRights.Read, BankRights.Match, "invoicing.read"], [BankRights.Read, BankRights.Match, "payments.record"] })
        {
            using var client = app.ClientAs(TestActors.Person(company, rights));
            using var response = await client.PostJsonAsync($"{BankApi}transactions/{movement.Id}/assign", input);
            await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        using (var reader = app.ClientAs(TestActors.Person(company, BankRights.Read)))
        {
            using var upload = await UploadAsync(reader, $"accounts/{account.Id}/imports", Csv((Today, "X", null, "Y", 1m)), "x.csv");
            await upload.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            using var create = await reader.PostJsonAsync(BankApi + "accounts", new StatementAccountInput { Name = "x" });
            await create.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");

            // who may not see invoices gets no suggestions and no numbers
            Assert.Empty(await reader.GetJsonAsync<List<BankMatchDto>>($"{BankApi}transactions/{movement.Id}/candidates?all=true"));
        }

        await app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 238m)]));
        using (var reader = app.ClientAs(TestActors.Person(company, BankRights.Read)))
        {
            var allocation = Assert.Single((await reader.GetJsonAsync<BankTransactionDto>($"{BankApi}transactions/{movement.Id}")).Allocations);
            Assert.Equal((null, null, 238m), (allocation.DocumentId, allocation.DocumentNumber, allocation.Amount));
            Assert.DoesNotContain(invoice.Number!, await reader.AssertPageAsync("/bank/Transaction?id=" + movement.Id), StringComparison.Ordinal);
        }

        Assert.Equal(1, await app.CountAsync(admin, "payments.\"Payment\""));
    }

    [DatabaseFact]
    public async Task Another_company_finds_nothing()
    {
        var (admin, account) = await app.BankAsync();
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Lieferung");
        var (stranger, _) = await app.BankAsync();
        using var client = app.ClientAs(stranger);
        foreach (var address in new[] { $"accounts/{account.Id}", $"accounts/{account.Id}/imports", $"transactions/{movement.Id}", $"transactions/{movement.Id}/candidates" })
        {
            using var response = await client.GetAsync(new Uri(BankApi + address, UriKind.Relative));
            await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        using var ignore = await client.PostJsonAsync($"{BankApi}transactions/{movement.Id}/ignore", new BankIgnoreInput("x"));
        await ignore.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Assert.Equal(0, (await client.GetJsonAsync<PageResult<BankTransactionDto>>(BankApi + "transactions")).Total);
    }

    [DatabaseFact]
    public async Task A_file_without_columns_that_can_be_recognised_says_so_with_a_code()
    {
        var (admin, account) = await app.BankAsync();
        using var client = app.ClientAs(admin);
        var preview = await ReadAsync<StatementPreviewDto>(await UploadAsync(client, $"accounts/{account.Id}/imports/preview", Encoding.UTF8.GetBytes("a;b;c\r\n1;2;3\r\n"), "x.csv"));
        Assert.False(preview.CanImport);
        Assert.Contains(preview.Problems, p => p is { Code: "missing_columns", Text.Length: > 5 });
        Assert.Equal(["a", "b", "c"], preview.Headers);
        using (var refused = await UploadAsync(client, $"accounts/{account.Id}/imports", Encoding.UTF8.GetBytes("a;b;c\r\n1;2;3\r\n"), "x.csv"))
        {
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "missing_columns");
        }

        // the columns as JSON beside the file
        var mapped = await ReadAsync<StatementPreviewDto>(await UploadAsync(client, $"accounts/{account.Id}/imports/preview", Encoding.UTF8.GetBytes("a;b\r\n15.06.2026;3,00\r\n"), "x.csv", "{\"bookingDate\":0,\"amount\":1}"));
        Assert.Equal((true, 3m), (mapped.CanImport, mapped.Lines[0].Amount));

        // nothing of this may be a crash
        foreach (var (bytes, mapping, status) in new (byte[], string?, HttpStatusCode)[]
                 {
                     ([0xFF, 0xFE, 0x00, 0xD8, 0x00, 0x00], null, HttpStatusCode.OK),
                     (Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY b \"c\">]><a>&b;</a>"), null, HttpStatusCode.OK),
                     (Encoding.UTF8.GetBytes(":61:9999999999C99999999999999999999999999,99N\r\n:86:?"), null, HttpStatusCode.OK),
                     (Encoding.UTF8.GetBytes("a;b\r\n1;2\r\n"), "{kein json", HttpStatusCode.UnprocessableEntity),
                     (Encoding.UTF8.GetBytes("a;b\r\n1;2\r\n"), "{\"purpose\":null,\"amount\":-7}", HttpStatusCode.OK),
                 })
        {
            using var response = await UploadAsync(client, $"accounts/{account.Id}/imports/preview", bytes, "x.csv", mapping);
            Assert.Equal(status, response.StatusCode);
        }

        using (var none = await client.PostAsync(new Uri($"{BankApi}accounts/{account.Id}/imports/preview", UriKind.Relative), new MultipartFormDataContent { { new StringContent("x"), "note" } }))
        {
            await none.ProblemAsync(HttpStatusCode.UnprocessableEntity, "required");
        }

        using var gone = await client.PostJsonAsync($"{BankApi}accounts/{account.Id}/imports", new { token = "../../etc/passwd" });
        await gone.ProblemAsync(HttpStatusCode.UnprocessableEntity, "file_gone");
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_everything_stays()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number);
        Assert.Equal(BankTransactionState.Matched, movement.State);
        using var client = app.ClientAs(admin);
        Assert.Contains("href=\"/bank\"", await client.AssertPageAsync("/"), StringComparison.Ordinal);
        Assert.Contains(await TabsAsync(), t => t.Title == "Bankums\u00e4tze" && t.Count == 1);
        Assert.Contains(await TilesAsync(), t => t == "bank.open");
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Bank, async () =>
        {
            foreach (var address in new[] { "accounts", "transactions", $"transactions/{movement.Id}" })
            {
                using var response = await client.GetAsync(new Uri(BankApi + address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }

            foreach (var page in new[] { "/bank", "/bank/Import", "/bank/Transaction?id=" + movement.Id })
            {
                using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }

            Assert.DoesNotContain("href=\"/bank\"", await client.AssertPageAsync("/"), StringComparison.Ordinal);
            Assert.DoesNotContain(await TabsAsync(), t => t.Title == "Bankums\u00e4tze");
            Assert.DoesNotContain(await TilesAsync(), t => t == "bank.open");

            // the payment stays where it is
            Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));
        });
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);
        Assert.Single(await app.AccountsAsync(admin, a => a.ListAsync()));

        Task<IReadOnlyList<RecordTabDto>> TabsAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<IRecordContributions>().TabsAsync(new RecordRef("invoicing.invoice", invoice.Id)));
        Task<List<string>> TilesAsync() => app.AsAsync(admin, async sp => (await sp.GetRequiredService<IHome>().LoadAsync()).Tiles.Select(t => t.Id).ToList());
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string address, byte[] bytes, string name, string? mapping = null)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", name);
        if (mapping is not null)
        {
            content.Add(new StringContent(mapping), "mapping");
        }

        return client.PostAsync(new Uri(BankApi + address, UriKind.Relative), content);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            return JsonSerializer.Deserialize<T>(text, PageKit.Json)!;
        }
    }
}
