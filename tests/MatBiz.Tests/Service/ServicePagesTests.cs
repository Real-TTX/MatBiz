using System.Net;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Audit;
using MatBiz.Service;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Service;

/// <summary>The pages of the module (E-09), as somebody clicks through them, and what those see who may do less.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServicePagesTests(ServiceFactory app)
{
    [DatabaseFact]
    public async Task From_the_installation_to_the_invoice()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        Assert.Contains("Noch keine Anlage", await client.AssertPageAsync("/service/Assets", "Anlagen & Wartung"), StringComparison.Ordinal);
        Assert.Contains("Noch kein Serviceauftrag", await client.AssertPageAsync("/service/Orders", "Serviceauftr\u00e4ge"), StringComparison.Ordinal);

        var form = new Dictionary<string, string> { ["Name"] = "Presse", ["ContactId"] = contact.ToString(), ["InstalledOn"] = "2025-11-15", ["IntervalMonths"] = "6", ["IsActive"] = "true" };
        await RefusedAsync("/service/Assets/Edit", new(form) { ["IntervalMonths"] = "0" }, "Gib 1 bis 120 Monate an.");
        var details = await PostAsync("/service/Assets/Edit", form);
        Assert.Contains("data-due", await client.AssertPageAsync(details, "Presse"), StringComparison.Ordinal);
        Assert.Contains("data-due", await client.AssertPageAsync("/service/Assets?maintenance=due&view=none"), StringComparison.Ordinal);

        // plan it, twice from two tabs
        var asset = Guid.Parse(details.Split("id=")[1]);
        var order = await PostAsync(details, new() { ["Id"] = asset.ToString() }, details + "&handler=Plan");
        Assert.Equal(details, await PostAsync(details, new() { ["Id"] = asset.ToString() }, details + "&handler=Plan"));
        Assert.Contains("schon die Wartung S-00001 offen", await client.TextAsync(details), StringComparison.Ordinal);
        var id = Guid.Parse(order.Split("id=")[1]);

        // hours and material, each on a page of its own
        var hours = $"/service/Orders/Item?id={id}&kind=Labor";
        await client.AssertPageAsync(hours, "Stunden buchen");
        var labor = new Dictionary<string, string> { ["Id"] = id.ToString(), ["Kind"] = "Labor", ["WorkDate"] = "2026-06-15", ["Quantity"] = "1,3", ["UnitPrice"] = "80", ["Description"] = "Gewartet" };
        await RefusedAsync(hours, labor, "Gib Viertelstunden");
        await RefusedAsync(hours, new(labor) { ["Quantity"] = "viel" }, "Gib eine Zahl ein.");
        Assert.Equal($"/service/Orders/Item?id={id}&kind=Labor&day=2026-06-15", await PostAsync(hours, new(labor) { ["Quantity"] = "2,5", ["next"] = "true" }));
        var material = $"/service/Orders/Item?id={id}&kind=Material";
        await client.AssertPageAsync(material, "Material buchen");
        Assert.Equal(order, await PostAsync(material, new() { ["Id"] = id.ToString(), ["Kind"] = "Material", ["Quantity"] = "2", ["UnitPrice"] = "24,90", ["Description"] = "\u00d6l", ["next"] = "false" }));
        var shown = await client.AssertPageAsync(order);
        Assert.Contains("249,80", shown, StringComparison.Ordinal);

        // one of them changes on the same page
        var booked = (await app.OrdersAsync(admin, o => o.FindAsync(id)))!;
        var item = booked.Items.Single(i => i.Kind == ServiceItemKind.Labor);
        var edit = $"/service/Orders/Item?id={id}&item={item.Id}";
        await client.AssertPageAsync(edit, "Stunden bearbeiten");
        Assert.Equal(order, await PostAsync(edit, new(labor) { ["Item"] = item.Id.ToString(), ["Revision"] = Number(item.Revision), ["Quantity"] = "3" }));
        await RefusedAsync(edit, new(labor) { ["Item"] = item.Id.ToString(), ["Revision"] = Number(item.Revision), ["Quantity"] = "4" }, "Jemand hat das inzwischen ge\u00e4ndert.");

        // done says what was done
        var complete = $"/service/Orders/Complete?id={id}";
        await client.AssertPageAsync(complete);
        await RefusedAsync(complete, new() { ["Id"] = id.ToString(), ["Resolution"] = " " }, "Beschreibe kurz, was gemacht wurde.");
        Assert.Equal(order, await PostAsync(complete, new() { ["Id"] = id.ToString(), ["Resolution"] = "Filter gereinigt" }));
        Assert.Contains("Filter gereinigt", await client.AssertPageAsync(order), StringComparison.Ordinal);
        await client.AssertPageAsync($"/service/Orders/Edit?id={id}");

        // the history has the order itself, not only what was booked on it
        var history = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(ServiceNames.OrderRecord, id), new PageQuery(1, 50)));
        Assert.Contains(history.Items, e => e.Record?.Type == ServiceNames.OrderRecord && e.Action == "created");
        Assert.Contains(history.Items, e => e.Changes.Any(c => c.Field == "Status"));

        // the invoice
        var opened = await PostAsync(order, new() { ["Id"] = id.ToString() }, order + "&handler=Bill");
        Assert.StartsWith("/Open/invoicing.invoice/", opened, StringComparison.Ordinal);
        Assert.Contains(opened, await client.AssertPageAsync(order), StringComparison.Ordinal);
        Assert.Contains("S-00001", await client.AssertPageAsync($"/service/Orders/Invoice?id={opened.Split('/')[^1]}"), StringComparison.Ordinal);
        foreach (var page in new[] { $"/service/Orders/Contact?id={contact}", $"/service/Orders?contact={contact}&view=none", $"/service/Orders?asset={asset}&view=none", "/service/Orders?status=unbilled&view=none", details })
        {
            var html = await client.AssertPageAsync(page);
            Assert.True(page.Contains("unbilled", StringComparison.Ordinal) != html.Contains("S-00001", StringComparison.Ordinal), page);
        }

        Assert.Contains("Presse", await client.AssertPageAsync($"/service/Assets/Contact?id={contact}"), StringComparison.Ordinal);

        async Task<string> PostAsync(string page, Dictionary<string, string> fields, string? address = null)
        {
            using var response = await client.PostFormAsync(page, fields, address);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, page + ": " + WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
            return response.Headers.Location!.ToString();
        }

        async Task RefusedAsync(string page, Dictionary<string, string> fields, string text)
        {
            using var response = await client.PostFormAsync(page, fields);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(text, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Who_may_do_less_sees_less()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var order = await app.DoneAsync(admin);
        var open = await app.OrderAsync(admin);
        using var reader = app.ClientAs(TestActors.Person(company, ServiceModule.Read));
        foreach (var page in new[] { "/service/Orders", $"/service/Orders/Details?id={order.Id}", $"/service/Orders/Details?id={open.Id}", "/service/Assets", $"/service/Assets/Details?id={asset.Id}" })
        {
            var html = await reader.AssertPageAsync(page);
            foreach (var hidden in new[] { "/service/Orders/Edit", "/service/Orders/Item", "/service/Assets/Edit", "data-order-bill", "data-order-start", "data-order-reopen", "data-asset-plan" })
            {
                Assert.DoesNotContain(hidden, html, StringComparison.Ordinal);
            }
        }

        foreach (var page in new[] { "/service/Orders/Edit", $"/service/Orders/Item?id={open.Id}", $"/service/Orders/Complete?id={open.Id}", "/service/Assets/Edit" })
        {
            using var refused = await reader.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    private static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
