using System.Globalization;
using System.Net;
using MatBill.Domain.Billing;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Subscriptions;

/// <summary>What the review of E-04 found in the pages: the form of a new one sent again, prices, tax, a customer that is gone, the day of a notice.</summary>
[Collection(SubscriptionsCollection.Name)]
public sealed class SubscriptionPagesTests(SubscriptionsFactory app)
{
    private const string Edit = "/subscriptions/Edit";

    [DatabaseFact]
    public async Task A_new_subscription_has_the_prices_of_new_invoices_and_the_pages_name_them()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var net = await MakeAsync(client, await app.CustomerAsync(admin));
        Assert.Contains("Einzelpreis (netto)", await client.AssertPageAsync($"/subscriptions/Line?id={net}&new=item"), StringComparison.Ordinal);

        await app.SetAsync(company, ("invoicing.priceMode", "Gross"));
        var gross = await MakeAsync(client, await app.CustomerAsync(admin));
        Assert.Contains("Einzelpreis (brutto)", await client.AssertPageAsync($"/subscriptions/Line?id={gross}&new=item"), StringComparison.Ordinal);
        await AddLineAsync(client, gross, "119");
        var stored = await app.StoredAsync(admin, gross);
        Assert.Equal((PriceMode.Gross, 119m, 100m), (stored.PriceMode, stored.GrossAmount, stored.NetAmount));
        foreach (var page in new[] { $"{Edit}?id={gross}", $"/subscriptions/Details?id={gross}" })
        {
            Assert.Contains("Einzelpreis (brutto)", await client.AssertPageAsync(page), StringComparison.Ordinal);
        }

        // on the phone the table has no heads: the facts say it, as those of an invoice do
        Assert.Contains("data-fact=\"prices\">Brutto<", await client.AssertPageAsync($"/subscriptions/Details?id={gross}"), StringComparison.Ordinal);

        // what is there stays as it is
        Assert.Equal(PriceMode.Net, (await app.StoredAsync(admin, net)).PriceMode);
    }

    [DatabaseFact]
    public async Task Tax_case_and_reason_stand_in_the_form()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);

        // the customer needs the reason: the form asks for it, and the start leads there
        var id = await MakeAsync(client, await app.CustomerAsync(admin, c => c with { TaxCase = "exempt" }));
        await AddLineAsync(client, id, "100");
        const string missing = "Gib den Grund der Steuerbefreiung an.";
        Assert.Contains(missing, await client.AssertPageAsync($"{Edit}?id={id}"), StringComparison.Ordinal);
        var details = $"/subscriptions/Details?id={id}";
        using (var refused = await client.PostFormAsync(details, new Dictionary<string, string> { ["Id"] = id.ToString() }, details + "&handler=Resume"))
        {
            Assert.Equal($"{Edit}?id={id}", refused.Headers.Location?.ToString());
        }

        var form = await HeadAsync(admin, id);
        form["Form.ExemptionReason"] = "Unterricht";
        await SaveAsync(client, id, form);
        Assert.Equal((null, "Unterricht"), await TaxAsync(admin, id));
        Assert.DoesNotContain(missing, await client.AssertPageAsync($"{Edit}?id={id}"), StringComparison.Ordinal);

        // a case of its own, and back to the one of the customer
        form = await HeadAsync(admin, id);
        (form["Form.TaxCase"], form["Form.ExemptionReason"]) = ("taxable", string.Empty);
        await SaveAsync(client, id, form);
        Assert.Equal(("taxable", null), await TaxAsync(admin, id));
        form = await HeadAsync(admin, id);
        form["Form.TaxCase"] = string.Empty;
        await SaveAsync(client, id, form);
        Assert.Equal((null, null), await TaxAsync(admin, id));
    }

    [DatabaseFact]
    public async Task A_line_without_a_reason_stops_the_save_but_not_the_way_to_the_line()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var made = await app.StartedAsync(admin);
        var line = made.Lines[0].Id;
        await app.SubsAsync(admin, s => s.ChangeLineAsync(made.Id, null, new LineChange(LineChangeKind.Change, line, Line("Kurs", 1m, 100m) with { TaxCase = "exempt" })));

        // "Speichern" asks for the reason at its field
        var form = await HeadAsync(admin, made.Id);
        Assert.Contains(MissingReason, ErrorAt(await PostAsync(null), "Form_ExemptionReason"), StringComparison.Ordinal);

        // the line opens, moves and gets another one beside it
        foreach (var handler in new[] { "OpenLine&line=" + line, "AddLine&kind=item" })
        {
            form = await HeadAsync(admin, made.Id);
            using var way = await client.PostFormAsync($"{Edit}?id={made.Id}", form, $"{Edit}?id={made.Id}&handler={handler}");
            Assert.StartsWith("/subscriptions/Line?id=" + made.Id, way.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        // the case of the head has its field on this page: there it is asked for on every way
        form = await HeadAsync(admin, made.Id);
        form["Form.TaxCase"] = "exempt";
        Assert.Contains(MissingReason, ErrorAt(await PostAsync("OpenLine&line=" + line), "Form_ExemptionReason"), StringComparison.Ordinal);

        async Task<string> PostAsync(string? handler)
        {
            using var response = await client.PostFormAsync($"{Edit}?id={made.Id}", form, handler is null ? null : $"{Edit}?id={made.Id}&handler={handler}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }
    }

    [DatabaseFact]
    public async Task A_refused_save_says_nothing_about_what_was_just_put_right()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var exempt = await app.StartedAsync(admin, s => s with { Start = false }, await app.CustomerAsync(admin, c => c with { TaxCase = "exempt" }));
        var other = (await app.CustomerAsync(admin)).ToString();

        // the reason is typed, or not needed any more, and only the end is wrong
        foreach (var (field, value) in new[] { ("Form.ExemptionReason", "Unterricht"), ("Form.TaxCase", "taxable"), ("Form.ContactId", other) })
        {
            var drawn = await RefusedAsync(exempt.Id, field, value);
            Assert.DoesNotContain(MissingReason, drawn, StringComparison.Ordinal);
        }

        // left empty it is still asked for
        Assert.Contains(MissingReason, ErrorAt(await RefusedAsync(exempt.Id, "Form.Name", "Kurs"), "Form_ExemptionReason"), StringComparison.Ordinal);

        // the customer is gone and another one is chosen
        var gone = await app.StartedAsync(admin);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(gone.ContactId));
        Assert.Equal(string.Empty, ErrorAt(await RefusedAsync(gone.Id, "Form.ContactId", other), "Form_ContactId"));

        async Task<string> RefusedAsync(Guid id, string field, string value)
        {
            var form = await HeadAsync(admin, id);
            (form["Form.EndDate"], form[field]) = ("2020-01-01", value);
            using var response = await client.PostFormAsync($"{Edit}?id={id}", form);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.NotEqual(string.Empty, ErrorAt(page, "Form_EndDate"));
            return page;
        }
    }

    private const string MissingReason = "Gib den Grund der Steuerbefreiung an.";

    /// <summary>What stands in the line of the error below a field.</summary>
    private static string ErrorAt(string page, string field) =>
        System.Text.RegularExpressions.Regex.Match(page, "id=\"" + field + "-error\"[^>]*>([^<]*)<").Groups[1].Value.Trim();

    [DatabaseFact]
    public async Task The_form_opens_without_its_customer_so_another_one_can_be_chosen()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var made = await app.StartedAsync(admin);
        Assert.Equal(ContactRemoval.Deleted, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(made.ContactId)));

        var page = await client.AssertPageAsync($"{Edit}?id={made.Id}");
        Assert.Contains("Form.ContactId", page, StringComparison.Ordinal);
        Assert.Contains("id=\"Form_ContactId-error\"", page, StringComparison.Ordinal);

        // sent with the same customer it is drawn again; with another one it is saved, and the lines are still there
        var form = await HeadAsync(admin, made.Id);
        using (var refused = await client.PostFormAsync($"{Edit}?id={made.Id}", form))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        }

        form["Form.ContactId"] = (await app.CustomerAsync(admin)).ToString();
        await SaveAsync(client, made.Id, form);
        Assert.Single((await app.StoredAsync(admin, made.Id)).Lines);
        Assert.Equal(1, await app.PassAsync(company));
    }

    [DatabaseFact]
    public async Task The_first_date_after_an_invoice_follows_the_interval_until_somebody_types_one()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin);
        var from = $"{Edit}?from={invoice.Id}";
        var page = await client.AssertPageAsync(from);
        Assert.Contains("name=\"Form.Proposed\" value=\"2026-07-15\"", page, StringComparison.Ordinal);
        Assert.Contains("Yearly=2027-06-15", page, StringComparison.Ordinal);
        Assert.Equal(Day(6, 15, 2027), await StartOfAsync("2026-07-15"));
        Assert.Equal(Day(8, 1), await StartOfAsync("2026-08-01"));

        async Task<DateOnly> StartOfAsync(string start)
        {
            var key = Guid.CreateVersion7();
            var form = Head(key, invoice.ContactId!.Value);
            (form["From"], form["Form.Interval"], form["Form.StartDate"], form["Form.Proposed"]) = (invoice.Id.ToString(), "Yearly", start, "2026-07-15");
            using var saved = await client.PostFormAsync(from, form);
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            return (await app.StoredAsync(admin, key)).StartDate;
        }
    }

    [DatabaseFact]
    public async Task The_form_of_a_new_one_sent_again_with_something_else_is_saved_or_says_that_it_is_not()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin);
        var key = Guid.CreateVersion7();
        var form = Head(key, invoice.ContactId!.Value);
        form["From"] = invoice.Id.ToString();
        await SendAsync();
        var first = await app.StoredAsync(admin, key);

        // the same once more changes nothing
        await SendAsync();
        Assert.Equal(first.Revision, (await app.StoredAsync(admin, key)).Revision);

        // something else, while nobody changed it: it is saved
        form["Form.Interval"] = "Yearly";
        await SendAsync();
        var yearly = await app.StoredAsync(admin, key);
        Assert.Equal((RecurrenceInterval.Yearly, 1), (yearly.Interval, yearly.Lines.Count));

        // it was changed since: nothing is overwritten, and nothing is said to be saved
        form["Form.Interval"] = "Weekly";
        await SendAsync();
        Assert.Equal((RecurrenceInterval.Yearly, yearly.Revision), ((await app.StoredAsync(admin, key)).Interval, (await app.StoredAsync(admin, key)).Revision));
        var page = await client.AssertPageAsync($"/subscriptions/Details?id={key}");
        Assert.Contains("Dieses Abo gibt es schon", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Gespeichert.", page, StringComparison.Ordinal);

        async Task SendAsync()
        {
            using var saved = await client.PostFormAsync($"{Edit}?from={invoice.Id}", form);
            Assert.Equal($"/subscriptions/Details?id={key}", saved.Headers.Location?.ToString());
        }
    }

    [DatabaseFact]
    public async Task The_page_says_from_where_a_changed_series_goes_on()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var made = await app.StartedAsync(admin, s => s with { NoticeDays = 35 });
        Assert.DoesNotContain("data-invoiced-to", await client.AssertPageAsync($"{Edit}?id={made.Id}"), StringComparison.Ordinal);
        await app.PassAsync(company);
        Assert.Contains("Bis 14.07.2026 ist berechnet, nach einer \u00c4nderung geht es am Tag danach weiter.", await client.AssertPageAsync($"{Edit}?id={made.Id}"), StringComparison.Ordinal);
        Assert.Contains("Beim Kunden gilt: Steuerpflichtig.", await client.AssertPageAsync($"{Edit}?id={made.Id}"), StringComparison.Ordinal);

        // a notice of today ends on 20 July, within the period from 15 July: the page of the notice says what becomes of its invoice
        Assert.Contains("data-cancel-shortened", await client.AssertPageAsync($"/subscriptions/Cancel?id={made.Id}"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_day_in_the_field_of_a_notice_counts()
    {
        var company = await app.SubscriptionCompanyAsync(Day(1, 1));
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var made = await app.StartedAsync(admin, s => s with { Interval = RecurrenceInterval.Yearly, MinimumTermMonths = 12, RenewalMonths = 12, NoticeDays = 90 });
        app.GoTo(Day(10, 5));
        await app.PassAsync(company);
        var cancel = $"/subscriptions/Cancel?id={made.Id}";
        Assert.Contains("data-cancel-end=\"2027-12-31\"", await client.AssertPageAsync(cancel), StringComparison.Ordinal);

        // the day was changed and the end not worked out: another end than the page showed is shown first
        var drawn = await PostAsync("2026-09-28", "2027-12-31");
        Assert.Contains("data-cancel-end=\"2026-12-31\"", drawn, StringComparison.Ordinal);
        Assert.Contains("anderes Ende", drawn, StringComparison.Ordinal);
        Assert.Null((await app.StoredAsync(admin, made.Id)).CancelledOn);
        Assert.Contains("data-cancel-end=\"2026-12-31\"", await PostAsync("2026-09-28", "2027-12-31", "Check"), StringComparison.Ordinal);

        // no day, and one to come: said at the field, and there is no button to cancel with
        foreach (var wrong in new[] { string.Empty, "2026-10-06" })
        {
            var refused = await PostAsync(wrong, "2027-12-31");
            Assert.Contains("id=\"On-error\"", refused, StringComparison.Ordinal);
            Assert.DoesNotContain("data-cancel-do", refused, StringComparison.Ordinal);
        }

        using var done = await client.PostFormAsync(cancel, Fields("2026-09-28", "2026-12-31"));
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        var stored = await app.StoredAsync(admin, made.Id);
        Assert.Equal((Day(9, 28), Day(12, 31)), (stored.CancelledOn, stored.EndDate));

        async Task<string> PostAsync(string on, string shown, string? handler = null)
        {
            using var response = await client.PostFormAsync(cancel, Fields(on, shown), handler is null ? null : cancel + "&handler=" + handler);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        Dictionary<string, string> Fields(string on, string shown) => new() { ["Id"] = made.Id.ToString(), ["On"] = on, ["Shown"] = shown };
    }

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    private static Dictionary<string, string> Head(Guid key, Guid contact) => new()
    {
        ["Form.Key"] = key.ToString(), ["Form.ContactId"] = contact.ToString(), ["Form.Interval"] = "Monthly", ["Form.StartDate"] = "2026-07-15", ["Form.StatePeriod"] = "true",
        ["Form.AutoIssue"] = "true",
    };

    /// <summary>The head of a stored one as its page sends it.</summary>
    private async Task<Dictionary<string, string>> HeadAsync(Kernel.Hosting.BizActor actor, Guid id)
    {
        var s = await app.StoredAsync(actor, id);
        var form = Head(Guid.Empty, s.ContactId);
        (form["Id"], form["Form.Revision"], form["Form.Name"]) = (id.ToString(), s.Revision.ToString(CultureInfo.InvariantCulture), s.Name);
        (form["Form.StartDate"], form["Form.TaxCase"], form["Form.ExemptionReason"]) = (s.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.TaxCase ?? string.Empty, s.ExemptionReason ?? string.Empty);
        return form;
    }

    private async Task<(string?, string?)> TaxAsync(Kernel.Hosting.BizActor actor, Guid id)
    {
        var s = await app.StoredAsync(actor, id);
        return (s.TaxCase, s.ExemptionReason);
    }

    private static async Task SaveAsync(HttpClient client, Guid id, Dictionary<string, string> form)
    {
        using var saved = await client.PostFormAsync($"{Edit}?id={id}", form);
        Assert.Equal((HttpStatusCode.Redirect, $"/subscriptions/Details?id={id}"), (saved.StatusCode, saved.Headers.Location?.ToString()));
    }

    /// <summary>A new one without lines, made on its page.</summary>
    private static async Task<Guid> MakeAsync(HttpClient client, Guid contact)
    {
        var key = Guid.CreateVersion7();
        using var made = await client.PostFormAsync(Edit, Head(key, contact));
        Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
        return key;
    }

    private async Task AddLineAsync(HttpClient client, Guid id, string price)
    {
        var page = $"/subscriptions/Line?id={id}&new=item";
        var html = await client.AssertPageAsync(page);
        var revision = System.Text.RegularExpressions.Regex.Match(html, "name=\"Revision\" value=\"(\\d+)\"").Groups[1].Value;
        using var saved = await client.PostFormAsync(page, new Dictionary<string, string>
        {
            ["Id"] = id.ToString(), ["new"] = "item", ["Revision"] = revision, ["Line.Kind"] = "Item", ["Line.Drawn"] = "ItemId,Name,Description,Quantity,Unit,UnitPrice,DiscountPercent,RateClass,TaxCase",
            ["Line.Name"] = "Wartung", ["Line.Quantity"] = "1", ["Line.UnitPrice"] = price, ["Line.RateClass"] = "standard",
        }, page + "&handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
    }
}
