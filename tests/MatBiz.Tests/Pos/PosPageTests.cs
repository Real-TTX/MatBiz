using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Pos;
using MatBiz.Pos;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>The pages of the till, posted as the browser does.</summary>
[Collection(PosCollection.Name)]
public sealed class PosPageTests(PosFactory app)
{
    [DatabaseFact]
    public async Task A_shift_from_opening_to_closing()
    {
        var (admin, till) = await app.TillAsync();
        var item = await app.ItemAsync(admin, "Kabel <b>lang</b>", 11.90m, number: "K-1");
        using var client = app.ClientAs(admin);
        var closed = await client.AssertPageAsync("/pos", "Kasse 1");
        Assert.Contains("data-till-practice", closed, StringComparison.Ordinal);
        Assert.Contains("id=\"till-open\"", closed, StringComparison.Ordinal);

        // an amount that is none stays in the form
        using (var wrong = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["RegisterId"] = till.Id.ToString(), ["OpeningCash"] = "abc" }, "/pos?handler=Open"))
        {
            var html = await wrong.Content.ReadAsStringAsync();
            Assert.Contains("value=\"abc\"", html, StringComparison.Ordinal);
        }

        var key = Guid.CreateVersion7().ToString();
        for (var i = 0; i < 2; i++)
        {
            // the second time the form is an old page that is sent again
            using var open = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["RegisterId"] = till.Id.ToString(), ["OpeningCash"] = "150,00", ["Key"] = key }, "/pos?handler=Open");
            Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
        }

        // looking for it, asking for the price, selling
        using (var found = JsonDocument.Parse(await client.GetStringAsync(new Uri("/pos?handler=Search&q=K-1", UriKind.Relative))))
        {
            Assert.True(found.RootElement.GetProperty("exact").GetBoolean());
            Assert.Equal(item.Id, found.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid());
        }

        string Cart(string given) => JsonSerializer.Serialize(new
        {
            registerId = till.Id, total = 23.8m, lines = new[] { new { itemId = item.Id, quantity = "2" } }, payments = new[] { new { kind = "Cash", amount = given } },
        });
        using (var quoted = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["Cart"] = Cart("50") }, "/pos?handler=Quote"))
        using (var quote = JsonDocument.Parse(await quoted.Content.ReadAsStringAsync()))
        {
            Assert.True(quote.RootElement.GetProperty("canPay").GetBoolean());
            Assert.StartsWith("26,20", quote.RootElement.GetProperty("changeText").GetString(), StringComparison.Ordinal);
        }

        using (var little = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["Cart"] = Cart("5"), ["Key"] = NewKey() }, "/pos?handler=Pay"))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, little.StatusCode);
            Assert.Contains("too_little", await little.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var ids = new HashSet<Guid>();
        var basket = NewKey();
        for (var i = 0; i < 2; i++)
        {
            using var paid = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["Cart"] = Cart("50"), ["Key"] = basket }, "/pos?handler=Pay");
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            using var answer = JsonDocument.Parse(await paid.Content.ReadAsStringAsync());
            ids.Add(answer.RootElement.GetProperty("id").GetGuid());
        }

        var sale = Assert.Single(ids);
        await client.AssertPageAsync("/pos/Sales", "Kassenbons");
        var raw = await client.GetStringAsync(new Uri("/pos/Sales/Details?id=" + sale, UriKind.Relative));
        Assert.DoesNotContain("<b>lang</b>", raw, StringComparison.Ordinal);
        Assert.Contains("data-sale-cancel", raw, StringComparison.Ordinal);
        using (var receipt = await client.GetAsync(new Uri("/pos/Sales/Details?handler=Receipt&id=" + sale, UriKind.Relative)))
        {
            Assert.Equal("application/pdf", receipt.Content.Headers.ContentType?.MediaType);
        }

        // taken back: without a reason the page asks for it, twice makes one
        var cancel = "/pos/Sales/Cancel?id=" + sale;
        var token = await client.TokenAsync(cancel);
        async Task<HttpResponseMessage> CancelAsync(string reason)
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string> { ["Id"] = sale.ToString(), ["Reason"] = reason, ["__RequestVerificationToken"] = token });
            return await client.PostAsync(new Uri(cancel, UriKind.Relative), body);
        }

        using (var asked = await CancelAsync(string.Empty))
        {
            Assert.Contains("warum du stornierst", WebUtility.HtmlDecode(await asked.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var first = await CancelAsync("Falsch"))
        using (var second = await CancelAsync("Falsch"))
        {
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
            Assert.Equal(first.Headers.Location, second.Headers.Location);
            Assert.Contains("Falsch", await client.AssertPageAsync(first.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("data-sale-cancel ", await client.GetStringAsync(new Uri("/pos/Sales/Details?id=" + sale, UriKind.Relative)), StringComparison.Ordinal);

        // cash, then the closing
        var shift = (await app.ShiftsAsync(admin, s => s.CurrentAsync(till.Id)))!.Id;
        using (var cash = await client.PostFormAsync("/pos/Shifts/Cash?id=" + shift, new Dictionary<string, string> { ["Id"] = shift.ToString(), ["Kind"] = "Withdrawal", ["Amount"] = "50", ["Reason"] = "Bank" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, cash.StatusCode);
            Assert.Contains("100,00", await client.AssertPageAsync(cash.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        var close = "/pos/Shifts/Close?id=" + shift;
        var page = await client.AssertPageAsync(close);
        Assert.DoesNotContain("100,00", page, StringComparison.Ordinal);
        var entries = Regex.Match(page, "name=\"Entries\" value=\"(\\d+)\"").Groups[1].Value;
        Assert.Equal("3", entries);
        using (var done = await client.PostFormAsync(close, new Dictionary<string, string> { ["Id"] = shift.ToString(), ["Entries"] = entries, ["CountedCash"] = "99,50" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            var report = await client.AssertPageAsync(done.Headers.Location!.ToString(), "Abschluss 1");
            Assert.Contains("0,50", report, StringComparison.Ordinal);
            Assert.Contains("data-shift-csv", report, StringComparison.Ordinal);
        }

        await client.AssertPageAsync("/pos/Shifts", "Tagesabschl");
        using var csv = await client.GetAsync(new Uri("/pos/Shifts/Details?handler=Csv&id=" + shift, UriKind.Relative));
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
    }

    [DatabaseFact]
    public async Task A_till_and_its_keys_are_set_up()
    {
        var (admin, till) = await app.TillAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, number: "K-1");
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/pos/Registers", "Kassen");
        var key = Guid.CreateVersion7().ToString();
        for (var i = 0; i < 2; i++)
        {
            using var saved = await client.PostFormAsync("/pos/Registers/Edit", new Dictionary<string, string> { ["Key"] = key, ["Name"] = "Theke", ["Code"] = "T", ["IsActive"] = "true" });
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(2, (await app.RegistersAsync(admin, r => r.ListAsync())).Count);
        using (var taken = await client.PostFormAsync("/pos/Registers/Edit", new Dictionary<string, string> { ["Name"] = "Theke 2", ["Code"] = "T", ["IsActive"] = "true" }))
        {
            Assert.Contains("schon eine andere Kasse", WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Contains(item.Id.ToString(), await client.GetStringAsync(new Uri("/pos/Registers/Key?handler=Pick&q=Kabel", UriKind.Relative)), StringComparison.Ordinal);
        var address = "/pos/Registers/Key?register=" + till.Id;
        async Task<string> RevisionAsync() => Regex.Match(await client.AssertPageAsync(address), "name=\"Revision\" value=\"(\\d+)\"").Groups[1].Value;
        using (var none = await client.PostFormAsync(address, new Dictionary<string, string> { ["Register"] = till.Id.ToString(), ["Revision"] = await RevisionAsync() }))
        {
            Assert.Contains("hle einen Artikel", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync(address, new Dictionary<string, string> { ["Register"] = till.Id.ToString(), ["Revision"] = await RevisionAsync(), ["ItemId"] = item.Id.ToString(), ["Label"] = "Kurz", ["Group"] = "Hifi" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var made = Assert.Single(await app.RegistersAsync(admin, r => r.KeysAsync(till.Id)));
        Assert.Contains("Kurz", await client.AssertPageAsync("/pos/Registers/Edit?id=" + till.Id), StringComparison.Ordinal);
        await app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(0m)));
        Assert.Contains($"data-till-key=\"{item.Id}\"", await client.AssertPageAsync("/pos"), StringComparison.Ordinal);
        var edit = $"{address}&id={made.Id}";
        using (var removed = await client.PostFormAsync(edit, new Dictionary<string, string> { ["Register"] = till.Id.ToString(), ["Revision"] = await RevisionAsync() }, edit + "&handler=Remove"))
        {
            Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        }

        Assert.Empty(await app.RegistersAsync(admin, r => r.KeysAsync(till.Id)));
    }

    [DatabaseFact]
    public async Task Who_may_only_sell_sells_and_prints_the_own_receipts()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.SerialItemAsync(admin, 499m, "SN-A", "SN-B");
        var others = await app.SalesAsync(admin, s => s.CompleteAsync(Basket(till, [Line(item) with { Extensions = Serials("SN-B") }], Cash(499m)), NewKey()));
        var seller = TestActors.Person(admin.CompanyId!.Value, PosRights.Sell);
        using var client = app.ClientAs(seller);
        await client.AssertPageAsync("/pos");
        var cart = JsonSerializer.Serialize(new
        {
            registerId = till.Id, total = 499m, payments = new[] { new { kind = "Cash", amount = "500" } },
            lines = new[] { new { itemId = item.Id, quantity = "1", fields = Array.Empty<object>() } },
        });
        string fields;
        using (var quoted = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["Cart"] = cart }, "/pos?handler=Quote"))
        {
            Assert.Equal(HttpStatusCode.OK, quoted.StatusCode);
            using var quote = JsonDocument.Parse(await quoted.Content.ReadAsStringAsync());
            fields = JsonSerializer.Serialize(quote.RootElement.GetProperty("lines")[0].GetProperty("fields").EnumerateArray()
                .Where(f => f.GetProperty("required").GetBoolean()).Select(f => new { key = f.GetProperty("key").GetString(), type = f.GetProperty("type").GetString(), value = "SN-A" }));
        }

        Guid sale;
        using (var paid = await client.PostFormAsync("/pos", new Dictionary<string, string> { ["Cart"] = cart.Replace("\"fields\":[]", "\"fields\":" + fields, StringComparison.Ordinal), ["Key"] = NewKey() }, "/pos?handler=Pay"))
        {
            var said = await paid.Content.ReadAsStringAsync();
            Assert.True(paid.StatusCode == HttpStatusCode.OK, said);
            using var answer = JsonDocument.Parse(said);
            sale = answer.RootElement.GetProperty("id").GetGuid();
            using var receipt = await client.GetAsync(new Uri(answer.RootElement.GetProperty("receipt").GetString()!, UriKind.Relative));
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (receipt.StatusCode, receipt.Content.Headers.ContentType?.MediaType));
        }

        // its goods left, and what others sold stays closed, like the lists and the page of a sale
        Assert.Equal(0m, await app.OnHandAsync(admin, item));
        foreach (var address in new[] { "/pos?handler=Receipt&id=" + others.Id, "/pos/Sales", "/pos/Sales/Details?id=" + sale, "/pos/Sales/Details?handler=Receipt&id=" + sale, "/pos/Shifts" })
        {
            using var closed = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.True(closed.StatusCode == HttpStatusCode.Forbidden, address);
        }

        Assert.Equal("forbidden", await Invoicing.InvoicingFactory.CodeAsync(() => app.SalesAsync(seller, s => s.FindAsync(sale))));
        Assert.Equal("forbidden", await Invoicing.InvoicingFactory.CodeAsync(() => app.SalesAsync(seller, s => s.ReceiptPdfAsync(others.Id))));
    }

    [DatabaseFact]
    public async Task Whoever_sends_the_sale_of_somebody_else_again_is_offered_no_receipt_that_does_not_open()
    {
        var (admin, till, _) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var form = new Dictionary<string, string>
        {
            ["Key"] = NewKey(),
            ["Cart"] = JsonSerializer.Serialize(new { registerId = till.Id, total = 11.9m, lines = new[] { new { itemId = item.Id, quantity = "1" } }, payments = new[] { new { kind = "Cash", amount = "20" } } }),
        };
        async Task<(Guid Id, string? Receipt)> PayAsync(Kernel.Hosting.BizActor actor)
        {
            using var client = app.ClientAs(actor);
            using var paid = await client.PostFormAsync("/pos", form, "/pos?handler=Pay");
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            using var answer = JsonDocument.Parse(await paid.Content.ReadAsStringAsync());
            return (answer.RootElement.GetProperty("id").GetGuid(), answer.RootElement.TryGetProperty("receipt", out var receipt) ? receipt.GetString() : null);
        }

        var first = await PayAsync(admin);
        Assert.NotNull(first.Receipt);
        Assert.Equal((first.Id, null), await PayAsync(TestActors.Person(admin.CompanyId!.Value, PosRights.Sell)));
        Assert.Equal(first, await PayAsync(TestActors.Person(admin.CompanyId!.Value, PosRights.Sell, PosRights.Read)));
    }

    [DatabaseFact]
    public async Task The_customer_at_the_till_can_be_taken_away_again()
    {
        var (admin, _, _) = await app.OpenAsync();
        await app.PosSettingAsync(admin, PosModule.AskCustomerKey, "true");
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/pos");
        Assert.Contains("data-clearable", page, StringComparison.Ordinal);
        Assert.Contains($"data-person=\"{admin.PersonId}\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_closing_with_a_typing_error_says_that_something_came_in_between()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        using var client = app.ClientAs(admin);
        var close = "/pos/Shifts/Close?id=" + shift.Id;
        Dictionary<string, string> Form(string entries, string counted) => new() { ["Id"] = shift.Id.ToString(), ["Entries"] = entries, ["CountedCash"] = counted };
        static string Entries(string html) => Regex.Match(html, "name=\"Entries\" value=\"(\\d+)\"").Groups[1].Value;
        var seen = Entries(await client.AssertPageAsync(close));
        const string Moved = "Inzwischen kam etwas dazu";
        using (var typo = await client.PostFormAsync(close, Form(seen, "abc")))
        {
            Assert.DoesNotContain(Moved, WebUtility.HtmlDecode(await typo.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        await app.SellAsync(admin, till, item, 11.90m);
        using (var typo = await client.PostFormAsync(close, Form(seen, "abc")))
        {
            var html = WebUtility.HtmlDecode(await typo.Content.ReadAsStringAsync());
            Assert.Contains(Moved, html, StringComparison.Ordinal);
            Assert.NotEqual(seen, Entries(html));
        }

        // the amount was right, the number old: said once
        using var old = await client.PostFormAsync(close, Form(seen, "100"));
        Assert.Single(Regex.Matches(WebUtility.HtmlDecode(await old.Content.ReadAsStringAsync()), Moved));
    }

    [DatabaseFact]
    public async Task Who_only_sells_sees_the_till_and_nothing_else()
    {
        var (admin, _, _) = await app.OpenAsync();
        using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, PosRights.Read, PosRights.Sell));
        var page = await client.AssertPageAsync("/pos");
        Assert.Contains("data-till=", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-till-close", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-till-registers", page, StringComparison.Ordinal);
    }
}
