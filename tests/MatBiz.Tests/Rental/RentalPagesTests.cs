using System.Net;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Audit;
using MatBiz.Rental;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rental;

/// <summary>The pages of the module (E-12), as somebody clicks through them, and what those see who may do less.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalPagesTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task From_the_unit_to_the_invoice()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        Assert.Contains("Noch keine Mietger\u00e4te", await client.AssertPageAsync("/rental/Units"), StringComparison.Ordinal);
        Assert.Contains("Noch keine Mietvertr\u00e4ge", await client.AssertPageAsync("/rental/Contracts"), StringComparison.Ordinal);
        await client.AssertPageAsync("/rental/Calendar");

        // the unit
        var form = new Dictionary<string, string> { ["Name"] = "Partyzelt", ["Quantity"] = "2", ["OutOfService"] = "0", ["DayPrice"] = "49,90", ["WeekPrice"] = "", ["Deposit"] = "100", ["IsAvailable"] = "true" };
        await RefusedAsync("/rental/Units/Edit", new(form) { ["DayPrice"] = "viel" });
        await RefusedAsync("/rental/Units/Edit", new(form) { ["DayPrice"] = "" });
        var unitPage = await PostAsync("/rental/Units/Edit", form);
        var unit = Guid.Parse(unitPage.Split("id=")[1]);
        Assert.Contains("49,90", await client.AssertPageAsync(unitPage, "Partyzelt"), StringComparison.Ordinal);

        // the contract opens the page of its first line; sent twice from the same page it is there once
        var head = new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["ContactId"] = contact.ToString(), ["FromDate"] = "2026-06-15", ["ToDate"] = "2026-06-17", ["Cycle"] = "AtEnd" };
        var opened = await PostAsync("/rental/Contracts/Edit", head);
        await PostAsync("/rental/Contracts/Edit", head);
        Assert.Equal(1, (await app.ContractsAsync(admin, c => c.ListAsync(ListRequest.Default))).Total);
        Assert.StartsWith("/rental/Contracts/Line?id=", opened, StringComparison.Ordinal);
        var id = Guid.Parse(opened.Split("id=")[1]);
        var details = $"/rental/Contracts/Details?id={id}";
        var line = new Dictionary<string, string> { ["Id"] = id.ToString(), ["UnitId"] = unit.ToString(), ["Quantity"] = "1" };
        await RefusedAsync(opened, new(line) { ["Quantity"] = "3" });
        Assert.Equal(opened + "&from=2026-06-15&to=2026-06-17", await PostAsync(opened, new(line) { ["next"] = "true" }));
        Assert.Equal(details, await PostAsync(opened, new(line) { ["next"] = "false" }));
        Assert.Contains("299,40", await client.AssertPageAsync(details), StringComparison.Ordinal);
        var second = (await NowAsync()).Lines[1];
        var linePage = $"/rental/Contracts/Line?id={id}&line={second.Id}";
        await client.AssertPageAsync(linePage, "Partyzelt");
        Assert.Equal(details, await PostAsync(linePage, new() { ["Id"] = id.ToString(), ["Line"] = second.Id.ToString() }, linePage + "&handler=Remove"));

        // reserve, deposit, out
        Assert.Equal(details, await PostAsync(details, new() { ["Id"] = id.ToString() }, details + "&handler=Reserve"));
        Assert.Contains((await NowAsync()).Number, await client.AssertPageAsync("/rental/Calendar"), StringComparison.Ordinal);
        var deposit = $"/rental/Contracts/Deposit?id={id}&kind=Received";
        await RefusedAsync(deposit, new() { ["Id"] = id.ToString(), ["Kind"] = "Received", ["Amount"] = "0", ["Date"] = "2026-06-15" });
        await PostAsync(deposit, new() { ["Id"] = id.ToString(), ["Kind"] = "Received", ["Amount"] = "100", ["Date"] = "2026-06-15", ["Method"] = "Bar" });
        var handOut = $"/rental/Contracts/HandOut?id={id}";
        var first = (await NowAsync()).Lines[0].Id.ToString();
        Assert.Contains(first, await client.AssertPageAsync(handOut), StringComparison.Ordinal);
        Assert.Equal(details, await PostAsync(handOut, new() { ["Id"] = id.ToString(), ["Lines"] = first }));
        Assert.Equal(RentalStatus.Out, (await NowAsync()).Status);

        // back with a note
        var back = $"/rental/Contracts/Return?id={id}";
        await client.AssertPageAsync(back);
        Assert.Equal(details, await PostAsync(back, new() { ["Id"] = id.ToString(), ["Date"] = "2026-06-15", ["Lines[0].Id"] = first, ["Lines[0].State"] = "Damaged", ["Lines[0].Note"] = "Riss im Dach", ["Lines[0].Block"] = "false" }));
        Assert.Contains("Riss im Dach", await client.AssertPageAsync(details), StringComparison.Ordinal);

        // a part of the deposit is kept: without a reason it is refused at its field
        var kept = $"/rental/Contracts/Deposit?id={id}&kind=Retained";
        var keep = new Dictionary<string, string> { ["Id"] = id.ToString(), ["Kind"] = "Retained", ["Amount"] = "30", ["Date"] = "2026-06-15", ["Reason"] = "" };
        await RefusedAsync(kept, keep);
        await PostAsync(kept, new(keep) { ["Reason"] = "Riss im Dach", ["TaxCase"] = "taxable" });
        await PostAsync($"/rental/Contracts/Deposit?id={id}&kind=Refunded", new() { ["Id"] = id.ToString(), ["Kind"] = "Refunded", ["Amount"] = "70", ["Date"] = "2026-06-15" });

        // the invoice, and the same one for whoever sends it again
        var bill = $"/rental/Contracts/Bill?id={id}";
        var shown = await client.AssertPageAsync(bill);
        Assert.Contains("149,70", shown, StringComparison.Ordinal);
        Assert.Contains("data-bill-retained", shown, StringComparison.Ordinal);
        var invoice = await PostAsync(bill, new() { ["Id"] = id.ToString() });
        Assert.StartsWith("/Open/invoicing.invoice/", invoice, StringComparison.Ordinal);
        Assert.Contains(invoice, await client.AssertPageAsync(details), StringComparison.Ordinal);
        Assert.Equal(details, await PostAsync(details, new() { ["Id"] = id.ToString() }, details + "&handler=Close"));
        Assert.Equal(RentalStatus.Closed, (await NowAsync()).Status);

        // the unit shows its contract, the history the steps
        Assert.Contains((await NowAsync()).Number, await client.AssertPageAsync(unitPage), StringComparison.Ordinal);
        Assert.Contains((await NowAsync()).Number, await client.AssertPageAsync($"/rental/Contracts/Contact?id={contact}"), StringComparison.Ordinal);
        var history = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(RentalNames.ContractRecord, id), new PageQuery(1, 50)));
        Assert.Contains(history.Items, e => e.Changes.Any(c => c.Field == "Status"));

        async Task<RentalContractDto> NowAsync() => (await app.ContractsAsync(admin, c => c.FindAsync(id)))!;

        async Task<string> PostAsync(string page, Dictionary<string, string> fields, string? address = null)
        {
            using var response = await client.PostFormAsync(page, fields, address);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, page + ": " + WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
            return response.Headers.Location!.ToString();
        }

        async Task RefusedAsync(string page, Dictionary<string, string> fields)
        {
            using var response = await client.PostFormAsync(page, fields);
            Assert.Equal((page, HttpStatusCode.OK), (page, response.StatusCode));
            Assert.Contains("aria-invalid=\"true\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Who_may_do_less_sees_less()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var unit = await app.UnitAsync(admin);
        var reserved = await app.ReservedAsync(admin, 1, 2, RentalCycle.AtEnd, unit);
        var back = await app.OutAsync(admin, 0, RentalCycle.AtEnd, unit);
        await app.DepositAsync(admin, back, RentalDepositKind.Received, 10m);
        await app.ReturnAsync(admin, back);
        await app.BillAsync(admin, back);
        using var reader = app.ClientAs(TestActors.Person(company, RentalModule.Read));
        foreach (var page in new[]
                 {
                     "/rental/Contracts", $"/rental/Contracts/Details?id={reserved.Id}", $"/rental/Contracts/Details?id={back.Id}", "/rental/Units", $"/rental/Units/Details?id={unit.Id}", "/rental/Calendar",
                 })
        {
            var html = await reader.AssertPageAsync(page);
            foreach (var hidden in new[] { "/rental/Contracts/Edit", "/rental/Contracts/Line", "/rental/Contracts/HandOut", "/rental/Contracts/Return", "/rental/Contracts/Deposit", "/rental/Contracts/Bill", "/rental/Contracts/Cancel", "/rental/Units/Edit", "data-contract-reserve", "data-contract-close", "/Open/invoicing.invoice/" })
            {
                Assert.False(html.Contains(hidden, StringComparison.Ordinal), page + " shows " + hidden);
            }
        }

        foreach (var page in new[]
                 {
                     "/rental/Contracts/Edit", $"/rental/Contracts/Line?id={reserved.Id}", $"/rental/Contracts/HandOut?id={reserved.Id}", $"/rental/Contracts/Return?id={reserved.Id}",
                     $"/rental/Contracts/Deposit?id={reserved.Id}", $"/rental/Contracts/Bill?id={back.Id}", $"/rental/Contracts/Cancel?id={reserved.Id}", "/rental/Units/Edit",
                 })
        {
            using var refused = await reader.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal((page, HttpStatusCode.Forbidden), (page, refused.StatusCode));
        }
    }

    [DatabaseFact]
    public async Task Lists_filter_by_what_waits()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (late, later) = (await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin)), await app.ReservedAsync(admin, 5, 6, RentalCycle.AtEnd, await app.UnitAsync(admin, u => u with { IsAvailable = true })));
        var back = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, back);
        app.GoTo(RentalFactory.Today.AddDays(1));
        using var client = app.ClientAs(admin);
        await ShowsAsync("status=late", late);
        await ShowsAsync("status=Reserved", later);
        await ShowsAsync("status=due", back, late);

        async Task ShowsAsync(string filter, params RentalContractDto[] expected)
        {
            var html = await client.AssertPageAsync("/rental/Contracts?view=none&" + filter);
            Assert.Equal((filter, string.Join(' ', expected.Select(c => c.Number).Order())), (filter, string.Join(' ', new[] { late, later, back }.Where(c => html.Contains(c.Number, StringComparison.Ordinal)).Select(c => c.Number).Order())));
        }
    }
}
