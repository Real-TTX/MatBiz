using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>The pages of the module, posted as a browser without the script does.</summary>
[Collection(PaymentsCollection.Name)]
public sealed partial class PaymentPageTests(PaymentsFactory app)
{
    private const string New = "/payments/Payments/New";

    [DatabaseFact]
    public async Task A_payment_is_checked_first_and_booked_by_the_second_button()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-5), CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var second = await app.InvoiceForAsync(admin, contact, null, Line("Kabel", 1m, 100m)); // 119.00
        var item = (await app.ItemOfAsync(admin, first.Id)).Item.Id;
        var other = (await app.ItemOfAsync(admin, second.Id)).Item.Id;
        using var client = app.ClientAs(admin);

        // the invoice the person came from is ticked, the amount is what it asks for within the discount
        var page = await client.AssertPageAsync($"{New}?item={item}");
        Assert.Contains("value=\"233,24\"", page, StringComparison.Ordinal);
        Assert.Matches($"value=\"{item}\"[^>]*checked", page);
        Assert.DoesNotMatch($"value=\"{other}\"[^>]*checked", page);
        Assert.DoesNotMatch("<t[dh][^>]*>\\s*<input[^>]*type=\"text\"", page);

        // both, a little less than is open: the split with the discount, nothing booked yet
        var key = Guid.CreateVersion7();
        var fields = new Dictionary<string, string>
        {
            ["Key"] = key.ToString(), ["Item"] = item.ToString(), ["Contact"] = contact.ToString(), ["Amount"] = "352,24", ["Date"] = "2026-06-15", ["Method"] = "transfer", ["Reference"] = "Sammler",
        };
        string check;
        using (var response = await PostAsync(client, $"{New}?item={item}", fields, "Check", item, other))
        {
            check = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Contains("4,76", check, StringComparison.Ordinal);
        Assert.Matches($"<form(?=[^>]*id=\"payment-book\")[^>]*action=\"/payments/Payments/New\\?item={item}&contact={contact}\"", check); // not to the check again
        var split = Split().Matches(check).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, split.Count);
        Assert.Equal(357m, (await app.ItemsAsync(admin, i => i.SummaryAsync())).Sums[0].Receivable);

        // booked, and the same form sent once more leads to the same booking and says that nothing new was booked, also with another amount
        foreach (var amount in new[] { "352,24", "360,00" })
        {
            using var booked = await PostAsync(client, $"{New}?item={item}", new Dictionary<string, string>(fields) { ["Discount"] = "true", ["Amount"] = amount }, null, [item, other], split);
            Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
            Assert.EndsWith("/payments/Payments/Details?id=" + key, booked.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(0m, (await app.AgreeAsync(admin, first.Id)).Open);
        Assert.Equal(0m, (await app.AgreeAsync(admin, second.Id)).Open);
        page = await client.AssertPageAsync("/payments/Payments/Details?id=" + key, "Zahlungseingang");
        Assert.Contains("Das ist schon gebucht.", page, StringComparison.Ordinal);
        Assert.Contains(first.Number!, page, StringComparison.Ordinal);
        Assert.Contains("data-payment-reverse", page, StringComparison.Ordinal);
        Assert.Contains("Sammler", await client.AssertPageAsync("/payments/Payments"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task What_is_refused_is_said_at_the_form_and_nothing_is_lost()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        using var client = app.ClientAs(admin);
        var fields = new Dictionary<string, string> { ["Item"] = item.ToString(), ["Contact"] = invoice.ContactId!.Value.ToString(), ["Amount"] = "abc", ["Date"] = "2026-06-15", ["Reference"] = "Mein Zweck" };
        using (var response = await PostAsync(client, $"{New}?item={item}", fields, "Check", item))
        {
            var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.Contains("Gib einen Betrag \u00fcber 0", page, StringComparison.Ordinal);
            Assert.Contains("Mein Zweck", page, StringComparison.Ordinal);
        }

        // paid by somebody else while the person looked at the split
        var split = $"{item:D}|238|0";
        await app.PayAsync(admin, invoice.Id, 100m);
        fields["Amount"] = "238";
        using (var response = await PostAsync(client, $"{New}?item={item}", fields, null, [item], [split]))
        {
            var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).Replace('\u00a0', ' ');
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains($"Von {invoice.Number} sind nur 138,00 \u20ac offen.", page, StringComparison.Ordinal);
        }

        // a page whose work is done leads on and says why
        await app.PayAsync(admin, invoice.Id, 138m);
        using var gone = await client.PostFormAsync("/payments/Payments", new Dictionary<string, string> { ["Item"] = item.ToString(), ["Amount"] = "5", ["Reason"] = "x", ["Date"] = "2026-06-15" }, "/payments/WriteOff?item=" + item);
        Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        Assert.Contains($"Von {invoice.Number} ist nichts offen.", await client.TextAsync(gone.Headers.Location!.ToString()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_invoice_cancelled_after_it_was_paid_says_what_to_give_back()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        var address = "/payments/Document?id=" + invoice.Id;
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync(address, invoice.Number);
        Assert.Contains("data-item-pay", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-money-back", page, StringComparison.Ordinal);

        await app.PayAsync(admin, invoice.Id, 238m);
        await app.CancelAsync(admin, invoice.Id);
        await app.DispatchAsync();
        page = (await client.AssertPageAsync(address)).Replace('\u00a0', ' ');
        Assert.Contains("Die Rechnung ist storniert. Zahl 238,00 \u20ac zur\u00fcck.", page, StringComparison.Ordinal);
        var refund = RefundLink().Match(page).Groups[1].Value;
        Assert.NotEmpty(refund);
        Assert.Contains("value=\"238,00\"", await client.AssertPageAsync(refund), StringComparison.Ordinal);
        using (var done = await client.PostFormAsync(refund, new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["Amount"] = "238,00", ["Date"] = "2026-06-15" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        Assert.Equal(0m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        Assert.DoesNotContain("data-money-back", await client.AssertPageAsync(address), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_page_opens_and_books()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-30) });
        var other = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, invoice.Id, 238m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m)); // 119.00 owed
        await app.DispatchAsync();
        var credit = (await app.ItemOfAsync(admin, invoice.Id)).Family[1].Id;
        var target = (await app.ItemOfAsync(admin, other.Id)).Item.Id;
        var rest = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 60m, ContactId = contact }));
        using var client = app.ClientAs(admin);

        // the list with its views, the contact with what belongs to no invoice yet
        var list = (await client.AssertPageAsync("/payments/OpenItems", "Offene Posten")).Replace('\u00a0', ' ');
        Assert.Contains("238,00 \u20ac offen", list, StringComparison.Ordinal);
        foreach (var status in new[] { "overdue", "credit", "settled", "blocked" })
        {
            await client.AssertPageAsync("/payments/OpenItems?status=" + status);
        }

        Assert.Contains("data-payments-rests", await client.AssertPageAsync("/payments/Contact?id=" + contact), StringComparison.Ordinal);

        // the rest of the payment to one invoice, the credit to the same one, the rest written off
        await SendAsync("/payments/Payments/Allocate?id=" + rest.Id, ("Item", target.ToString()), ("Amount", "60"));
        await SendAsync("/payments/Payments/Offset?credit=" + credit, ("Item", target.ToString()), ("Amount", "100,00"));
        await SendAsync("/payments/WriteOff?item=" + target, ("Reason", "Kleinbetrag"), ("Amount", "78"), ("Date", "2026-06-15"));
        Assert.Equal(0m, (await app.AgreeAsync(admin, other.Id)).Open);
        Assert.Equal(-19m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        var page = await client.AssertPageAsync("/payments/Document?id=" + other.Id);
        foreach (var kind in new[] { AllocationKind.Payment, AllocationKind.Offset, AllocationKind.WriteOff })
        {
            Assert.Contains($"data-booking=\"{kind}\"", page, StringComparison.Ordinal);
        }

        // taken back with a reason
        await SendAsync("/payments/Payments/Reverse?id=" + rest.Id, ("Reason", "Falsch"), ("Date", "2026-06-15"));
        Assert.Equal(60m, (await app.AgreeAsync(admin, other.Id)).Open);
        Assert.Contains("data-payment-reversed", await client.AssertPageAsync("/payments/Payments/Details?id=" + rest.Id), StringComparison.Ordinal);

        // blocked with a reason and lifted again, the invoice and the contact
        await SendAsync("/payments/Block?item=" + target, ("Reason", "Reklamation"), ("Until", "2026-07-01"));
        page = await client.AssertPageAsync("/payments/Document?id=" + other.Id);
        Assert.Contains("Reklamation", page, StringComparison.Ordinal);
        await SendAsync("/payments/Block?contact=" + contact, ("Reason", "Ratenzahlung"));
        Assert.Contains("Ratenzahlung", await client.AssertPageAsync("/payments/Contact?id=" + contact), StringComparison.Ordinal);
        Assert.Matches($"<form[^>]*action=\"/payments/Block\\?contact={contact}\"", await client.AssertPageAsync("/payments/Block?contact=" + contact));
        await SendAsync("/payments/Block?contact=" + contact + "&handler=Delete");
        await SendAsync("/payments/Block?item=" + target + "&handler=Delete");
        Assert.Null((await app.ItemOfAsync(admin, other.Id)).Item.Block);

        // without an invoice the page first asks who paid
        Assert.Contains("source-url", await client.AssertPageAsync(New), StringComparison.Ordinal);
        Assert.Contains(other.Number!, await client.AssertPageAsync(New + "?contact=" + contact), StringComparison.Ordinal);

        async Task SendAsync(string address, params (string Name, string Value)[] fields)
        {
            var form = address.Replace("&handler=Delete", string.Empty, StringComparison.Ordinal);
            using var response = await client.PostFormAsync(form, fields.Append((Name: "Key", Value: Guid.CreateVersion7().ToString())).ToDictionary(f => f.Name, f => f.Value), address);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, address + ": " + WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        }
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string page, Dictionary<string, string> fields, string? handler, params Guid[] items) =>
        PostAsync(client, page, fields, handler, items, []);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string page, Dictionary<string, string> fields, string? handler, Guid[] items, IReadOnlyList<string> split)
    {
        var token = await client.TokenAsync(page);
        var body = fields.Select(f => KeyValuePair.Create(f.Key, f.Value))
            .Append(KeyValuePair.Create("__RequestVerificationToken", token))
            .Concat(items.Select(i => KeyValuePair.Create("Items", i.ToString())))
            .Concat(split.Select(s => KeyValuePair.Create("Split", s)));
        using var content = new FormUrlEncodedContent(body);
        return await client.PostAsync(new Uri(handler is null ? page : page + "&handler=" + handler, UriKind.Relative), content);
    }

    [GeneratedRegex("name=\"Split\" value=\"([^\"]+)\"")]
    private static partial Regex Split();

    [GeneratedRegex("data-money-back.*?href=\"(/payments/Payments/Refund[^\"]+)\"", RegexOptions.Singleline)]
    private static partial Regex RefundLink();
}
