using System.Net;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Demo;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Pricelists;

/// <summary>The pages of the module, and to whom they show what (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PricelistsPagesTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task The_pages_lead_from_a_new_list_to_its_prices_and_customers()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var (first, second, contact) = (await app.ArticleAsync(admin, "Kabel", 10m, "A-1"), await app.ArticleAsync(admin, "Nadel", 20m, "B-1"), await app.CustomerAsync(admin));
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/pricelists");
        var key = Guid.CreateVersion7();
        var form = new Dictionary<string, string>
        {
            ["Key"] = key.ToString("D"), ["Name"] = "Haendler", ["Code"] = "H", ["Currency"] = "EUR", ["PriceMode"] = "Net", ["DiscountPercent"] = "2,5", ["IsActive"] = "true",
        };
        for (var times = 0; times < 2; times++)
        {
            // sent twice it is one list
            using var made = await client.PostFormAsync("/pricelists/Edit", form);
            Assert.Equal("/pricelists/Details?id=" + key, made.Headers.Location?.OriginalString);
        }

        var list = (await app.ListsAsync(admin, l => l.FindAsync(key)))!;
        Assert.Equal((2.5m, 1L > 0), (list.DiscountPercent, list.Revision > 0));

        // a price, then the next new one; the error stands at its field
        var line = $"/pricelists/Lines/Edit?list={key}";
        using (var wrong = await client.PostFormAsync(line, Line(Guid.NewGuid(), first, "acht")))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Gib eine Zahl ein.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var (one, two) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        using (var next = await client.PostFormAsync(line, Line(one, first, "8,00", next: true)))
        {
            Assert.Equal(line, next.Headers.Location?.OriginalString);
        }

        using (var last = await client.PostFormAsync(line, Line(two, second, "15,00")))
        {
            Assert.Equal("/pricelists/Details?id=" + key, last.Headers.Location?.OriginalString);
        }

        // from one stored price "Speichern und naechste" goes to the one after it, from the last one back to the list
        var stored = (await app.ListsAsync(admin, l => l.FindLineAsync(key, one)))!;
        using (var next = await client.PostFormAsync($"{line}&id={one}", Change(one, stored.Revision, "7,50")))
        {
            Assert.Equal($"{line}&id={two}", next.Headers.Location?.OriginalString);
        }

        using (var stale = await client.PostFormAsync($"{line}&id={one}", Change(one, stored.Revision, "7,00")))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        }

        Assert.Equal(7.5m, (await app.ListsAsync(admin, l => l.FindLineAsync(key, one)))!.Price);

        using (var assigned = await client.PostFormAsync($"/pricelists/Assign?list={key}", new Dictionary<string, string>
        {
            ["Key"] = Guid.CreateVersion7().ToString("D"), ["list"] = key.ToString("D"), ["ContactId"] = contact.ToString("D"), ["Rank"] = "1",
        }))
        {
            Assert.Equal(HttpStatusCode.Redirect, assigned.StatusCode);
        }

        Assert.Contains("data-assignment=", await client.AssertPageAsync($"/pricelists/Details?id={key}&tab=for"), StringComparison.Ordinal);
        Assert.Contains("7,50", await client.AssertPageAsync($"/pricelists/Contact?id={contact}&item={first}&quantity=1"), StringComparison.Ordinal);
        Assert.Contains("Haendler", await client.AssertPageAsync($"/pricelists/Item?id={first}"), StringComparison.Ordinal);
        foreach (var page in new[]
        {
            $"/pricelists/Edit?id={key}", $"/pricelists/Copy?id={key}", $"/pricelists/Assign?for={contact}", "/pricelists/Credit", $"/pricelists/ContactCredit?id={contact}", $"/pricelists/CreditEdit?id={contact}",
            "/pricelists/Bins", "/pricelists/Bins/Edit", $"/pricelists/ItemBins?id={first}",
        })
        {
            var html = await client.AssertPageAsync(page);
            Assert.DoesNotContain("pricelists.Error", html, StringComparison.Ordinal);
        }

        Dictionary<string, string> Line(Guid id, Guid item, string price, bool next = false) => new()
        {
            ["Key"] = id.ToString("D"), ["list"] = key.ToString("D"), ["item"] = item.ToString("D"), ["Price"] = price, ["MinQuantity"] = "1", ["next"] = next ? "true" : "false",
        };

        Dictionary<string, string> Change(Guid id, long revision, string price) => new()
        {
            ["Id"] = id.ToString("D"), ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["list"] = key.ToString("D"), ["Price"] = price, ["MinQuantity"] = "1", ["next"] = "true",
        };
    }

    [DatabaseFact]
    public async Task Prices_and_credits_show_only_to_whoever_may_see_them()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var (contact, item) = (await app.CustomerAsync(admin), await app.ArticleAsync(admin, "Kabel", 10m));
        var list = await app.PriceListAsync(admin, "GEHEIM", prices: (item, 6.13m));
        await app.ForContactAsync(admin, list.Id, contact);
        await app.LimitAsync(admin, contact, 4711m);
        using var boss = app.ClientAs(admin);
        Assert.Contains("/pricelists/Contact?id=" + contact, await boss.GetStringAsync(Of("/contacts/Details?id=" + contact)), StringComparison.Ordinal);

        // nobody without the rights: pages, tabs, tile, search, list of the exports
        var staff = TestActors.Person(admin.CompanyId!.Value, "contacts.read", "items.read", "stock.read", Contracts.Rights.KernelRights.TransferExport);
        using var client = app.ClientAs(staff);
        foreach (var page in new[]
        {
            "/pricelists", "/pricelists/Details?id=" + list.Id, "/pricelists/Credit", "/pricelists/Contact?id=" + contact, "/pricelists/ContactCredit?id=" + contact, "/pricelists/CreditEdit?id=" + contact,
            "/pricelists/Item?id=" + item, "/pricelists/ItemBins?id=" + item, "/pricelists/Bins", "/pricelists/Edit", "/pricelists/Lines/Edit?list=" + list.Id, "/transfer/export?type=pricelists.lines",
        })
        {
            using var answer = await client.GetAsync(Of(page));
            Assert.True(answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, page + " " + answer.StatusCode);
        }

        foreach (var page in new[] { "/contacts/Details?id=" + contact, "/items/Details?id=" + item, "/search?q=GEHEIM", "/" })
        {
            var html = await client.GetStringAsync(Of(page));
            Assert.DoesNotContain("/pricelists", html, StringComparison.Ordinal);
            Assert.DoesNotContain("4.711", html, StringComparison.Ordinal);
        }

        // whoever reads price lists sees no credit
        var reader = TestActors.Person(admin.CompanyId!.Value, "contacts.read", "items.read", PricelistRights.Read);
        using var prices = app.ClientAs(reader);
        var tabs = await prices.GetStringAsync(Of("/contacts/Details?id=" + contact));
        Assert.Contains("/pricelists/Contact?id=", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("/pricelists/ContactCredit", tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("data-pricelist-line-new", await prices.AssertPageAsync("/pricelists/Details?id=" + list.Id), StringComparison.Ordinal);

        // another company finds nothing under these ids
        using var stranger = app.ClientAs(await app.WholesaleAsync(stock: true));
        foreach (var page in new[] { "/pricelists/Details?id=" + list.Id, "/pricelists/Contact?id=" + contact, "/pricelists/CreditEdit?id=" + contact, "/pricelists/Item?id=" + item })
        {
            using var answer = await stranger.GetAsync(Of(page));
            Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        }

        static Uri Of(string path) => new(path, UriKind.Relative);
    }

    [DatabaseFact]
    public async Task The_import_is_offered_only_to_whoever_may_import()
    {
        var admin = await app.WholesaleAsync();
        await app.PriceListAsync(admin, "A");
        foreach (var may in new[] { false, true })
        {
            string[] rights = ["contacts.read", "items.read", PricelistRights.Read, PricelistRights.Write, .. may ? new[] { Contracts.Rights.KernelRights.TransferImport } : []];
            using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, rights));
            var html = await client.GetStringAsync(new Uri("/pricelists", UriKind.Relative));
            Assert.Contains("data-pricelist-new", html, StringComparison.Ordinal);
            Assert.Equal(may, html.Contains("data-pricelists-import", StringComparison.Ordinal));
            using var target = await client.GetAsync(new Uri("/transfer/import?type=pricelists.lines", UriKind.Relative));
            Assert.Equal(may ? HttpStatusCode.OK : HttpStatusCode.Forbidden, target.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task The_history_of_a_contact_names_its_credit_in_words()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 4711m);
        foreach (var (language, name) in new[] { ("de", "Kreditlimit"), ("en", "Credit limit") })
        {
            using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, "contacts.read"));
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
            var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/contacts/Details?tab=history&id=" + contact, UriKind.Relative)));
            Assert.Contains(" \u00b7 " + name, html, StringComparison.Ordinal);
            Assert.DoesNotContain("contacts.Timeline", html, StringComparison.Ordinal);
            Assert.DoesNotContain("4.711", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_limit_is_saved_on_its_page_and_an_old_page_is_told()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        var page = "/pricelists/CreditEdit?id=" + contact;
        var form = new Dictionary<string, string> { ["Id"] = contact.ToString("D"), ["Revision"] = "0", ["Limit"] = "1.500,00", ["IsBlocked"] = "true" };
        using (var missing = await client.PostFormAsync(page, form))
        {
            Assert.Contains("Gib einen Grund", WebUtility.HtmlDecode(await missing.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        form["BlockReason"] = "Offen";
        using (var saved = await client.PostFormAsync(page, form))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        using (var stale = await client.PostFormAsync(page, new Dictionary<string, string>(form) { ["Limit"] = "9" }))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        }

        Assert.Equal((1500m, true), await app.CreditOfAsync(admin, contact) is var credit ? (credit.Limit!.Value, credit.IsBlocked) : default);

        // "without a limit" is asked only where there is one for everybody
        Assert.DoesNotContain("name=\"IsUnlimited\"", await client.AssertPageAsync(page), StringComparison.Ordinal);
        await app.SettingsAsync(admin, ModuleIds.Pricelists, (PricelistsModule.DefaultLimitKey, "500"));
        Assert.Contains("name=\"IsUnlimited\"", await client.AssertPageAsync(page), StringComparison.Ordinal);

        // without the payments the page says that the open items are missing
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Payments, async () =>
            Assert.Contains("Das Modul Zahlungen ist aus.", WebUtility.HtmlDecode(await client.AssertPageAsync("/pricelists/ContactCredit?id=" + contact)), StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_demo_has_a_list_for_two_dealers_and_a_second_run_changes_nothing()
    {
        await using var fresh = new BizFactory();
        var seeder = fresh.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var before = await StateAsync();
        Assert.Equal(2, before.List.Assignments);
        Assert.True(before.List.Lines > 0);
        await seeder.RunAsync();
        Assert.Equal(before, await StateAsync());

        async Task<(PriceListDto List, long Credits, int Bins)> StateAsync() => await fresh.AsAsync(admin, async sp =>
        {
            var list = Assert.Single((await sp.GetRequiredService<PriceListService>().ListAsync(new Contracts.Lists.ListRequest())).Items, l => l.Code == PricelistsDemo.ListCode);
            var credits = (await sp.GetRequiredService<CreditService>().ListAsync(new Contracts.Lists.ListRequest())).Items;
            return (list, credits.Sum(c => c.Revision), (await sp.GetRequiredService<BinService>().ListAsync(new Contracts.Lists.ListRequest())).Total);
        });
    }
}
