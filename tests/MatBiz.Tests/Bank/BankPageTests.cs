using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Bank;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Bank.BankFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Bank;

/// <summary>The pages of the bank, posted as a browser without the script does.</summary>
[Collection(BankCollection.Name)]
public sealed partial class BankPageTests(BankFactory app)
{
    [GeneratedRegex("<input[^>]*name=\"(Items|Kinds|Keys)\"[^>]*value=\"([^\"]*)\"")]
    private static partial Regex Hidden();

    [DatabaseFact]
    public async Task A_file_is_read_in_steps_and_a_missing_one_is_named()
    {
        var (admin, account) = await app.BankAsync();
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/bank", "Bank");

        // no file, an empty one, one that is none: the page says it at the field
        var none = await PostFileAsync(client, account.Id, null);
        Assert.Equal(HttpStatusCode.OK, none.Status);
        Assert.Contains("W\u00e4hle eine Datei.", none.Html, StringComparison.Ordinal);
        Assert.Contains("W\u00e4hle eine Datei.", (await PostFileAsync(client, account.Id, [])).Html, StringComparison.Ordinal);
        Assert.Contains("kein lesbarer Kontoauszug", (await PostFileAsync(client, account.Id, Encoding.UTF8.GetBytes("<a><b></a>"))).Html, StringComparison.Ordinal);

        // columns nobody can recognise are chosen
        var file = Encoding.UTF8.GetBytes("Eins;Zwei;Drei\r\n15.06.2026;Kundin <b>Fett</b>;12\r\n");
        var posted = await PostFileAsync(client, account.Id, file);
        Assert.Equal(HttpStatusCode.Redirect, posted.Status);
        var page = await client.AssertPageAsync(posted.Location!);
        Assert.Contains("data-problem=\"missing_columns\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"bank-import-do\"", page, StringComparison.Ordinal);
        var token = Regex.Match(posted.Location!, "token=([0-9a-f]+)").Groups[1].Value;
        var fields = new Dictionary<string, string> { ["account"] = account.Id.ToString(), ["token"] = token, ["BookingDate"] = "0", ["Name"] = "1", ["Amount"] = "2", ["Purpose"] = "" };
        using (var shown = await client.PostFormAsync(posted.Location!, fields, "/bank/Import?handler=Columns"))
        {
            var raw = await shown.Content.ReadAsStringAsync();
            Assert.Contains("id=\"bank-import-do\"", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("<b>Fett</b>", raw, StringComparison.Ordinal);
            Assert.Contains("12,00", raw, StringComparison.Ordinal);
        }

        using (var done = await client.PostFormAsync(posted.Location!, fields, "/bank/Import?handler=Import"))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            Assert.Contains("Neue Ums\u00e4tze: 1.", await client.AssertPageAsync(done.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        Assert.Equal(12m, Assert.Single(await app.MovementsAsync(admin)).Amount);
        var edit = await client.AssertPageAsync("/bank/Accounts/Edit?id=" + account.Id);
        var href = Regex.Match(edit, "href=\"(/bank/Accounts/Edit\\?handler=File[^\"]+)\"").Groups[1].Value;
        Assert.Equal(file, await client.GetByteArrayAsync(new Uri(href, UriKind.Relative)));

        // the file is gone: back to the first step with a sentence
        var gone = await client.AssertPageAsync($"/bank/Import?account={account.Id}&token={new string('a', 32)}");
        Assert.Contains("lade sie noch einmal hoch", gone, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_movement_is_assigned_in_two_steps_and_the_form_sent_twice_books_once()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, 100m, contact);
        var second = await app.InvoiceForAsync(admin, 200m, contact);
        var movement = await app.MoveAsync(admin, account.Id, 310m, "Sammelzahlung");
        using var client = app.ClientAs(admin);
        var detail = await client.AssertPageAsync("/bank/Transaction?id=" + movement.Id);
        Assert.Contains("data-movement-assign", detail, StringComparison.Ordinal);
        var assign = "/bank/Assign?id=" + movement.Id;
        var token = await client.TokenAsync(assign);
        var choose = await client.AssertPageAsync(assign);
        Assert.Contains(first.Number!, choose, StringComparison.Ordinal);
        Assert.Contains(second.Number!, choose, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Number!, await client.AssertPageAsync(assign + "&q=" + second.Number), StringComparison.Ordinal);

        // nothing chosen is said, not booked
        using (var empty = await client.PostFormAsync(assign, new Dictionary<string, string>(), assign + "&handler=Check"))
        {
            Assert.Contains("mindestens eine Rechnung", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var items = new[] { (await app.PartAsync(admin, first, 1m)).ItemId, (await app.PartAsync(admin, second, 1m)).ItemId };
        string check;
        using (var response = await PostAsync(client, token, assign, "&handler=Check", [.. items.Select(i => new KeyValuePair<string, string>("Items", i.ToString()))]))
        {
            check = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        Assert.Contains("Rest von 10,00", check, StringComparison.Ordinal);
        Assert.DoesNotMatch("<t[dh][^>]*>\\s*<input[^>]*type=\"text\"", check);
        var form = Hidden().Matches(check).Select(m => new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.Equal((2, 2, 2), (form.Count(f => f.Key == "Items"), form.Count(f => f.Key == "Kinds"), form.Count(f => f.Key == "Keys")));
        Assert.Equal(0, await app.CountAsync(admin, "bank.\"BankAllocation\""));

        // an amount that is none stays in the form
        using (var wrong = await PostAsync(client, token, assign, null, [.. form, new("Amounts[0]", "abc"), new("Amounts[1]", "200,00")]))
        {
            var html = WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync());
            Assert.Contains("value=\"abc\"", html, StringComparison.Ordinal);
            Assert.Contains("Gib einen Betrag", html, StringComparison.Ordinal);
        }

        for (var i = 0; i < 2; i++)
        {
            using var booked = await PostAsync(client, token, assign, null, [.. form, new("Amounts[0]", "100,00"), new("Amounts[1]", "200,00"), new("Credit", "true")]);
            Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
        }

        var done = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Matched, 2, 10m), (done.State, done.Allocations.Count, done.Allocations.Sum(a => a.Credit)));
        Assert.Contains(movement.Id.ToString(), await client.AssertPageAsync("/bank/Document?kind=Invoice&id=" + first.Id), StringComparison.Ordinal);

        // taking back asks first
        var back = $"/bank/Unassign?id={movement.Id}&allocation={done.Allocations[0].Id}";
        await client.AssertPageAsync(back, "Zuordnung aufheben");
        using (var taken = await client.PostFormAsync(back, new Dictionary<string, string> { ["Reason"] = "Irrtum" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, taken.StatusCode);
        }

        Assert.Equal(BankTransactionState.Open, (await app.AgreeAsync(admin, movement.Id)).State);
    }

    /// <summary>Every field with a name and a value a browser sends, as the page wrote it.</summary>
    [GeneratedRegex("<input(?=[^>]*\\bname=\"((?:Items|Kinds|Keys|Amounts|Discounts)[^\"]*)\")(?=[^>]*\\bvalue=\"([^\"]*)\")[^>]*>")]
    private static partial Regex Sent();

    [DatabaseFact]
    public async Task The_cash_discount_of_the_second_invoice_is_booked_with_the_second()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var plain = await app.InvoiceForAsync(admin, 119m, contact);
        var less = await app.InvoiceForAsync(admin, 238m, contact, d => d with { DocumentDate = Today.AddDays(-5), CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var movement = await app.MoveAsync(admin, account.Id, 352.24m, "Zwei auf einmal");
        using var client = app.ClientAs(admin);
        var assign = "/bank/Assign?id=" + movement.Id;
        var token = await client.TokenAsync(assign);
        var items = new[] { (await app.PartAsync(admin, plain, 1m)).ItemId, (await app.PartAsync(admin, less, 1m)).ItemId };
        using var response = await PostAsync(client, token, assign, "&handler=Check", [.. items.Select(i => new KeyValuePair<string, string>("Items", i.ToString()))]);
        var form = Sent().Matches(WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync())).Select(m => new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.Equal(["", "4,76"], form.Where(f => f.Key.StartsWith("Discounts", StringComparison.Ordinal)).Select(f => f.Value).Order(StringComparer.Ordinal));
        using var booked = await PostAsync(client, token, assign, null, form);
        Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);

        var done = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Matched, 4.76m), (done.State, done.Allocations.Single(a => a.DocumentId == less.Id).Discount));
        Assert.Equal((0m, 0m), ((await app.ItemAsync(admin, plain.Id)).Open, (await app.ItemAsync(admin, less.Id)).Open));
    }

    [DatabaseFact]
    public async Task What_is_ticked_stays_while_another_invoice_is_searched()
    {
        var (admin, account) = await app.BankAsync();
        var first = await app.InvoiceForAsync(admin, 100m);
        var second = await app.InvoiceForAsync(admin, 200m);
        var third = await app.InvoiceForAsync(admin, 300m);
        var movement = await app.MoveAsync(admin, account.Id, 310m, "Sammelzahlung");
        using var client = app.ClientAs(admin);
        var assign = "/bank/Assign?id=" + movement.Id;
        var token = await client.TokenAsync(assign);
        var ticked = (await app.PartAsync(admin, first, 1m)).ItemId;
        using var response = await PostAsync(client, token, assign, "&handler=Search", [new("Items", ticked.ToString()), new("q", second.Number!)]);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Matches($"<input[^>]*value=\"{ticked}\"[^>]*checked", html);
        Assert.Single(Regex.Matches(html, "<input[^>]*name=\"Items\"[^>]*checked"));
        Assert.Contains(second.Number!, html, StringComparison.Ordinal);
        Assert.DoesNotContain(third.Number!, html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{second.Number}\"", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Set_aside_and_open_again()
    {
        var (admin, account) = await app.BankAsync();
        var movement = await app.MoveAsync(admin, account.Id, -900m, "Miete");
        using var client = app.ClientAs(admin);
        var ignore = "/bank/Ignore?id=" + movement.Id;
        using (var empty = await client.PostFormAsync(ignore, new Dictionary<string, string> { ["Note"] = "" }))
        {
            Assert.Contains("Schreib kurz, was es ist.", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (await client.PostFormAsync(ignore, new Dictionary<string, string> { ["Note"] = "Miete Juni" }))
        {
        }

        var page = "/bank/Transaction?id=" + movement.Id;
        Assert.Contains("Miete Juni", await client.AssertPageAsync(page), StringComparison.Ordinal);
        using (await client.PostFormAsync(page, new Dictionary<string, string>(), page + "&handler=Reopen"))
        {
        }

        Assert.Equal(BankTransactionState.Open, (await app.AgreeAsync(admin, movement.Id)).State);

        // the list, its search and its views
        foreach (var query in new[] { "?q=900", "?q=Miete", "?state=Open", "?state=Matched", "?direction=out&account=" + account.Id, "?account=nichts", "?sort=amount&dir=asc&page=9" })
        {
            await client.AssertPageAsync("/bank" + query);
        }

        using (await client.PostFormAsync("/bank", new Dictionary<string, string>(), "/bank?handler=AutoMatch"))
        {
        }

        Assert.Contains("Kein Umsatz war eindeutig.", await client.AssertPageAsync("/bank"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_account_is_made_once_and_errors_stand_at_their_fields()
    {
        var (admin, _) = await app.BankAsync();
        using var client = app.ClientAs(admin);
        var fields = new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["Name"] = "Sparkonto", ["Iban"] = "DE00 1", ["Currency"] = "EUR", ["IsActive"] = "true" };
        using (var wrong = await client.PostFormAsync("/bank/Accounts/Edit", fields))
        {
            Assert.Contains("Diese IBAN stimmt nicht.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        fields["Iban"] = CustomerIban;
        for (var i = 0; i < 2; i++)
        {
            using var made = await client.PostFormAsync("/bank/Accounts/Edit", fields);
            Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
        }

        Assert.Equal(2, (await app.AccountsAsync(admin, a => a.ListAsync())).Count);
        Assert.Contains("DE02 1203 0000 0000 2020 51", await client.AssertPageAsync("/bank"), StringComparison.Ordinal);

        // with two accounts the page asks which one
        Assert.Contains("name=\"account\"", await client.AssertPageAsync("/bank/Import"), StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string token, string page, string? more, List<KeyValuePair<string, string>> fields)
    {
        fields.Add(new("__RequestVerificationToken", token));
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(new Uri(page + more, UriKind.Relative), content);
    }

    private static async Task<(HttpStatusCode Status, string Html, string? Location)> PostFileAsync(HttpClient client, Guid account, byte[]? file)
    {
        using var content = new MultipartFormDataContent { { new StringContent(await client.TokenAsync("/bank/Import")), "__RequestVerificationToken" }, { new StringContent(account.ToString()), "account" } };
        if (file is not null)
        {
            content.Add(new ByteArrayContent(file), "file", "auszug.csv");
        }

        using var response = await client.PostAsync(new Uri("/bank/Import", UriKind.Relative), content);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), response.Headers.Location?.ToString());
    }
}
