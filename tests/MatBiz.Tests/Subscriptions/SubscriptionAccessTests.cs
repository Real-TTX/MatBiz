using System.Net;
using System.Text.Json;
using MatBill.Domain.Billing;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Modules;
using MatBiz.Subscriptions;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Subscriptions;

/// <summary>Who may do what with subscriptions, the module switched off, the API and the pages (E-04).</summary>
[Collection(SubscriptionsCollection.Name)]
public sealed class SubscriptionAccessTests(SubscriptionsFactory app)
{
    private const string Api = SubscriptionsFactory.SubscriptionsApi;

    [DatabaseFact]
    public async Task Switched_off_nothing_runs_and_back_on_the_next_date_is_one_from_today()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        var jobs = app.Services.GetRequiredService<ModuleJobs>();
        using var client = app.ClientAs(admin);
        await app.SwitchOffAsync(admin, ModuleIds.Subscriptions);

        // three dates go by
        app.GoTo(new DateOnly(2026, 9, 20));
        await jobs.RunDueAsync();
        Assert.Single(await app.InvoicesAsync(admin));
        using (var list = await client.GetAsync(new Uri(Api, UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.NotFound, "module_off"), (list.StatusCode, (await DocumentsKit.ProblemAsync(list)).GetProperty("code").GetString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/subscriptions", UriKind.Relative))).StatusCode);

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Subscriptions, withRequirements: true));
        var back = await app.StoredAsync(admin, made.Id);
        Assert.Equal((SubscriptionStatus.Active, new DateOnly(2026, 10, 15), 1), (back.Status, back.NextRunDate, back.CreatedCount));

        // and the job of the module does its work again
        app.GoTo(new DateOnly(2026, 10, 15));
        await jobs.RunDueAsync();
        Assert.Equal(2, (await app.InvoicesAsync(admin)).Count);
    }

    [DatabaseFact]
    public async Task Reading_is_not_writing_and_nobody_automates_what_they_may_not_do()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        var contact = made.ContactId;

        var reader = TestActors.Person(company, SubscriptionsModule.Read);
        var seen = await app.StoredAsync(reader, made.Id);
        Assert.Equal(("Wartung", null), (seen.Name, seen.ContactName));
        Assert.Equal("forbidden", await CodeAsync(() => app.SubsAsync(reader, s => s.PauseAsync(made.Id))));
        Assert.Equal("forbidden", await CodeAsync(() => app.RunnerAsync(reader, r => r.RunAsync(made.Id))));

        // whoever writes invoices but does not issue them has subscriptions that leave drafts
        string[] writes = [SubscriptionsModule.Read, SubscriptionsModule.Write, SubscriptionsModule.Run, "invoicing.read", "invoicing.write", "contacts.read"];
        var writer = TestActors.Person(company, writes);
        Assert.Equal("forbidden", await CodeAsync(() => app.StartedAsync(writer, contact: contact)));
        var drafts = await app.StartedAsync(writer, s => s with { AutoIssue = null }, contact);
        Assert.False(drafts.AutoIssue);
        Assert.Null((await app.RunnerAsync(writer, r => r.RunAsync(drafts.Id))).Error);

        // running one that issues is issuing; it is refused and no failure of the subscription
        Assert.Equal("forbidden", await CodeAsync(() => app.RunnerAsync(writer, r => r.RunAsync(made.Id))));
        Assert.Null((await app.StoredAsync(admin, made.Id)).LastError);
        Assert.Empty(await app.RunsAsync(admin, made.Id));

        // another company does not see it
        var other = TestActors.Admin(await app.SubscriptionCompanyAsync());
        Assert.Null(await app.SubsAsync(other, s => s.GetAsync(made.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.RunnerAsync(other, r => r.RunAsync(made.Id))));
    }

    [DatabaseFact]
    public async Task The_api_makes_runs_and_ends_a_subscription()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var id = Guid.CreateVersion7();
        var body = new
        {
            id, name = "Hosting", contactId = await app.CustomerAsync(admin), interval = "Yearly", startDate = "2026-06-15", minimumTermMonths = 12, autoIssue = true,
            lines = new[] { new { kind = "Item", name = "Hosting", quantity = 1, unitPrice = 1200, unit = "Jahr", rateClass = "standard" } },
        };
        var made = await client.PostJsonAsync<object, JsonElement>(Api, body);
        Assert.Equal((id, "Paused", 1200m), (made.GetProperty("id").GetGuid(), made.GetProperty("status").GetString(), made.GetProperty("netAmount").GetDecimal()));
        var started = await client.PostJsonAsync<object, JsonElement>($"{Api}/{id}/resume", new { });
        Assert.Equal(100m, started.GetProperty("monthlyAmount").GetDecimal());
        Assert.Equal("2027-06-15", (await client.GetJsonAsync<JsonElement>($"{Api}/{id}/upcoming?count=2"))[1].GetString());

        var run = await client.PostJsonAsync<object, JsonElement>($"{Api}/{id}/run", new { date = "2026-06-15" });
        var twice = await client.PostJsonAsync<object, JsonElement>($"{Api}/{id}/run", new { date = "2026-06-15" });
        Assert.Equal((run.GetProperty("documentId").GetGuid(), true), (twice.GetProperty("documentId").GetGuid(), twice.GetProperty("existing").GetBoolean()));
        Assert.Equal(1, (await client.GetJsonAsync<JsonElement>($"{Api}/{id}/runs")).GetArrayLength());
        Assert.Equal(1, (await client.GetJsonAsync<JsonElement>($"{Api}?status=active")).GetProperty("matching").GetInt32());

        using (var stale = await client.PostJsonAsync($"{Api}/{id}/pause", new { revision = 1 }))
        {
            Assert.Equal((HttpStatusCode.Conflict, "Active"), (stale.StatusCode, (await DocumentsKit.ProblemAsync(stale)).GetProperty("current").GetProperty("status").GetString()));
        }

        Assert.Equal("2027-06-14", (await client.PostJsonAsync<object, JsonElement>($"{Api}/{id}/cancel", new { cancelledOn = "2026-06-15" })).GetProperty("endDate").GetString());
        Assert.Equal("Ended", (await client.PostJsonAsync<object, JsonElement>($"{Api}/{id}/end", new { })).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"{Api}/{Guid.NewGuid()}", UriKind.Relative))).StatusCode);
        using var unknown = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{Guid.NewGuid()}", body);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [DatabaseFact]
    public async Task The_pages_make_a_subscription_with_its_lines_and_run_it()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        Assert.Contains("Noch kein Abo", await client.AssertPageAsync("/subscriptions", "Abos"), StringComparison.Ordinal);

        // the head without a customer is refused at its field; with one the first line follows, and the same form sent twice makes one
        const string edit = "/subscriptions/Edit";
        var key = Guid.CreateVersion7();
        var head = new Dictionary<string, string>
        {
            ["Form.Key"] = key.ToString(), ["Form.Interval"] = "Monthly", ["Form.StartDate"] = "2026-06-15", ["Form.StatePeriod"] = "true", ["Form.AutoIssue"] = "true", ["Form.Title"] = "Wartung",
        };
        using (var refused = await client.PostFormAsync(edit, head))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("hl einen Kunden", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        head["Form.ContactId"] = contact.ToString();
        foreach (var _ in Enumerable.Range(0, 2))
        {
            using var saved = await client.PostFormAsync(edit, head);
            Assert.Equal((HttpStatusCode.Redirect, $"/subscriptions/Line?id={key}&new=item"), (saved.StatusCode, saved.Headers.Location?.ToString()));
        }

        Assert.Equal(1, (await app.SubsAsync(admin, s => s.ListAsync(Contracts.Lists.ListRequest.Default))).Total);

        // two lines on their own page, "Speichern und naechste" opens an empty one
        var revision = (await app.StoredAsync(admin, key)).Revision;
        var line = new Dictionary<string, string>
        {
            ["Id"] = key.ToString(), ["new"] = "item", ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Line.Kind"] = "Item",
            ["Line.Drawn"] = "ItemId,Name,Description,Quantity,Unit,UnitPrice,DiscountPercent,RateClass,TaxCase", ["Line.Name"] = "Wartung", ["Line.Quantity"] = "1", ["Line.UnitPrice"] = "100", ["Line.RateClass"] = "standard",
        };
        var linePage = $"/subscriptions/Line?id={key}&new=item";
        await client.AssertPageAsync(linePage);
        using (var next = await client.PostFormAsync(linePage, line, linePage + "&handler=Save&next=true"))
        {
            Assert.Equal((HttpStatusCode.Redirect, linePage), (next.StatusCode, next.Headers.Location?.ToString()));
        }

        // an old page of a line is a conflict and overwrites nothing
        using (var old = await client.PostFormAsync(linePage, line, linePage + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.OK, old.StatusCode);
        }

        var stored = await app.StoredAsync(admin, key);
        Assert.Equal(("Wartung", 100m), (Assert.Single(stored.Lines).Name, stored.NetAmount));
        var page = await client.AssertPageAsync($"{edit}?id={key}");
        Assert.DoesNotMatch("<td[^>]*>\\s*<input(?![^>]*hidden)", page);
        Assert.Contains("119,00", page, StringComparison.Ordinal);

        // the discount of the whole invoice stands beside the totals
        head["Id"] = key.ToString();
        head["Form.Revision"] = stored.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (head["Input.DiscountKind"], head["Input.Discount"]) = ("percent", "10");
        using (var again = await client.PostFormAsync($"{edit}?id={key}", head))
        {
            Assert.Equal((HttpStatusCode.Redirect, $"/subscriptions/Details?id={key}"), (again.StatusCode, again.Headers.Location?.ToString()));
        }

        Assert.Equal((90m, 1), ((await app.StoredAsync(admin, key)).NetAmount, (await app.StoredAsync(admin, key)).Lines.Count));

        // started and run; the run stands in its tab with its invoice
        var details = $"/subscriptions/Details?id={key}";
        Assert.Contains("Abo starten", await client.AssertPageAsync(details), StringComparison.Ordinal);
        await PostAsync("Resume");
        await PostAsync("Run", ("Date", "2026-06-15"));
        var invoice = Assert.Single(await app.InvoicesAsync(admin));
        var runs = await client.AssertPageAsync(details + "&tab=runs");
        Assert.Contains(invoice.Number!, runs, StringComparison.Ordinal);
        Assert.Contains($"/Open/{InvoicingDocuments.Invoice}/{invoice.Id}", runs, StringComparison.Ordinal);
        using (var opened = await client.GetAsync(new Uri($"/Open/{InvoicingDocuments.Invoice}/{invoice.Id}", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.Redirect, $"/invoicing/Invoices/Details?id={invoice.Id}"), (opened.StatusCode, opened.Headers.Location?.ToString()));
        }

        Assert.Contains("15.07.2026", await client.AssertPageAsync(details), StringComparison.Ordinal);
        await client.AssertPageAsync(details + "&tab=contract");
        Assert.Contains("endet am", await client.AssertPageAsync($"/subscriptions/Cancel?id={key}"), StringComparison.Ordinal);
        Assert.Contains("Wartung", await client.AssertPageAsync($"/subscriptions/Contact?id={contact}"), StringComparison.Ordinal);
        Assert.Contains("90,00", await client.AssertPageAsync("/subscriptions"), StringComparison.Ordinal); // net per month

        // the invoice offers to go on as a subscription; the form has what the invoice has
        Assert.Contains($"{edit}?from={invoice.Id}", await client.AssertPageAsync($"/invoicing/Invoices/Details?id={invoice.Id}"), StringComparison.Ordinal);
        Assert.Contains(invoice.Number!, await client.AssertPageAsync($"{edit}?from={invoice.Id}"), StringComparison.Ordinal);
        head.Remove("Id");
        head.Remove("Form.Revision");
        head.Remove("Input.DiscountKind");
        (head["Form.Key"], head["Form.StartDate"], head["From"]) = (Guid.CreateVersion7().ToString(), "2026-07-15", invoice.Id.ToString());
        using (var from = await client.PostFormAsync($"{edit}?from={invoice.Id}", head))
        {
            Assert.Equal($"/subscriptions/Details?id={head["Form.Key"]}", from.Headers.Location?.ToString());
        }

        Assert.Equal(90m, (await app.StoredAsync(admin, Guid.Parse(head["Form.Key"]))).NetAmount);

        async Task PostAsync(string handler, params (string Key, string Value)[] more)
        {
            var fields = new Dictionary<string, string> { ["Id"] = key.ToString() };
            foreach (var (name, value) in more)
            {
                fields[name] = value;
            }

            using var response = await client.PostFormAsync(details, fields, details + "&handler=" + handler);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }
}
