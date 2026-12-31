using System.Net;
using System.Text;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Tests.Client;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Accounting.AccountingFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Accounting;

/// <summary>The API and the pages of the books: every right of its own, another company, the module off, and nobody who learns an amount by another way.</summary>
[Collection(AccountingCollection.Name)]
public sealed class AccountingApiTests(AccountingFactory app)
{
    private const string Span = "?from=2026-01-01&to=2026-12-31";

    private static readonly string[] Pages =
    [
        "/accounting/Journal", "/accounting/Accounts", "/accounting/Accounts/Edit", "/accounting/Rules", "/accounting/Unposted", "/accounting/Periods", "/accounting/Reports", "/accounting/Reports?report=vat",
        "/accounting/Reports?report=result", "/accounting/Reports?report=ledger&account=10000", "/accounting/Setup", "/accounting/DraftEdit",
    ];

    [DatabaseFact]
    public async Task Every_endpoint_asks_for_its_right()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~7~~", null);
        await app.SellAsync(admin, 100m);
        await app.SellAsync(admin, 100m, rate: "reduced");
        await app.DispatchAsync();
        var entry = Assert.Single(await app.EntriesAsync(admin));
        var item = Assert.Single(await app.OpenAsync(admin));
        var account = (await app.AccountsAsync(admin, a => a.ByNumberAsync("8400")))!;
        var rule = (await app.RulesAsync(admin, r => r.ListAsync()))[0];
        string[] reads =
        [
            "books", "accounts", $"accounts/{account.Id}", "rules", "rules/" + rule.Key, "entries", $"entries/{entry.Id}", "unposted", $"unposted/{item.Id}", "periods?year=2026", "reports/balances" + Span,
            $"reports/ledger{Span}&account={account.Id}", "reports/vat" + Span, "reports/result" + Span,
        ];
        (string Address, object Body, string Right)[] writes =
        [
            ("entries", Rent(1m), AccountingRights.Book), ($"entries/{entry.Id}/reverse", new { }, AccountingRights.Book), ("unposted/retry", new { }, AccountingRights.Book), ($"unposted/{item.Id}/retry", new { }, AccountingRights.Book),
            ($"unposted/{item.Id}/dismiss", new DismissInput("x"), AccountingRights.Book), ($"unposted/{item.Id}/reopen", new { }, AccountingRights.Book),
            ("accounts", new LedgerAccountInput { Number = "4999", Name = "x", Type = LedgerAccountType.Expense }, AccountingRights.Manage), ("periods/2026/5/close", new { }, AccountingRights.Close),
        ];
        var company = admin.CompanyId!.Value;
        using (var nobody = app.ClientAs(TestActors.Person(company, "invoicing.read", "payments.read", "tax.read", "reports.read")))
        {
            foreach (var address in reads)
            {
                using var response = await nobody.GetAsync(new Uri(AccountingApi + address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            foreach (var page in Pages)
            {
                using var response = await nobody.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal((page, HttpStatusCode.Forbidden), (page, response.StatusCode));
            }
        }

        // whoever has every right but the one is refused, and nothing happened
        var before = await app.EntriesAsync(admin);
        foreach (var (address, body, right) in writes)
        {
            using var client = app.ClientAs(TestActors.Person(company, [.. AccountingRightsAll().Where(r => r != right)]));
            using var response = await client.PostJsonAsync(AccountingApi + address, body);
            await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        Assert.Equal(before.Count, (await app.EntriesAsync(admin)).Count);
        using var reader = app.ClientAs(TestActors.Person(company, AccountingRights.Read));
        foreach (var address in reads)
        {
            using var response = await reader.GetAsync(new Uri(AccountingApi + address, UriKind.Relative));
            Assert.Equal((address, HttpStatusCode.OK), (address, response.StatusCode));
        }

        // another company finds nothing of it
        using var stranger = app.ClientAs(await app.BooksAsync());
        foreach (var address in new[] { $"accounts/{account.Id}", $"entries/{entry.Id}", $"unposted/{item.Id}", $"reports/ledger{Span}&account={account.Id}" })
        {
            using var response = await stranger.GetAsync(new Uri(AccountingApi + address, UriKind.Relative));
            await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        foreach (var address in new[] { $"entries/{entry.Id}/reverse", $"unposted/{item.Id}/retry", $"unposted/{item.Id}/dismiss" })
        {
            using var response = await stranger.PostJsonAsync(AccountingApi + address, new DismissInput("x"));
            await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(0, (await stranger.GetJsonAsync<PageResult<JournalEntryDto>>(AccountingApi + "entries")).Total);
        Assert.Empty((await stranger.GetJsonAsync<BalancesDto>(AccountingApi + "reports/balances" + Span)).Accounts);
    }

    [DatabaseFact]
    public async Task Who_may_not_read_the_books_learns_no_amount_by_another_way()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~7~~", null);
        var invoice = await app.SellAsync(admin, 4321.09m);
        await app.SellAsync(admin, 100m, rate: "reduced");
        await app.DispatchAsync();
        await app.JournalAsync(admin, j => j.PostAsync(Rent(8765.43m, text: "Loehne Geheim")));
        var company = admin.CompanyId!.Value;
        var outsider = TestActors.Person(company, "invoicing.read", "contacts.read", "payments.read");
        var reader = TestActors.Person(company, "invoicing.read", "contacts.read", "payments.read", AccountingRights.Read);

        Task<List<string>> TilesAsync(BizActor actor) => app.AsAsync(actor, async sp => (await sp.GetRequiredService<IHome>().LoadAsync()).Tiles.Select(t => t.Id).ToList());
        Task<List<string>> TabsAsync(BizActor actor) => app.AsAsync(actor, async sp =>
            (await sp.GetRequiredService<IRecordContributions>().TabsAsync(new RecordRef(invoice.TypeId, invoice.Id))).Select(t => t.Key).ToList());
        Assert.Contains("accounting.result", await TilesAsync(reader));
        Assert.DoesNotContain("accounting.result", await TilesAsync(outsider));
        Assert.Contains("accounting.document", await TabsAsync(reader));
        Assert.DoesNotContain("accounting.document", await TabsAsync(outsider));

        const string api = "/api/apps/v1/";
        using var client = app.ClientAs(outsider);
        using var known = app.ClientAs(reader);
        Assert.Contains("Loehne Geheim", await known.GetStringAsync(new Uri(api + "search?q=Geheim", UriKind.Relative)), StringComparison.Ordinal);
        foreach (var address in new[] { api + "search?q=Geheim", api + "changes", api + "records/accounting.entry?q=Geheim", "/", "/Search?q=Geheim" })
        {
            var text = await client.GetStringAsync(new Uri(address, UriKind.Relative));
            Assert.DoesNotContain("Geheim", text.Replace("q=Geheim", string.Empty, StringComparison.Ordinal).Replace("\"text\":\"Geheim\"", string.Empty, StringComparison.Ordinal).Replace("value=\"Geheim\"", string.Empty, StringComparison.Ordinal).Replace("\u201eGeheim\u201c", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.DoesNotContain("accounting.", text, StringComparison.Ordinal);
        }

        foreach (var address in new[] { "/accounting/Document?type=invoicing.invoice&id=" + invoice.Id, "/transfer/export?type=accounting.journal" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, address + " " + response.StatusCode);
        }

        // the file has the amounts of all: it needs a right of its own
        using (var export = await known.GetAsync(new Uri("/transfer/export?type=accounting.journal", UriKind.Relative)))
        {
            Assert.True(export.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, export.StatusCode.ToString());
        }

        // who sees the books but not the invoice does not get at it by the tab
        using var books = app.ClientAs(TestActors.Person(company, AccountingRights.Read));
        using var tab = await books.GetAsync(new Uri("/accounting/Document?type=invoicing.invoice&id=" + invoice.Id, UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, tab.StatusCode);
    }

    [DatabaseFact]
    public async Task Each_report_and_the_journal_come_as_a_file_with_what_the_page_shows()
    {
        var admin = await app.BooksAsync();
        await app.SellAsync(admin, 100m, InMay(4));
        await app.SellAsync(admin, 200m);
        await app.DispatchAsync();
        using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, AccountingRights.Read, AccountingRights.Export, KernelRights.TransferExport));
        async Task<string[]> FileAsync(string page)
        {
            var html = await client.AssertPageAsync(page);
            var href = System.Text.RegularExpressions.Regex.Match(html, "href=\"(/transfer/export\\?[^\"]+)\"").Groups[1].Value;
            Assert.NotEmpty(href);
            var bytes = await client.GetByteArrayAsync(new Uri(WebUtility.HtmlDecode(href), UriKind.Relative));
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
        }

        const string may = "&from=2026-05-01&to=2026-05-31";
        Assert.Contains(await FileAsync("/accounting/Reports?report=balances" + may), l => l.StartsWith("8400;", StringComparison.Ordinal) && l.Contains("100.00", StringComparison.Ordinal));
        var sheet = await FileAsync("/accounting/Reports?report=ledger&account=10000" + may);
        Assert.Equal(3, sheet.Length);
        Assert.EndsWith(";119.00;0.00;119.00", sheet[2], StringComparison.Ordinal);
        Assert.Contains(await FileAsync("/accounting/Reports?report=vat" + may), l => l.Contains("19.00", StringComparison.Ordinal));
        Assert.Contains(await FileAsync("/accounting/Reports?report=result" + may), l => l.Contains("8400", StringComparison.Ordinal));
        Assert.Equal(7, (await FileAsync("/accounting/Journal")).Length);
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_everything_stays()
    {
        var admin = await app.BooksAsync();
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Accounting, async () =>
        {
            foreach (var address in new[] { "books", "entries", "accounts", "reports/vat" + Span })
            {
                using var response = await client.GetAsync(new Uri(AccountingApi + address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }

            foreach (var page in Pages)
            {
                using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }

            Assert.DoesNotContain("/accounting", await client.AssertPageAsync("/"), StringComparison.Ordinal);
        });
        Assert.Single(await app.EntriesAsync(admin));
        await client.AssertPageAsync("/accounting/Journal", "Journal");
    }

    [DatabaseFact]
    public async Task Before_the_books_are_set_up_every_page_leads_to_the_one_that_does_it()
    {
        var admin = await app.SwitchedOnAsync();
        using var client = app.ClientAs(admin);
        foreach (var page in Pages.Where(p => p != "/accounting/Setup"))
        {
            using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal((page, HttpStatusCode.Redirect, "/accounting/Setup"), (page, response.StatusCode, response.Headers.Location?.ToString()));
        }

        // the form, sent twice, sets up once
        var fields = new Dictionary<string, string> { ["Chart"] = "Skr03", ["BookFrom"] = "2026-01-01", ["AutoPost"] = "true" };
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.PostFormAsync("/accounting/Setup", fields);
            Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.OK, response.StatusCode.ToString());
        }

        Assert.Equal((true, DatevChart.Skr03), ((await app.BooksOfAsync(admin)).IsSetUp, (await app.BooksOfAsync(admin)).Chart));
        foreach (var page in Pages)
        {
            await client.AssertPageAsync(page);
        }

        // a company in Austria reads that there is no chart for it
        using var austria = app.ClientAs(await app.SwitchedOnAsync("AT"));
        Assert.Contains("data-no-charts", await austria.AssertPageAsync("/accounting/Setup"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_entry_is_written_by_the_forms_and_a_form_sent_twice_adds_nothing()
    {
        var admin = await app.BooksAsync();
        using var client = app.ClientAs(admin);
        var key = Guid.CreateVersion7().ToString("D");
        for (var i = 0; i < 2; i++)
        {
            using var head = await client.PostFormAsync("/accounting/DraftEdit", new Dictionary<string, string> { ["Key"] = key, ["EntryDate"] = "2026-06-01", ["Text"] = "Miete Juni" });
            Assert.Equal(HttpStatusCode.Redirect, head.StatusCode);
        }

        var line = "/accounting/Line?id=" + key;
        using (var wrong = await client.PostFormAsync(line, new Dictionary<string, string> { ["Id"] = key, ["Account"] = "4210", ["Debit"] = "abc" }))
        {
            var html = WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync());
            Assert.Contains("value=\"abc\"", html, StringComparison.Ordinal);
            Assert.Contains("Schreibe eine Zahl.", html, StringComparison.Ordinal);
        }

        var first = Guid.CreateVersion7().ToString("D");
        for (var i = 0; i < 2; i++)
        {
            using var added = await client.PostFormAsync(line, new Dictionary<string, string> { ["Id"] = key, ["Key"] = first, ["Account"] = "4210", ["Debit"] = "1.234,56", ["next"] = "true" });
            Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        }

        // the next line begins with what is missing, on the other side
        var next = await client.AssertPageAsync(line);
        Assert.Matches("name=\"Credit\"[^>]*value=\"1\\.?234,56\"|value=\"1\\.?234,56\"[^>]*name=\"Credit\"", next);
        using (await client.PostFormAsync(line, new Dictionary<string, string> { ["Id"] = key, ["Account"] = "1200", ["Credit"] = "1234,56" }))
        {
        }

        var draft = "/accounting/Draft?id=" + key;
        Assert.Contains("data-draft-post", await client.AssertPageAsync(draft), StringComparison.Ordinal);
        var token = new Dictionary<string, string> { ["Id"] = key };
        for (var i = 0; i < 2; i++)
        {
            using var posted = await client.PostFormAsync(i == 0 ? draft : "/accounting/DraftEdit", token, draft + "&handler=Post");
            Assert.Equal("/accounting/Entry?id=" + key, posted.Headers.Location?.ToString());
        }

        var entry = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal([("1200", -1234.56m), ("4210", 1234.56m)], Lines(entry));
        using var undone = await client.PostFormAsync("/accounting/Entry?id=" + key, token, $"/accounting/Entry?id={key}&handler=Reverse");
        Assert.Contains("000002", await client.AssertPageAsync(undone.Headers.Location!.ToString()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task What_is_not_booked_is_a_task_with_its_way_out_and_goes_when_it_is_settled()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/accounting/UnpostedItem?id=" + item.Id);
        Assert.Contains("href=\"/tax/Datev/Account?key=" + Uri.EscapeDataString(item.Key!), WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        await client.AssertPageAsync("/tax/Datev/Account?key=" + Uri.EscapeDataString(item.Key!));
        Assert.Contains("data-unposted=", await client.AssertPageAsync("/accounting/Unposted"), StringComparison.Ordinal);

        // who may only read is offered no way to change it
        using (var reader = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, AccountingRights.Read)))
        {
            var seen = await reader.AssertPageAsync("/accounting/UnpostedItem?id=" + item.Id);
            Assert.DoesNotContain("data-unposted-retry", seen, StringComparison.Ordinal);
            Assert.DoesNotContain("dismiss-form", seen, StringComparison.Ordinal);
            Assert.DoesNotContain("data-unposted-fix", seen, StringComparison.Ordinal);
        }

        var form = "/accounting/UnpostedItem?id=" + item.Id;
        using (var none = await client.PostFormAsync(form, new Dictionary<string, string> { ["Id"] = item.Id.ToString("D"), ["Note"] = "" }))
        {
            Assert.Contains("Schreibe, warum", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var done = await client.PostFormAsync(form, new Dictionary<string, string> { ["Id"] = item.Id.ToString("D"), ["Note"] = "Alt" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        Assert.Empty(await app.OpenAsync(admin));
        Assert.DoesNotContain("data-unposted=", await client.AssertPageAsync("/accounting/Unposted"), StringComparison.Ordinal);
        Assert.Contains("data-unposted=", await client.AssertPageAsync("/accounting/Unposted?state=Dismissed"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_reports_open_with_the_balances_and_the_vat_tells_home_and_oss_apart()
    {
        var admin = await app.BooksAsync();
        await app.SellAsync(admin, 100m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Tax.Business.TaxSettingsService>().SaveRateAsync(new Contracts.Tax.RateInput("FR", "standard", 20m, NewYear)));
        var consumer = await app.CustomerAsync(admin, c => c with
        {
            Kind = Contracts.Contacts.ContactKind.Person, Name = null, FirstName = "Ada", LastName = "Muster", Country = "FR", PostalCode = "75001", City = "Paris",
        });
        await app.SellAsync(admin, 100m, contact: consumer, change: Case(MatBiz.Domain.Tax.TaxCaseKeys.Oss));
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/accounting/Reports");
        Assert.Contains("data-balances", page, StringComparison.Ordinal);
        Assert.Contains("data-report-export", page, StringComparison.Ordinal);
        Assert.DoesNotContain("field is required", page, StringComparison.Ordinal);
        Assert.Contains("data-balances", await client.AssertPageAsync("/accounting/Reports?report=nonsense"), StringComparison.Ordinal);
        Assert.Contains("data-balances", await client.AssertPageAsync("/accounting/Reports?from=9999-12-31"), StringComparison.Ordinal);
        using (var file = await client.GetAsync(new Uri("/api/apps/v1/transfer/exports/accounting.balances?from=9999-12-31", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        }

        page = await client.AssertPageAsync("/accounting/Reports?report=vat");
        Assert.Contains("data-payable=\"19", page, StringComparison.Ordinal);
        Assert.Contains("data-vat-sum=\"oss\"", page, StringComparison.Ordinal);
        var tile = await app.AsAsync(admin, async sp => await new MatBiz.Accounting.Business.ResultTile(sp.GetRequiredService<MatBiz.Accounting.Business.AccountingScope>(), sp.GetRequiredService<MatBiz.Accounting.Business.LedgerReportService>())
            .LoadAsync(new TileContext(default, Today, Today, Today), CancellationToken.None));
        Assert.Contains("19,00", tile!.Kpi!.Note, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_day_somebody_emptied_is_asked_for_and_never_guessed()
    {
        var admin = await app.SwitchedOnAsync();
        using var client = app.ClientAs(admin);
        using (var none = await client.PostFormAsync("/accounting/Setup", new Dictionary<string, string> { ["Chart"] = "Skr03", ["BookFrom"] = "", ["AutoPost"] = "true" }))
        {
            Assert.Contains("W\u00e4hle einen Tag.", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.False((await app.BooksOfAsync(admin)).IsSetUp);
        await app.SetUpAsync(admin);
        using var draft = await client.PostFormAsync("/accounting/DraftEdit", new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString("D"), ["EntryDate"] = "", ["Text"] = "Miete" });
        Assert.Contains("W\u00e4hle einen Tag.", WebUtility.HtmlDecode(await draft.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Empty(await app.JournalAsync(admin, j => j.DraftsAsync()));
    }

    [DatabaseFact]
    public async Task Nobody_is_led_to_a_page_of_the_taxes_that_refuses_them()
    {
        var admin = await app.BooksAsync(from: InMay(1));
        await app.SellAsync(admin, 100m, InMay(10));
        await app.DispatchAsync();
        using var all = app.ClientAs(admin);
        using var books = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, AccountingRightsAll()));
        foreach (var page in new[] { "/accounting/Periods?year=2026", "/accounting/Rules", "/accounting/Setup" })
        {
            Assert.Contains("href=\"/tax/", await all.AssertPageAsync(page), StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/tax/", await books.AssertPageAsync(page), StringComparison.Ordinal);
        }

        Assert.Contains("data-period-ask", await books.AssertPageAsync("/accounting/Periods?year=2026"), StringComparison.Ordinal);

        // who reads the taxes sees the page of the locks, but no button to lock there
        using var reader = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, [.. AccountingRightsAll(), "tax.read"]));
        var months = await reader.AssertPageAsync("/accounting/Periods?year=2026");
        Assert.Contains("data-period-ask", months, StringComparison.Ordinal);
        Assert.DoesNotContain("data-period-lock", months, StringComparison.Ordinal);
        Assert.Contains("href=\"/tax/", await reader.AssertPageAsync("/accounting/Rules"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_record_somebody_may_not_open_is_named_without_a_link()
    {
        var admin = await app.BooksAsync();
        var booked = await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        var waiting = await app.SellAsync(admin, 200m);
        await app.DispatchAsync();
        var entry = Assert.Single(await app.EntriesAsync(admin));
        var item = Assert.Single(await app.OpenAsync(admin));
        using var all = app.ClientAs(admin);
        using var books = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, AccountingRightsAll()));
        foreach (var (page, number) in new[] { ("/accounting/Journal", booked.Number), ("/accounting/Entry?id=" + entry.Id, booked.Number), ("/accounting/UnpostedItem?id=" + item.Id, waiting.Number) })
        {
            Assert.Contains("href=\"/Open/", await all.AssertPageAsync(page), StringComparison.Ordinal);
            var seen = await books.AssertPageAsync(page);
            Assert.DoesNotContain("href=\"/Open/", seen, StringComparison.Ordinal);
            Assert.Contains(number!, seen, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Once_everything_is_booked_the_list_says_so_and_a_stale_tab_says_why_it_did_nothing()
    {
        var admin = await app.BooksAsync();
        await app.DatevAsync(admin, "Revenue~taxable~19~~", null);
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var item = Assert.Single(await app.OpenAsync(admin));
        await app.DatevAsync(admin, "Revenue~taxable~19~~", "8400");
        await app.UnpostedAsync(admin, u => u.RetryAllAsync());
        using var client = app.ClientAs(admin);
        Assert.Contains("Alles gebucht", await client.AssertPageAsync("/accounting/Unposted"), StringComparison.Ordinal);
        Assert.DoesNotContain("Alles gebucht", await client.AssertPageAsync("/accounting/Unposted?q=nichts"), StringComparison.Ordinal);

        // the form of a tab in which it was still open
        var address = "/accounting/UnpostedItem?id=" + item.Id;
        using var late = await client.PostFormAsync("/accounting/DraftEdit", new Dictionary<string, string> { ["Id"] = item.Id.ToString("D"), ["Note"] = "Alt", ["Revision"] = "1" }, address);
        Assert.Equal((HttpStatusCode.Redirect, address), (late.StatusCode, late.Headers.Location?.ToString()));
        Assert.True(late.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.Contains("TempData", StringComparison.OrdinalIgnoreCase)));
    }

    [DatabaseFact]
    public async Task A_form_that_comes_back_changed_says_that_its_line_is_there_and_a_used_account_keeps_its_rate()
    {
        var admin = await app.BooksAsync();
        using var client = app.ClientAs(admin);
        var draft = (await app.JournalAsync(admin, j => j.SaveDraftAsync(new EntryDraftInput { EntryDate = Today, Text = "Miete" }))).Id;
        var line = "/accounting/Line?id=" + draft;
        var key = Guid.CreateVersion7().ToString("D");
        foreach (var (amount, to) in new[] { ("10,00", "/accounting/Draft?id=" + draft), ("10,00", "/accounting/Draft?id=" + draft), ("12,00", line + "&line=" + key) })
        {
            using var sent = await client.PostFormAsync(line, new Dictionary<string, string> { ["Id"] = draft.ToString("D"), ["Key"] = key, ["Account"] = "4210", ["Debit"] = amount });
            Assert.Equal((amount, to), (amount, sent.Headers.Location?.ToString()));
        }

        Assert.Equal(10m, Assert.Single((await app.JournalAsync(admin, j => j.DraftAsync(draft)))!.Lines).Debit);

        // the page of an account somebody booked on meanwhile
        await app.SellAsync(admin, 100m);
        await app.DispatchAsync();
        var sales = (await app.AccountsAsync(admin, a => a.ByNumberAsync("8400")))!;
        using var refused = await client.PostFormAsync("/accounting/Accounts/Edit?id=" + sales.Id, new Dictionary<string, string>
        {
            ["Id"] = sales.Id.ToString("D"), ["Number"] = "8400", ["Type"] = "Revenue", ["Name"] = "Erl\u00f6se", ["TaxRole"] = "SaleBase", ["TaxCase"] = "taxable", ["TaxPercent"] = "7", ["IsActive"] = "true",
            ["Revision"] = sales.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        Assert.Matches("name=\"TaxPercent\" value=\"19\"", await refused.Content.ReadAsStringAsync());
    }

    [DatabaseFact]
    public async Task The_tab_of_a_document_shows_its_entries_for_both_sides()
    {
        var admin = await app.BooksAsync();
        await app.VendorsAsync(admin);
        var sold = await app.SellAsync(admin, 100m);
        var bought = await app.BuyAsync(admin, new SupplierPaper { Number = "A-1", Date = Today, Supply = Today });
        await app.PayAsync(admin, sold.Id, 119m);
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/accounting/Document?type=invoicing.invoice&id=" + sold.Id);
        Assert.Equal(2, page.Split("data-document-entry=").Length - 1);
        Assert.Contains("data-line=\"4900\"", await client.AssertPageAsync($"/accounting/Document?type={PurchasingDocuments.Invoice}&id={bought.Id}"), StringComparison.Ordinal);
        using var wrong = await client.GetAsync(new Uri("/accounting/Document?type=accounting.entry&id=" + sold.Id, UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }

    [DatabaseFact]
    public async Task The_demo_has_a_believable_year_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(demo);
        var admin = TestActors.Admin(context.CompanyId);
        var (count, balances, unposted) = await StateAsync();
        Assert.True(count >= 25, "entries: " + count);
        Assert.Equal(balances.Debit, balances.Credit);
        Assert.True(unposted <= 5, "unposted: " + unposted);
        await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(demo);
        Assert.Equal((count, unposted), (await StateAsync() is var after ? after.Count : 0, after.Unposted));

        async Task<(int Count, BalancesDto Balances, int Unposted)> StateAsync()
        {
            var entries = await demo.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Accounting.Business.JournalService>().ListAsync(new ListRequest { PageSize = 200 }));
            var sums = await demo.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Accounting.Business.LedgerReportService>().BalancesAsync(new DateOnly(2020, 1, 1), new DateOnly(2030, 12, 31)));
            return (entries.Total, sums, (await demo.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Accounting.Business.BooksService>().GetAsync())).Unposted);
        }
    }

    private static string[] AccountingRightsAll() => [AccountingRights.Read, AccountingRights.Book, AccountingRights.Manage, AccountingRights.Close, AccountingRights.Export];
}
