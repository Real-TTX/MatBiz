using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Payments.PaymentsFactory;

namespace MatBiz.Tests.Payments;

/// <summary>What the review of the module found in the bookings: each test was red before its repair.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PaymentReviewTests(PaymentsFactory app)
{
    private const string Invoices = "invoicing.read";

    private static DocumentLineInput[] WithDeduction => [Line("Lautsprecher", 1m, 100m), Line("Abzug", -1m, 10m)];

    [DatabaseFact]
    public async Task A_swiss_customer_settles_with_the_cash_discount_the_invoice_says()
    {
        var admin = TestActors.Admin(await app.CompanyAsync("Skonto", "CH"));
        var contact = await app.CustomerAsync(admin, c => c with { Country = "CH", PostalCode = "8004", City = "Zuerich" });
        Func<DocumentInput, DocumentInput> three = d => d with { CashDiscountPercent = 3m, CashDiscountDays = 10 };
        var up = await app.InvoiceForAsync(admin, contact, three, Line("Kabel", 1m, 100m)); // 108.10: 3 % are 3.24, the invoice says 3.25
        var down = await app.InvoiceForAsync(admin, contact, three, Line("Kabel", 1m, 98.98m)); // 107.00: 3 % are 3.21, the invoice says 3.20
        Assert.Equal((108.10m, 104.85m), (up.Totals.Payable, up.Totals.CashDiscount!.Payable));
        Assert.Equal((107.00m, 103.80m), (down.Totals.Payable, down.Totals.CashDiscount!.Payable));
        await app.DispatchAsync();

        // both together ask for what the two papers say
        var both = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(contact, null, Today)));
        Assert.Equal(208.65m, both.Amount);
        Assert.Equal([3.25m, 3.20m], both.Items.Select(i => i.Discount));

        foreach (var (invoice, discount) in new[] { (up, 3.25m), (down, 3.20m) })
        {
            var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
            var proposal = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(contact, null, Today, [item])));
            Assert.Equal((invoice.Totals.CashDiscount!.Payable, discount, 0m), (proposal.Amount, proposal.Items[0].Discount, proposal.Rest));
            await app.PayAsync(admin, invoice.Id, proposal.Amount, discount);
            Assert.Equal(0m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        }

        // the exact percent is allowed as well, more than either is not
        var again = await app.InvoiceForAsync(admin, contact, three, Line("Kabel", 1m, 98.98m));
        Assert.Equal("discount_too_high", await CodeAsync(() => app.PayAsync(admin, again.Id, 103.78m, 3.22m)));
        await app.PayAsync(admin, again.Id, 103.79m, 3.21m);
        Assert.Equal(0m, (await app.AgreeAsync(admin, again.Id)).Open);
    }

    [DatabaseFact]
    public async Task A_deduction_that_is_taken_back_is_set_off_within_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);

        // never paid, the goods back, then all of it: nothing is owed by anybody
        var unpaid = await app.InvoiceForAsync(admin, contact, null, WithDeduction); // 107.10
        await app.IssueAsync(admin, await app.CreditAsync(admin, unpaid, 1m, 0m)); // -119.00
        await app.CancelAsync(admin, unpaid.Id); // +11.90
        Assert.All((await app.AgreeAsync(admin, unpaid.Id)).Family, i => Assert.Equal(0m, i.Open));
        Assert.Equal(0, (await app.ItemsAsync(admin, i => i.SummaryAsync())).Open);

        // paid: one credit over exactly the money
        var paid = await app.InvoiceForAsync(admin, contact, null, WithDeduction);
        await app.PayAsync(admin, paid.Id, 107.10m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, paid, 1m, 0m));
        await app.CancelAsync(admin, paid.Id);
        Assert.Equal(-107.10m, Assert.Single((await app.AgreeAsync(admin, paid.Id)).Family, i => i.Open != 0m).Open);

        // a piece and then the deduction: what the invoice shows is what its item asks for
        var part = await app.InvoiceForAsync(admin, contact, null, Line("Lautsprecher", 2m, 50m), Line("Abzug", -1m, 10m));
        await app.IssueAsync(admin, await app.CreditAsync(admin, part, 1m, 0m)); // -59.50
        await app.IssueAsync(admin, await app.CreditAsync(admin, part, 0m, 1m)); // +11.90
        Assert.Equal((59.50m, 59.50m), (await app.AgreeAsync(admin, part.Id)) is var d ? (d.Open, d.Item.Open) : default);
    }

    [DatabaseFact]
    public async Task Discount_and_write_off_after_a_credit_note_are_split_over_what_is_left()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        async Task<DocumentDto> HalfAsync()
        {
            var invoice = await app.InvoiceForAsync(
                admin, contact, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 }, Line("Lautsprecher", 1m, 100m), Line("Buch", 1m, 100m, rate: "reduced")); // 119.00 + 107.00
            await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 0m, 1m));
            Assert.Equal(119m, (await app.AgreeAsync(admin, invoice.Id)).Open);
            return invoice;
        }

        var payment = await app.PayAsync(admin, (await HalfAsync()).Id, 116.62m, 2.38m);
        var discount = Assert.Single(Assert.Single(payment.Allocations, a => a.Kind == AllocationKind.CashDiscount).Taxes);
        Assert.Equal((19m, 2.38m, 0.38m), (discount.Percent, discount.Gross, discount.Tax));

        var item = (await app.ItemOfAsync(admin, (await HalfAsync()).Id)).Item.Id;
        var gone = await app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(null, "Insolvent")));
        var lost = Assert.Single(Assert.Single(gone.Allocations).Taxes);
        Assert.Equal((19m, 119m, 19m), (lost.Percent, lost.Gross, lost.Tax));
    }

    [DatabaseFact]
    public async Task The_day_an_invoice_was_paid_is_that_of_the_last_payment_that_stands()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-20) });

        // the wrong day, taken back and booked again
        var wrong = await app.PayAsync(admin, invoice.Id, 238m, day: Today.AddDays(-1));
        await app.AgreeAsync(admin, invoice.Id);
        await app.PayAsync(admin, p => p.ReverseAsync(wrong.Id, new ReverseInput("Falscher Tag")));
        await app.AgreeAsync(admin, invoice.Id);
        Assert.Null((await app.BalanceAsync(admin, invoice.Id)).PaidDate);
        var right = await app.PayAsync(admin, invoice.Id, 238m, day: Today.AddDays(-5));
        await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal(Today.AddDays(-5), (await app.BalanceAsync(admin, invoice.Id)).PaidDate);

        // the money went back to the bank, and a credit settles the invoice today
        await app.PayAsync(admin, p => p.ReverseAsync(right.Id, new ReverseInput("Geplatzt")));
        var other = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, other.Id, 238m);
        await app.CancelAsync(admin, other.Id);
        var credit = Assert.Single((await app.AgreeAsync(admin, other.Id)).Family, i => i.Open < 0m).Id;
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        await app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, item)));
        await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal(Today, (await app.BalanceAsync(admin, invoice.Id)).PaidDate);

        // two parts, the later one taken back: the other one still stands
        var parts = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-20) });
        await app.PayAsync(admin, parts.Id, 100m, day: Today.AddDays(-9));
        var late = await app.PayAsync(admin, parts.Id, 138m, day: Today.AddDays(-2));
        await app.PayAsync(admin, p => p.ReverseAsync(late.Id, new ReverseInput("Falscher Tag")));
        Assert.Equal(Today.AddDays(-9), await ToldAsync(admin, parts.Id));
    }

    [DatabaseFact]
    public async Task Money_without_an_invoice_always_has_a_contact()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var input = new DocumentInput
        {
            Contact = new DocumentPartyDto { Name = "Laufkunde", Country = "DE" },
            BillingAddress = new DocumentAddressDto { Name = "Laufkunde", Street = "Kaistrasse 7", PostalCode = "22767", City = "Hamburg", Country = "DE" },
            Lines = [Line("Kabel", 1m, 100m)],
        };
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        await app.DispatchAsync();
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        Assert.Null(item.ContactAppId);
        Task<PaymentDto> PayAsync(decimal amount) => app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = amount, Allocations = [new AllocationInput(item.Id, 100m)] }));
        Assert.Equal("contact_required", await CodeAsync(() => PayAsync(150m)));
        Assert.Equal(0m, (await PayAsync(100m)).Unallocated);
        Assert.Equal((1, 1, 1), await app.CountsAsync(company));
    }

    [DatabaseFact]
    public async Task A_reversal_and_a_cancellation_at_the_same_moment_take_the_discount_back_once()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        for (var round = 0; round < 8; round++)
        {
            var invoice = await app.InvoiceForAsync(admin, contact, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
            var payment = await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m);
            var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
            await app.DispatchAsync();
            await app.CancelAsync(admin, invoice.Id);

            // nothing but a refusal the person can read
            await Task.WhenAll(
                CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch")))),
                app.AsAsync(TestActors.System(admin.CompanyId), sp => sp.GetRequiredService<ItemLedger>().FollowAsync(invoice.Id, CancellationToken.None)));
            var after = await app.AgreeAsync(admin, invoice.Id);
            Assert.Equal((0m, 0m, 0m), (after.Open, after.Item.Discount, after.Item.Paid));
            Assert.Equal(item, after.Item.Id);
        }
    }

    [DatabaseFact]
    public async Task A_refusal_names_an_invoice_only_to_whoever_may_read_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.InvoiceForAsync(admin, contact, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var settled = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, settled.Id, 238m);
        var (item, done) = ((await app.ItemOfAsync(admin, invoice.Id)).Item.Id, (await app.ItemOfAsync(admin, settled.Id)).Item.Id);

        using var blind = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Record, PaymentsModule.Manage));
        object Pay(Guid id, decimal amount, decimal discount = 0m, DateOnly? day = null) =>
            new PaymentInput { Date = day ?? Today, Amount = amount, Allocations = [new AllocationInput(id, amount, discount)] };
        foreach (var (address, body, code) in new (string, object, string)[]
                 {
                     ("payments", Pay(item, 999m), "exceeds_open"),
                     ("payments", Pay(done, 1m), "nothing_open"),
                     ("payments", Pay(item, 230m, 8m), "discount_too_high"),
                     ("payments", Pay(item, 100m, 4.76m), "discount_rest"),
                     ("payments", Pay(done, 1m, 1m), "nothing_open"),
                     ("payments/refund", new RefundInput { ItemId = item }, "no_credit"),
                     ($"open-items/{item}/write-off", new WriteOffInput(999m, "x"), "exceeds_open"),
                     ($"open-items/{done}/write-off", new WriteOffInput(1m, "x"), "nothing_open"),
                 })
        {
            using var response = await blind.PostJsonAsync(PaymentsApi + address, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
            foreach (var secret in new[] { invoice.Number!, settled.Number!, "238", "4,76" })
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }
        }

        // whoever may read invoices is told
        using (var open = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Record, Invoices)))
        {
            using var response = await open.PostJsonAsync(PaymentsApi + "payments", Pay(item, 999m));
            Assert.Contains(invoice.Number!, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // nor does the list of changes hand out the ids of the items
        using var member = app.ClientAs(TestActors.Person(company));
        Assert.DoesNotContain("payments.openItem", await member.GetStringAsync(new Uri("/api/apps/v1/changes?since=0", UriKind.Relative)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Whoever_writes_off_takes_it_back_over_the_api_too()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var receipt = await app.PayAsync(admin, invoice.Id, 38m);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        using var client = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Manage, Invoices));
        var gone = await client.PostJsonAsync<WriteOffInput, PaymentDto>($"{PaymentsApi}open-items/{item}/write-off", new WriteOffInput(200m, "Insolvent"));
        Assert.True((await client.GetJsonAsync<PaymentDto>($"{PaymentsApi}payments/{gone.Id}")).CanReverse);
        using (var back = await client.PostJsonAsync($"{PaymentsApi}payments/{gone.Id}/reverse", new ReverseInput("Doch bezahlt")))
        {
            Assert.Equal(HttpStatusCode.Created, back.StatusCode);
        }

        // a payment stays with those who record payments
        using var refused = await client.PostJsonAsync($"{PaymentsApi}payments/{receipt.Id}/reverse", new ReverseInput("x"));
        await refused.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(200m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task Whoever_records_payments_takes_one_back_over_the_api_without_another_right()
    {
        var company = await app.CompanyAsync();
        var contact = await app.CustomerAsync(TestActors.Admin(company));
        using var client = app.ClientAs(TestActors.Person(company, PaymentsModule.Record));
        Task<PaymentDto> RecordAsync() => client.PostJsonAsync<PaymentInput, PaymentDto>(PaymentsApi + "payments", new PaymentInput { Date = Today, Amount = 100m, ContactId = contact });
        static string Reverse(Guid id) => $"{PaymentsApi}payments/{id}/reverse";
        using (var back = await client.PostJsonAsync(Reverse((await RecordAsync()).Id), new ReverseInput("Falsch")))
        {
            Assert.Equal(HttpStatusCode.Created, back.StatusCode);
        }

        // who only reads does not, and does not learn which bookings there are
        using var reader = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, Invoices));
        foreach (var id in new[] { (await RecordAsync()).Id, Guid.NewGuid() })
        {
            using var refused = await reader.PostJsonAsync(Reverse(id), new ReverseInput("Falsch"));
            await refused.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [DatabaseFact]
    public async Task Money_that_is_given_back_is_no_day_of_payment()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceForAsync(admin, await app.CustomerAsync(admin), d => d with { DocumentDate = Today.AddDays(-20) }); // 2 x 100.00 = 238.00
        var wrong = await app.PayAsync(admin, invoice.Id, 238m, day: Today.AddDays(-5));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        var credit = Assert.Single((await app.AgreeAsync(admin, invoice.Id)).Family, i => i.Open < 0m).Id;
        await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit }));

        // the wrong day, corrected after the refund of today
        await app.PayAsync(admin, p => p.ReverseAsync(wrong.Id, new ReverseInput("Falscher Tag")));
        await app.AgreeAsync(admin, invoice.Id);
        await app.PayAsync(admin, invoice.Id, 238m, day: Today.AddDays(-15));
        await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal(Today.AddDays(-15), await ToldAsync(admin, invoice.Id));
        Assert.Equal(Today.AddDays(-15), (await app.BalanceAsync(admin, invoice.Id)).PaidDate);
    }

    [DatabaseFact]
    public async Task A_second_payment_is_booked_in_the_currency_of_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.InvoiceForAsync(admin, contact, d => d with { Currency = "CHF" });
        await app.DispatchAsync();
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        await app.PayAsync(admin, invoice.Id, item.Open);
        using var client = app.ClientAs(admin);
        Assert.Equal(("CHF", 100m), await BookAsync("?item=" + item.Id));

        // and of a customer with invoices in francs only, none of them ticked
        await app.InvoiceForAsync(admin, contact, d => d with { Currency = "CHF" });
        await app.DispatchAsync();
        Assert.Equal(("CHF", 100m), await BookAsync("?contact=" + contact));

        // both steps as a browser sends them: the second one with what the first one wrote into its form
        async Task<(string Currency, decimal Left)> BookAsync(string query)
        {
            var address = "/payments/Payments/New" + query;
            var fields = new Dictionary<string, string> { ["Contact"] = contact.ToString(), ["Amount"] = "100", ["Date"] = "2026-06-15", ["Key"] = Guid.CreateVersion7().ToString() };
            if (query.StartsWith("?item=", StringComparison.Ordinal))
            {
                fields["Item"] = query[6..];
            }

            using var check = await client.PostFormAsync(address, fields, "/payments/Payments/New?handler=Check");
            var page = await check.Content.ReadAsStringAsync();
            Assert.Contains("100,00\u00a0CHF", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
            var form = page[page.IndexOf("id=\"payment-book\"", StringComparison.Ordinal)..];
            fields = Regex.Matches(form[..form.IndexOf("</form>", StringComparison.Ordinal)], "<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")
                .ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
            using var booked = await client.PostFormAsync(address, fields, "/payments/Payments/New");
            Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
            var payment = (await app.PayAsync(admin, p => p.GetAsync(Guid.Parse(fields["Key"]))))!;
            return (payment.Currency, payment.Unallocated);
        }
    }

    [DatabaseFact]
    public async Task A_ticked_invoice_says_the_currency_whatever_the_customer_has_most_of_by_now()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var ticked = await app.InvoiceForAsync(admin, contact, null);
        await app.DispatchAsync();
        var item = (await app.ItemOfAsync(admin, ticked.Id)).Item.Id;

        // the page showed the invoice in euros; two in francs come before the next step
        for (var i = 0; i < 2; i++)
        {
            await app.InvoiceForAsync(admin, contact, d => d with { Currency = "CHF" });
        }

        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        var fields = new Dictionary<string, string> { ["Contact"] = contact.ToString(), ["Amount"] = "238", ["Date"] = "2026-06-15", ["Key"] = Guid.CreateVersion7().ToString(), ["Items"] = item.ToString() };
        using var check = await client.PostFormAsync("/payments/Payments/New?contact=" + contact, fields, "/payments/Payments/New?handler=Check");
        var page = WebUtility.HtmlDecode(await check.Content.ReadAsStringAsync());
        Assert.Contains("id=\"payment-book\"", page, StringComparison.Ordinal);
        Assert.Contains("name=\"Currency\" value=\"EUR\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_second_payment_for_a_settled_invoice_stays_with_its_customer()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        using var client = app.ClientAs(admin);
        var address = "/payments/Payments/New?item=" + item; // opened from a list that still showed it
        await app.PayAsync(admin, invoice.Id, 238m);
        var page = await client.AssertPageAsync(address);
        Assert.Matches($"name=\"Contact\" value=\"{invoice.ContactId}\"", page);
        Assert.Contains($"Von {invoice.Number} ist nichts offen.", page, StringComparison.Ordinal);

        var fields = new Dictionary<string, string> { ["Item"] = item.ToString(), ["Contact"] = invoice.ContactId!.Value.ToString(), ["Amount"] = "238", ["Date"] = "2026-06-15", ["Key"] = Guid.CreateVersion7().ToString() };
        using (var check = await client.PostFormAsync(address, fields, "/payments/Payments/New?handler=Check"))
        {
            Assert.Contains("id=\"payment-book\"", await check.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using var booked = await client.PostFormAsync(address, fields, "/payments/Payments/New");
        Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
        var payment = await app.PayAsync(admin, p => p.GetAsync(Guid.Parse(fields["Key"])));
        Assert.Equal((238m, invoice.ContactId), (payment!.Unallocated, payment.ContactAppId));
    }

    [DatabaseFact]
    public async Task A_rest_in_the_rarer_currency_finds_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        await app.InvoiceForAsync(admin, contact, null);
        await app.InvoiceForAsync(admin, contact, null);
        Func<DocumentInput, DocumentInput> francs = d => d with { Currency = "CHF" };
        var first = await app.InvoiceForAsync(admin, contact, francs, Line("Kabel", 1m, 100m));
        await app.DispatchAsync();
        var item = (await app.ItemOfAsync(admin, first.Id)).Item;
        var payment = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = item.Open + 50m, Allocations = [new AllocationInput(item.Id, item.Open)] }));
        Assert.Equal(("CHF", 50m), (payment.Currency, payment.Unallocated));
        var second = await app.InvoiceForAsync(admin, contact, francs, Line("Kabel", 1m, 100m));
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        Assert.Contains(second.Number!, await client.AssertPageAsync("/payments/Payments/Allocate?id=" + payment.Id), StringComparison.Ordinal);

        // a credit in it as well
        await app.CancelAsync(admin, first.Id);
        var credit = Assert.Single((await app.AgreeAsync(admin, first.Id)).Family, i => i.Open < 0m).Id;
        Assert.Contains(second.Number!, await client.AssertPageAsync("/payments/Payments/Offset?credit=" + credit), StringComparison.Ordinal);
    }

    /// <summary>The day of the last payment as the invoice was told it last.</summary>
    private async Task<DateOnly?> ToldAsync(BizActor admin, Guid invoice) => await app.AsAsync(admin, async sp =>
        (await sp.GetRequiredService<MatBiz.Payments.Data.PaymentsDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == admin.CompanyId && m.Type == PaymentsEvents.ItemChanged).OrderByDescending(m => m.Id).Select(m => m.Payload).ToListAsync())
        .Select(p => JsonSerializer.Deserialize<OpenItemEvent>(p, PageKit.Json)!).First(e => e.DocumentAppId == invoice).PaidDate);
}
