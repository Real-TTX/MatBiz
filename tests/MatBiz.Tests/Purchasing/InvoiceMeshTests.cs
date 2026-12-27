using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatBiz.Tests.Purchasing;

/// <summary>InvoiceMesh as the recogniser of files without the data of an e-invoice (W-04), against a small server in this process that answers as it does.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class InvoiceMeshTests(PurchasingFactory app)
{
    private const string Key = "im_only-for-this-test";

    /// <summary>A picture: MatBiz itself reads nothing in it.</summary>
    private static readonly byte[] Scan = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 7];

    /// <summary>What InvoiceMesh read of an invoice over two items, as its API writes it.</summary>
    private static string Extracted(string type = "380", string number = "RE-9001") => $$"""
        {
          "format": "PDF", "method": "text", "extracted": { "fields": { "BT-1": { "value": "falsch", "confidence": "Low", "source": "Text Zeile 1" } }, "groups": {} },
          "corrected": {
            "fields": {
              "BT-1": { "value": "{{number}}", "confidence": "Medium", "source": "Text Zeile 3" }, "BT-2": { "value": "2026-06-10", "confidence": "High" }, "BT-3": { "value": "{{type}}" },
              "BT-5": { "value": "EUR" }, "BT-9": { "value": "2026-07-10" }, "BT-27": { "value": "HiFi-Versand" }, "BT-31": { "value": "DE 136695976" }, "BT-72": { "value": "2026-06-05" },
              "BT-84": { "value": "DE89 3704 0044 0532 0130 00" }, "BT-109": { "value": "275.00" }, "BT-110": { "value": "52.25" }, "BT-112": { "value": "327.25" }, "BT-115": { "value": "327.25" }
            },
            "groups": {
              "BG-25": [
                { "fields": { "BT-153": { "value": "Lautsprecher Paar" }, "BT-155": { "value": "LS-1" }, "BT-129": { "value": "2" }, "BT-130": { "value": "H87" }, "BT-146": { "value": "100" }, "BT-131": { "value": "200.00" }, "BT-151": { "value": "S" }, "BT-152": { "value": "19" } }, "origin": null },
                { "fields": { "BT-153": { "value": "Kabel 3 m" }, "BT-155": { "value": "KB-2" }, "BT-129": { "value": "10" }, "BT-130": { "value": "H87" }, "BT-146": { "value": "7.5" }, "BT-131": { "value": "75.00" }, "BT-151": { "value": "S" }, "BT-152": { "value": "19" } } }
              ],
              "BG-23": [ { "fields": { "BT-116": { "value": "275.00" }, "BT-117": { "value": "52.25" }, "BT-118": { "value": "S" }, "BT-119": { "value": "19" } } } ]
            }
          },
          "corrections": [], "messages": [], "rawFields": []
        }
        """;

    private const string Report = """
        { "status": "Invalid", "errors": 1, "warnings": 1, "infos": 0, "xrechnungReady": false, "xrechnungMissing": ["BT-10"], "checks": [],
          "findings": [ { "ruleId": "PL-3", "severity": "Warning", "scope": "Plausibility", "message": "Die IBAN ist neu.", "location": "BT-84", "value": "DE89" },
                        { "ruleId": "BR-DE-15", "severity": "Error", "scope": "XRechnung", "message": "Die Leitweg-ID fehlt.", "location": "BT-10", "value": null } ] }
        """;

    [DatabaseFact]
    public async Task Without_InvoiceMesh_nothing_is_missing()
    {
        var (_, admin) = await app.CompanyAsync();
        var import = await app.ImportAsync(admin, Scan, "scan.png");
        Assert.Null(import.Read);

        // the draft, the upload and the list say nothing about it
        var checks = (await app.InvoicesAsync(admin, i => i.ChecksAsync(import.Document.Id)))!;
        Assert.Null(checks.ReportFileId);
        Assert.DoesNotContain(checks.Checks, c => c.Code == InvoiceCheckCodes.RecognizerSilent);
        Assert.Null(await app.InvoicesAsync(admin, i => i.ReportAsync(import.Document.Id)));
        using var client = app.ClientAs(admin);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"{PurchasingFactory.Api}invoices/{import.Document.Id}/report", UriKind.Relative))).StatusCode);
        foreach (var page in new[] { "/purchasing/Invoices", "/purchasing/Invoices/Import", "/purchasing/Invoices/Details?id=" + import.Document.Id })
        {
            var html = await client.AssertPageAsync(page);
            Assert.DoesNotContain("InvoiceMesh", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("data-checks-report", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task With_InvoiceMesh_the_report_is_attached()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, items, order, _) = await app.BoughtAsync(admin);
        await using var mesh = await Mesh.StartAsync();
        await ConnectAsync(company.Id, mesh.Address + "/");

        var import = await app.ImportAsync(admin, Scan, "scan \u00fc.png");
        var draft = import.Document;

        // it was handed over with the key, asked until it was through, and its values are in the draft: a guess, whatever it says
        Assert.Equal(("POST /api/v1/invoices", "Bearer " + Key, "MatBiz"), mesh.Asked.First());
        Assert.All(mesh.Asked, a => Assert.Equal("Bearer " + Key, a.Authorization));
        Assert.Equal(2, mesh.Asked.Count(a => a.Request == "GET /api/v1/invoices/7"));
        Assert.Equal(Scan, mesh.Received.Single());
        Assert.Equal((InvoiceSources.Recognized, false, ContactMatch.ByVatId, supplier.Id), (import.Read!.Source, import.Read.Exact, import.SupplierBy, draft.ContactId));
        Assert.Equal(("RE-9001", InvoiceSources.Recognized, "DE89370400440532013000"), (draft.Field(PurchasingDocuments.ExternalNumber), draft.Field(PurchasingDocuments.SourceFormat), draft.Field(PurchasingDocuments.Iban)));
        Assert.Equal((275m, 52.25m, 327.25m), (draft.Totals.Net, draft.Totals.Tax, draft.Totals.Gross));
        Assert.Equal([items[0].Id, items[1].Id], draft.Lines.Select(l => l.ItemId!.Value));
        Assert.All(draft.Lines, l => Assert.Equal((TaxCaseKeys.Input, 19m, "Stk"), (l.TaxCase, l.TaxPercent, l.Unit)));
        Assert.Equal(InvoiceCheckSeverity.Info, (await app.ChecksAsync(admin, draft.Id))[InvoiceCheckCodes.Guessed]);

        // the report hangs on the draft as a file to download, the original is the picture as it came
        var page = "/purchasing/Invoices/Details?id=" + draft.Id;
        using var client = app.ClientAs(admin);
        Assert.Contains("data-checks-report", await client.AssertPageAsync(page, "RE-9001"), StringComparison.Ordinal);
        using var report = await client.GetAsync(new Uri(page + "&handler=Report", UriKind.Relative));
        Assert.Equal(("attachment", "text/plain"), (report.Content.Headers.ContentDisposition!.DispositionType, report.Content.Headers.ContentType!.MediaType));
        var text = Encoding.UTF8.GetString(await report.Content.ReadAsByteArrayAsync());
        Assert.Contains("BR-DE-15: Die Leitweg-ID fehlt. (BT-10)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("BR-DE-15", StringComparison.Ordinal) < text.IndexOf("PL-3", StringComparison.Ordinal), text);
        using var same = await client.GetAsync(new Uri($"{PurchasingFactory.Api}invoices/{draft.Id}/report", UriKind.Relative));
        Assert.Equal(await report.Content.ReadAsByteArrayAsync(), await same.Content.ReadAsByteArrayAsync());
        using var original = await client.GetAsync(new Uri(page + "&handler=Original", UriKind.Relative));
        Assert.Equal(Scan, await original.Content.ReadAsByteArrayAsync());

        // an e-invoice says itself what it means and stays here; so does a file of a company that did not connect it
        var asked = mesh.Asked.Count;
        Assert.True((await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order).Xml())).Read!.Exact);
        var (_, other) = await app.CompanyAsync();
        Assert.Null((await app.ImportAsync(other, Scan, "scan.png")).Read);
        Assert.Equal(asked, mesh.Asked.Count);
    }

    [DatabaseFact]
    public async Task A_server_that_does_not_help_never_stops_an_upload()
    {
        await using var elsewhere = await Mesh.StartAsync();
        foreach (var (name, answer, silent) in new (string, Func<HttpContext, IResult?>, bool)[]
        {
            ("wrong key", _ => Results.Json(new { error = "no" }, statusCode: 401), true),
            ("broken", _ => Results.StatusCode(500), true),
            ("no json", _ => Results.Text("<html>hello</html>", "text/html"), true),
            ("json of something else", _ => Results.Json(new[] { 1, 2 }), true),
            ("redirect", c => Results.Redirect(elsewhere.Address + c.Request.Path, preserveMethod: true), true),
            ("too much", _ => Results.Text(new string(' ', InvoiceMeshRecognizer.MaxAnswerBytes + 1)), true),
            ("deep", _ => Results.Text(new string('[', 5000)), true),
            ("not taken", _ => Results.Json(new { documents = Array.Empty<int>(), problems = new[] { "no" } }, statusCode: 422), false),
            ("nothing read", c => c.Request.Path.Value!.EndsWith("/extracted", StringComparison.Ordinal) ? Results.StatusCode(409) : null, false),
            ("failed", c => c.Request.Method == "GET" && c.Request.Path.Value!.EndsWith("/7", StringComparison.Ordinal) ? Results.Json(new { summary = new { processingStatus = "failed" } }) : c.Request.Method == "GET" ? Results.StatusCode(409) : null, false),
        })
        {
            var (company, admin) = await app.CompanyAsync();
            await using var mesh = await Mesh.StartAsync(answer);
            await ConnectAsync(company.Id, mesh.Address);
            var import = await app.ImportAsync(admin, Scan, "scan.png");
            Assert.True(import.Read is null, name);
            Assert.True(!mesh.Asked.IsEmpty, name);
            Assert.True(silent == (await app.ChecksAsync(admin, import.Document.Id)).ContainsKey(InvoiceCheckCodes.RecognizerSilent), name);
        }

        // the key never went to where a redirect pointed
        Assert.Empty(elsewhere.Asked);

        // nobody there at all
        var (last, person) = await app.CompanyAsync();
        await ConnectAsync(last.Id, "http://127.0.0.1:1");
        Assert.Contains(InvoiceCheckCodes.RecognizerSilent, (await app.ChecksAsync(person, (await app.ImportAsync(person, Scan, "scan.png")).Document.Id)).Keys);
    }

    [DatabaseFact]
    public async Task Nobody_waits_longer_than_the_limit()
    {
        var (company, admin) = await app.CompanyAsync();
        await using var mesh = await Mesh.StartAsync(c => c.Request.Method == "GET" ? Results.Json(new { summary = new { processingStatus = "processing" } }) : null);
        await ConnectAsync(company.Id, mesh.Address);
        var found = await app.AsAsync(admin, sp => new InvoiceMeshRecognizer(new PurchasingContext(sp), sp.GetRequiredService<IHttpClientFactory>(), NullLogger<InvoiceMeshRecognizer>.Instance)
        {
            Limit = TimeSpan.FromMilliseconds(600), Pause = TimeSpan.FromMilliseconds(50),
        }.RecognizeAsync(new RecognizerFile("scan.png", "image/png", Scan)));
        Assert.Equal((true, (ReadInvoiceDto?)null), (found!.Failed, found.Read));
        Assert.True(mesh.Asked.Count > 2);
    }

    [DatabaseFact]
    public async Task The_key_is_a_secret_and_the_address_one_of_the_web()
    {
        var (company, admin) = await app.CompanyAsync();
        await ConnectAsync(company.Id, "https://mesh.example");
        using var client = app.ClientAs(admin);
        Assert.DoesNotContain(Key, await client.TextAsync("/Settings/Module?id=purchasing"), StringComparison.Ordinal);
        Assert.Equal([PurchasingModule.RecognizerUrlKey], (await app.TrySetAsync(company.Id, ModuleIds.Purchasing, PurchasingModule.RecognizerUrlKey, "file:///etc/passwd")).Errors.Keys);
        Assert.Null(InvoiceMeshRecognizer.AddressOf("file:///etc/passwd"));
        Assert.Null(InvoiceMeshRecognizer.AddressOf("https://person:word@mesh.example"));
        Assert.Null(InvoiceMeshRecognizer.AddressOf("https://mesh.example/?a=b"));
        Assert.Null(InvoiceMeshRecognizer.AddressOf(" "));
        Assert.Equal("https://mesh.example/im", InvoiceMeshRecognizer.AddressOf(" https://mesh.example/im/ "));
    }

    [Fact]
    public void A_rate_that_stands_at_the_totals_only_is_the_rate_of_the_lines()
    {
        const string Json = """
            { "corrected": { "groups": {
                "BG-25": [ { "fields": { "BT-153": { "value": "Kabel" }, "BT-131": { "value": "100.00" } } } ],
                "BG-23": [ { "fields": { "BT-116": { "value": "100.00" }, "BT-117": { "value": "19.00" }, "BT-119": { "value": "19" } } } ] } } }
            """;
        Assert.Equal(19m, Assert.Single(Read(Json)!.Lines).TaxPercent);
        var open = Read(Json.Replace("BT-119", "BT-000", StringComparison.Ordinal))!;
        Assert.True(InvoiceMapping.HasUnknownTax(open));
    }

    [Fact]
    public void The_answer_is_held_to_what_an_invoice_can_be()
    {
        // a credit note takes back: its amounts are below zero, also when the paper writes them without a sign
        var credit = Read(Extracted("381"))!;
        Assert.Equal((ReadInvoiceKind.CreditNote, -2m, -200m, 100m, -327.25m), (credit.Kind, credit.Lines[0].Quantity, credit.Lines[0].Net, credit.Lines[0].UnitPrice, credit.Totals!.Gross!.Value));
        Assert.Equal((-275m, -52.25m), (credit.Taxes[0].Net, credit.Taxes[0].Tax));
        Assert.Equal("RE-9001", credit.Number); // what a person corrected there counts, not what was read first

        // an invoice below zero is one too
        Assert.Equal(ReadInvoiceKind.CreditNote, Read("""{"corrected":{"fields":{"BT-1":{"value":"G1"},"BT-112":{"value":"-10"}},"groups":{}}}""")!.Kind);

        // more lines than a document has: the amounts per tax are enough
        var lines = string.Join(',', Enumerable.Range(1, 1001).Select(i => "{\"fields\":{\"BT-153\":{\"value\":\"" + i.ToString(CultureInfo.InvariantCulture) + "\"}}}"));
        var many = Read("{\"corrected\":{\"fields\":{\"BT-1\":{\"value\":\"A\"}},\"groups\":{\"BG-25\":[" + lines + "]}}}")!;
        Assert.Equal((true, 0), (many.LinesOmitted, many.Lines.Count));

        // values nobody can use are missing, texts are cut and cleaned
        var odd = Read("""{"corrected":{"fields":{"BT-1":{"value":"A\u0000B"},"BT-2":{"value":"10.06.2026"},"BT-5":{"value":"EURO"},"BT-27":{"value":12},"BT-40":{"value":"D1"},"BT-112":{"value":"9999999999999999"},"BT-9":null},"groups":[]}}""")!;
        Assert.Equal(("AB", (DateOnly?)null, (string?)null, (string?)null, (string?)null, (ReadTotalsDto?)null), (odd.Number, odd.InvoiceDate, odd.Currency, odd.Seller!.Name, odd.Seller.Country, odd.Totals));

        // and what is no invoice is none
        foreach (var nothing in new[] { "[]", "7", "{}", """{"corrected":7}""", """{"corrected":{"fields":[],"groups":{}}}""", """{"corrected":{"fields":{"BT-22":{"value":"hello"}},"groups":{}}}""" })
        {
            Assert.Null(Read(nothing));
        }

        Assert.Null(ReportOf("[]"));
        Assert.Null(ReportOf("""{"findings":7}"""));
        Assert.NotNull(ReportOf("""{"findings":[7,{},{"message":"x"}]}"""));
    }

    private static ReadInvoiceDto? Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return InvoiceMeshAnswer.Read(document.RootElement);
    }

    private static string? ReportOf(string json)
    {
        using var document = JsonDocument.Parse(json);
        return InvoiceMeshAnswer.Report(document.RootElement, "de");
    }

    private async Task ConnectAsync(long company, string address)
    {
        await app.SetAsync(company, ModuleIds.Purchasing, PurchasingModule.RecognizerUrlKey, address);
        await app.SetAsync(company, ModuleIds.Purchasing, PurchasingModule.RecognizerKeyKey, Key);
    }

    /// <summary>InvoiceMesh as far as MatBiz asks it: takes a file, works on it for one question, then has what it read and its report.</summary>
    private sealed class Mesh(WebApplication web, ConcurrentQueue<(string Request, string Authorization, string Agent)> asked, ConcurrentQueue<byte[]> received) : IAsyncDisposable
    {
        public string Address { get; } = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        /// <summary>What it was asked, in order.</summary>
        public ConcurrentQueue<(string Request, string Authorization, string Agent)> Asked { get; } = asked;

        public ConcurrentQueue<byte[]> Received { get; } = received;

        /// <param name="answer">Answers instead; null for the usual answer.</param>
        public static async Task<Mesh> StartAsync(Func<HttpContext, IResult?>? answer = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var web = builder.Build();
            var asked = new ConcurrentQueue<(string Request, string Authorization, string Agent)>();
            var received = new ConcurrentQueue<byte[]>();
            var questions = 0;
            web.Run(async http =>
            {
                asked.Enqueue((http.Request.Method + " " + http.Request.Path, http.Request.Headers.Authorization.ToString(), http.Request.Headers.UserAgent.ToString()));
                var result = answer?.Invoke(http);
                if (result is null && http.Request.Method == "POST")
                {
                    var form = await http.Request.ReadFormAsync();
                    using var copy = new MemoryStream();
                    await form.Files.Single().CopyToAsync(copy);
                    received.Enqueue(copy.ToArray());
                    result = Results.Json(new { documents = new[] { new { id = 7, fileName = form.Files[0].FileName, processingStatus = "queued", url = "/api/v1/invoices/7" } }, problems = Array.Empty<string>() }, statusCode: 202);
                }

                result ??= http.Request.Path.Value switch
                {
                    "/api/v1/invoices/7" => Results.Json(new { summary = new { id = 7, processingStatus = Interlocked.Increment(ref questions) == 1 ? "processing" : "processed" } }),
                    "/api/v1/invoices/7/extracted" => Results.Text(Extracted(), "application/json", Encoding.UTF8),
                    "/api/v1/invoices/7/report" => Results.Text(Report, "application/json", Encoding.UTF8),
                    _ => Results.StatusCode((int)HttpStatusCode.NotFound),
                };
                await result.ExecuteAsync(http);
            });
            await web.StartAsync();
            return new Mesh(web, asked, received);
        }

        public async ValueTask DisposeAsync() => await web.DisposeAsync();
    }
}
