using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>The pages of supplier invoices (W-04), posted as a browser without the script does.</summary>
[Collection(PurchasingCollection.Name)]
public sealed partial class SupplierInvoicePageTests(PurchasingFactory app)
{
    private const string Invoices = "/purchasing/Invoices";

    private static readonly DateOnly Today = new(2026, 6, 15);

    private Task<T> PayablesAsync<T>(BizActor actor, Func<PayablesService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PayablesService>()));

    private async Task<PayableDto> BalanceAsync(BizActor actor, Guid invoice) => (await PayablesAsync(actor, p => p.GetAsync(invoice)))!.Balance;

    [DatabaseFact]
    public async Task An_uploaded_invoice_is_matched_approved_and_paid()
    {
        var (_, admin) = await app.CompanyAsync();
        var (supplier, _, order, receipt) = await app.BoughtAsync(admin);
        using var client = app.ClientAs(admin);

        // the empty list offers the upload itself; the form says when there is no file
        Assert.Contains(Invoices + "/Import", await client.AssertPageAsync(Invoices, "Eingangsrechnungen"), StringComparison.Ordinal);
        using (var none = await UploadAsync(client, null, "leer.xml"))
        {
            Assert.Contains("W\u00e4hle eine Datei.", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        string address;
        using (var uploaded = await UploadAsync(client, SupplierInvoiceKit.PaperOf(order).Xml(), "rechnung.xml"))
        {
            Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
            address = uploaded.Headers.Location!.ToString();
        }

        var id = Guid.Parse(address[(address.LastIndexOf('=') + 1)..]);
        Assert.Equal(Invoices + "/Details?id=" + id, address);
        var page = Plain(await client.AssertPageAsync(address, "RE-4711"));
        Assert.Contains("data-checks-ok", page, StringComparison.Ordinal);
        Assert.Contains("HiFi-Versand", page, StringComparison.Ordinal);
        Assert.Contains(order.Number!, page, StringComparison.Ordinal);
        Assert.Contains("327,25 \u20ac", page, StringComparison.Ordinal);
        Assert.Contains(address + "&handler=Original", page, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"reason\" id=\"reason-approve\"", page, StringComparison.Ordinal); // nothing deviates: no reason is asked for
        using (var original = await client.GetAsync(new Uri(address + "&handler=Original", UriKind.Relative)))
        {
            Assert.Equal("attachment", original.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Equal("nosniff", Assert.Single(original.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal(SupplierInvoiceKit.PaperOf(order).Xml(), await original.Content.ReadAsByteArrayAsync());
        }

        // the same file again leads to the draft it has
        using (var again = await UploadAsync(client, SupplierInvoiceKit.PaperOf(order).Xml(), "nochmal.xml"))
        {
            Assert.Equal(address, again.Headers.Location!.ToString());
            Assert.Contains("Diese Datei ist schon da.", await client.TextAsync(address), StringComparison.Ordinal);
        }

        // one line and its order: "Speichern und naechste" goes through them
        var match = await app.MatchAsync(admin, id);
        var line = Invoices + "/Match?id=" + id;
        page = await client.AssertPageAsync(line, "Position 1 zuordnen");
        Assert.Contains("1 von 2", page, StringComparison.Ordinal);
        Assert.Contains("data-match-next", page, StringComparison.Ordinal);
        var fields = new Dictionary<string, string>
        {
            ["Id"] = id.ToString(), ["Line"] = match.Lines[0].LineId.ToString(), ["Revision"] = match.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["OrderLine"] = string.Empty,
        };
        using (var next = await client.PostFormAsync(line, fields, line + "&line=" + match.Lines[0].LineId + "&handler=Next"))
        {
            Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
            Assert.EndsWith("&line=" + match.Lines[1].LineId, next.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        Assert.Null((await app.MatchAsync(admin, id)).Lines[0].OrderLineId);
        page = await client.AssertPageAsync(line + "&line=" + match.Lines[1].LineId, "Position 2 zuordnen");
        Assert.DoesNotContain("data-match-next", page, StringComparison.Ordinal);
        match = await app.MatchAsync(admin, id);
        fields["Revision"] = match.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using (var proposed = await client.PostFormAsync(line, fields, line + "&line=" + match.Lines[0].LineId + "&handler=Propose"))
        {
            Assert.Equal(HttpStatusCode.Redirect, proposed.StatusCode);
        }

        Assert.False((await app.MatchAsync(admin, id)).HasDeviation);

        // approved and paid
        var draft = (await app.DocsAsync(admin, d => d.GetAsync(id)))!;
        await SendAsync(client, address, address + "&handler=Action", ("action", PurchaseInvoiceActions.Approve), ("revision", draft.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        page = Plain(await client.AssertPageAsync(address, "RE-4711"));
        Assert.Contains("ER-2026-0001", page, StringComparison.Ordinal);
        Assert.Matches("data-pay=\"open\">327,25 \u20ac", page);
        Assert.Contains("/purchasing/Pay?id=" + id, page, StringComparison.Ordinal);
        Assert.Contains(receipt.Number!, page, StringComparison.Ordinal); // the chain: order, goods receipt, invoice

        page = Plain(await client.AssertPageAsync("/purchasing/Pay?id=" + id, "Zahlung erfassen"));
        Assert.Contains("value=\"327,25\"", page, StringComparison.Ordinal);
        Assert.Contains("DE89 3704 0044 0532 0130 00", page, StringComparison.Ordinal);
        await SendAsync(client, "/purchasing/Pay?id=" + id, null, ("Key", Guid.CreateVersion7().ToString()), ("Amount", "327,25"), ("Date", "2026-06-15"), ("Method", "transfer"), ("Reference", "SEPA 7"));
        page = Plain(await client.AssertPageAsync(address));
        Assert.Matches("data-pay=\"open\">0,00 \u20ac", page);
        Assert.Contains("SEPA 7", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/purchasing/Pay?id=", page, StringComparison.Ordinal);

        // the tabs at the order and at the supplier, the list
        page = Plain(await client.AssertPageAsync("/purchasing/OrderInvoices?id=" + order.Id));
        Assert.Contains("RE-4711", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-bill>", page, StringComparison.Ordinal);
        Assert.Contains("/purchasing/OrderInvoices?id=" + order.Id, await client.AssertPageAsync("/purchasing/Details?id=" + order.Id), StringComparison.Ordinal);
        Assert.Contains("RE-4711", await client.AssertPageAsync("/purchasing/SupplierInvoices?id=" + supplier.Id), StringComparison.Ordinal);
        Assert.Contains("RE-4711", await client.AssertPageAsync(Invoices + "?status=paid"), StringComparison.Ordinal);
        Assert.DoesNotContain("RE-4711", await client.AssertPageAsync(Invoices + "?status=open"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_deviation_asks_for_its_reason_on_the_page()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var paper = SupplierInvoiceKit.PaperOf(order);
        var draft = await app.ImportAsync(admin, paper with { Lines = [paper.Lines[0] with { Price = 120m }, paper.Lines[1]] });
        using var client = app.ClientAs(admin);
        var address = Invoices + "/Details?id=" + draft.Id;
        var page = await client.AssertPageAsync(address);
        Assert.Contains("id=\"reason-approve\"", page, StringComparison.Ordinal);
        Assert.Contains("Abweichung", page, StringComparison.Ordinal);
        Assert.Contains("Grund f\u00fcr \u201eFreigeben\u201c", WebUtility.HtmlDecode(page), StringComparison.Ordinal); // two reasons on the page: each says its button
        Assert.Contains("Grund f\u00fcr \u201eAblehnen\u201c", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Contains(Invoices + "/Match?id=" + draft.Id + "&line=", page, StringComparison.Ordinal);
        var revision = draft.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using (var refused = await client.PostFormAsync(address, new Dictionary<string, string> { ["action"] = "approve", ["revision"] = revision }, address + "&handler=Action"))
        {
            var text = refused.StatusCode == HttpStatusCode.Redirect ? await client.TextAsync(refused.Headers.Location!.ToString()) : WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
            Assert.Contains("Trage einen Grund", text, StringComparison.Ordinal);
        }

        Assert.Equal(PurchaseInvoiceStates.Draft, await app.StateAsync(admin, draft.Id));
        await SendAsync(client, address, address + "&handler=Action", ("action", "approve"), ("revision", revision), ("reason", "Preis telefonisch geklaert"));
        Assert.Contains("Preis telefonisch geklaert", await client.AssertPageAsync(address), StringComparison.Ordinal);

        // only a credit note is asked for the invoice it corrects
        Assert.DoesNotContain("Input.Fields[invoiceReference]", await client.AssertPageAsync(Invoices + "/Edit"), StringComparison.Ordinal);
        Assert.Contains("Input.Fields[invoiceReference]", await client.AssertPageAsync("/purchasing/CreditNotes/Edit"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_form_that_is_sent_twice_books_once()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, receipt) = await app.BoughtAsync(admin);
        using var client = app.ClientAs(admin);

        // "Rechnung erfassen" at the order and at the goods receipt
        Assert.Contains(Invoices + "/FromOrder?order=" + order.Id, await client.AssertPageAsync("/purchasing/Details?id=" + order.Id), StringComparison.Ordinal);
        Assert.Contains(Invoices + "/FromOrder?order=" + order.Id + "&receipt=" + receipt.Id, await client.AssertPageAsync("/purchasing/Receipts/Details?id=" + receipt.Id), StringComparison.Ordinal);
        var form = Invoices + "/FromOrder?order=" + order.Id;
        var page = await client.AssertPageAsync(form, "Rechnung erfassen");
        Assert.Matches($"value=\"{receipt.Id}\"[^>]*checked", page);
        var key = Guid.CreateVersion7();
        var fields = new Dictionary<string, string> { ["Order"] = order.Id.ToString(), ["Key"] = key.ToString(), ["ExternalNumber"] = "RE-1", ["InvoiceDate"] = "2026-06-10" };
        using (var none = await client.PostFormAsync(form, fields))
        {
            Assert.Contains("W\u00e4hle mindestens einen Wareneingang.", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        fields["Receipts"] = receipt.Id.ToString();
        var token = await client.TokenAsync(form);
        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token });
            using var response = await client.PostAsync(new Uri(form, UriKind.Relative), content);
            return response.Headers.Location?.ToString();
        }));
        Assert.All(answers, a => Assert.Equal(Invoices + "/Details?id=" + key, a));
        Assert.Equal(1, (await app.InvoicesAsync(admin, i => i.SummaryAsync())).Drafts);
        Assert.Contains("Alles ist berechnet", await client.AssertPageAsync(form), StringComparison.Ordinal);
        Assert.DoesNotContain(Invoices + "/FromOrder", await client.AssertPageAsync("/purchasing/Receipts/Details?id=" + receipt.Id), StringComparison.Ordinal);

        // a payment sent twice is booked once and says so
        await app.InvoicesAsync(admin, i => i.ApproveAsync(key));
        var pay = "/purchasing/Pay?id=" + key;
        var payment = new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["Amount"] = "100", ["Date"] = "2026-06-15" };
        foreach (var said in new[] { "Die Zahlung ist gebucht.", "Das ist schon gebucht." })
        {
            using var response = await client.PostFormAsync(pay, payment);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains(said, await client.TextAsync(response.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        Assert.Equal(227.25m, (await BalanceAsync(admin, key)).Open);

        // more than is open and no number at all are said at the form, and nothing typed is lost
        foreach (var (amount, said) in new[] { ("300", "Es sind nur 227,25 \u20ac offen."), ("abc", "Gib eine Zahl ein.") })
        {
            using var response = await client.PostFormAsync(pay, new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["Amount"] = amount, ["Date"] = "2026-06-15", ["Reference"] = "Mein Zweck" });
            var text = Plain(WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(said, text, StringComparison.Ordinal);
            Assert.Contains("Mein Zweck", text, StringComparison.Ordinal);
        }

        // paid by somebody else in the meantime: the page leads on
        await PayablesAsync(admin, p => p.PayAsync(key, new SupplierPaymentInput { Amount = 227.25m }));
        using var gone = await client.GetAsync(new Uri(pay, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        Assert.Contains("RE-1 ist schon ausgeglichen.", await client.TextAsync(gone.Headers.Location!.ToString()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Cash_discount_a_credit_and_a_booking_taken_back_have_their_pages()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var first = await app.ApprovedAsync(admin, new SupplierPaper { Terms = "#SKONTO#TAGE=10#PROZENT=2.00#\n" });
        var second = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-4712", Due = new DateOnly(2026, 6, 12) });
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Lines = [new PaperLine("Lautsprecher", 1m, 100m)] });
        using var client = app.ClientAs(admin);

        // the list with its views
        var list = Plain(await client.AssertPageAsync("/purchasing/Payables", "Zu bezahlen"));
        Assert.Contains("RE-4711", list, StringComparison.Ordinal);
        Assert.Contains("238,00 \u20ac \u00fcberf\u00e4llig", list, StringComparison.Ordinal);
        foreach (var (status, shown, hidden) in new[] { ("overdue", "RE-4712", "RE-4711"), ("discount", "RE-4711", "RE-4712"), ("credit", "GS-1", "RE-4711") })
        {
            list = await client.AssertPageAsync("/purchasing/Payables?status=" + status);
            Assert.Contains(shown, list, StringComparison.Ordinal);
            Assert.DoesNotContain(hidden, list, StringComparison.Ordinal);
        }

        // paid within the time of the cash discount: the amount less it is proposed
        var page = Plain(await client.AssertPageAsync("/purchasing/Pay?id=" + first.Id));
        Assert.Contains("value=\"233,24\"", page, StringComparison.Ordinal);
        Assert.Contains("value=\"4,76\"", page, StringComparison.Ordinal);
        await SendAsync(client, "/purchasing/Pay?id=" + first.Id, null, ("Key", Guid.CreateVersion7().ToString()), ("Amount", "233,24"), ("CashDiscount", "4,76"), ("Date", "2026-06-15"));
        Assert.Equal((0m, 4.76m), ((await BalanceAsync(admin, first.Id)).Open, (await BalanceAsync(admin, first.Id)).Discount));

        // the credit against the other invoice, the rest of it comes back
        page = await client.AssertPageAsync(SupplierInvoiceTypes.CreditNotePages + "/Details?id=" + credit.Id, "GS-1");
        Assert.Contains("/purchasing/Offset?id=" + credit.Id, page, StringComparison.Ordinal);
        page = Plain(await client.AssertPageAsync("/purchasing/Offset?id=" + credit.Id, "Verrechnen"));
        Assert.Contains("RE-4712 \u00b7 238,00 \u20ac", page, StringComparison.Ordinal);
        Assert.Contains("value=\"119,00\"", page, StringComparison.Ordinal);
        await SendAsync(client, "/purchasing/Offset?id=" + credit.Id, null, ("Key", Guid.CreateVersion7().ToString()), ("Invoice", second.Id.ToString()), ("Amount", "100,00"));
        Assert.Equal((138m, -19m), ((await BalanceAsync(admin, second.Id)).Open, (await BalanceAsync(admin, credit.Id)).Open));
        page = Plain(await client.AssertPageAsync("/purchasing/Pay?id=" + credit.Id, "Erstattung erfassen"));
        Assert.Contains("value=\"19,00\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-pay-iban", page, StringComparison.Ordinal);
        await SendAsync(client, "/purchasing/Pay?id=" + credit.Id, null, ("Key", Guid.CreateVersion7().ToString()), ("Amount", "19"), ("Date", "2026-06-15"));
        Assert.Equal(0m, (await BalanceAsync(admin, credit.Id)).Open);

        // a booking is taken back with a reason, once
        var payment = Assert.Single((await PayablesAsync(admin, p => p.GetAsync(first.Id)))!.Payments);
        var reverse = "/purchasing/ReversePayment?id=" + payment.Id;
        Assert.Contains(reverse, await client.AssertPageAsync(Invoices + "/Details?id=" + first.Id), StringComparison.Ordinal);
        using (var refused = await client.PostFormAsync(reverse, new Dictionary<string, string> { ["Date"] = "2026-06-15" }))
        {
            Assert.Contains("Gib den Grund an.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        await SendAsync(client, reverse, null, ("Reason", "Falsches Konto"), ("Date", "2026-06-15"));
        Assert.Equal(238m, (await BalanceAsync(admin, first.Id)).Open);
        page = await client.AssertPageAsync(Invoices + "/Details?id=" + first.Id);
        Assert.Contains("Zahlung zur\u00fcckgenommen", page, StringComparison.Ordinal);
        Assert.DoesNotContain(reverse, page, StringComparison.Ordinal);
        using var gone = await client.GetAsync(new Uri(reverse, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        Assert.Contains("schon zur\u00fcckgenommen", await client.TextAsync(gone.Headers.Location!.ToString()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_invoice_is_captured_by_hand()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        using var client = app.ClientAs(admin);
        var edit = Invoices + "/Edit?contact=" + supplier.Id;
        var page = await client.AssertPageAsync(edit);
        Assert.Contains("value=\"2026-06-15\"", page, StringComparison.Ordinal); // it came in today
        Assert.Contains("Trage ein, was auf der Rechnung steht.", page, StringComparison.Ordinal);
        Assert.Contains("Trage ein, was auf der Gutschrift steht.", await client.AssertPageAsync(SupplierInvoiceTypes.CreditNotePages + "/Edit?contact=" + supplier.Id), StringComparison.Ordinal);
        var credits = await client.GetAsync(new Uri(SupplierInvoiceTypes.CreditNotePages, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, credits.StatusCode);
        Assert.Contains("kind=creditNote", credits.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_page_asks_for_its_right_and_another_company_sees_nothing()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, _, order, _) = await app.BoughtAsync(admin);
        var draft = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order));
        var open = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-9" });
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-9", TypeCode = "381", Lines = [new PaperLine("Lautsprecher", 1m, 10m)] });
        var paid = await PayablesAsync(admin, p => p.PayAsync(open.Id, new SupplierPaymentInput { Amount = 10m, Date = Today }));
        const string read = PurchasingRights.InvoicesRead, write = PurchasingRights.InvoicesWrite, pay = PurchasingRights.InvoicesPay;
        (string Address, string Right, bool Own)[] pages =
        [
            (Invoices, read, false),
            (Invoices + "/Details?id=" + draft.Id, read, true),
            (Invoices + "/Details?id=" + draft.Id + "&handler=Original", read, true),
            (Invoices + "/Edit?id=" + draft.Id, write, true),
            (Invoices + "/Line?id=" + draft.Id, write, true),
            (Invoices + "/Match?id=" + draft.Id, write, true),
            (Invoices + "/Import", write, false),
            (Invoices + "/FromOrder?order=" + order.Id, write, true),
            (SupplierInvoiceTypes.CreditNotePages + "/Details?id=" + credit.Id, read, true),
            (SupplierInvoiceTypes.CreditNotePages + "/Edit", write, false),
            ("/purchasing/Payables", read, false),
            ("/purchasing/Pay?id=" + open.Id, pay, true),
            ("/purchasing/Offset?id=" + credit.Id, pay, true),
            ("/purchasing/ReversePayment?id=" + paid.Id, pay, true),
            ("/purchasing/OrderInvoices?id=" + order.Id, read, true),
            ("/purchasing/SupplierInvoices?id=" + supplier.Id, read, true),
        ];
        string[] every = [PurchasingRights.Read, "contacts.read", read, write, PurchasingRights.InvoicesApprove, pay];
        using var other = app.ClientAs((await app.CompanyAsync()).Admin);
        foreach (var (address, right, own) in pages)
        {
            Assert.Equal((address, HttpStatusCode.OK), (address, await StatusAsync(TestActors.Person(company.Id, every), address)));
            Assert.Equal((address, HttpStatusCode.Forbidden), (address, await StatusAsync(TestActors.Person(company.Id, [.. every.Where(r => r != right)]), address)));
            if (own)
            {
                using var response = await other.GetAsync(new Uri(address, UriKind.Relative));
                Assert.Equal((address, HttpStatusCode.NotFound), (address, response.StatusCode));
            }
        }

        // whoever only reads sees no way to approve, to pay or to change
        using var reader = app.ClientAs(TestActors.Person(company.Id, read));
        var page = await reader.AssertPageAsync(Invoices + "/Details?id=" + open.Id);
        Assert.DoesNotContain("data-action=", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/purchasing/Pay?id=", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-reverse", page, StringComparison.Ordinal);
        Assert.DoesNotContain(Invoices + "/Import", await reader.AssertPageAsync(Invoices), StringComparison.Ordinal);

        async Task<HttpStatusCode> StatusAsync(BizActor actor, string address)
        {
            using var client = app.ClientAs(actor);
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            return response.StatusCode;
        }
    }

    private static string Plain(string html) => html.Replace('\u00a0', ' ');

    private static async Task SendAsync(HttpClient client, string page, string? post, params (string Name, string Value)[] fields)
    {
        using var response = await client.PostFormAsync(page, fields.ToDictionary(f => f.Name, f => f.Value), post);
        Assert.True(response.StatusCode == HttpStatusCode.Redirect, page + ": " + ErrorText().Match(WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync())).Value);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[]? bytes, string name)
    {
        var token = await client.TokenAsync(Invoices + "/Import");
        using var content = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } };
        if (bytes is not null)
        {
            content.Add(new ByteArrayContent(bytes), "file", name);
        }

        return await client.PostAsync(new Uri(Invoices + "/Import", UriKind.Relative), content);
    }

    [GeneratedRegex("<main.*", RegexOptions.Singleline)]
    private static partial Regex ErrorText();
}
