using System.Net;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>The API of the till: a whole day, who may do what, another company, the module switched off.</summary>
[Collection(PosCollection.Name)]
public sealed class PosApiTests(PosFactory app)
{
    private static Uri At(string address) => new(address, UriKind.Relative);

    [DatabaseFact]
    public async Task A_day_at_the_till()
    {
        var (admin, till) = await app.TillAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        using var client = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, PosRights.Read, PosRights.Sell, PosRights.Cancel, PosRights.Close));
        Assert.Equal(till.Id, Assert.Single(await client.GetJsonAsync<List<PosRegisterDto>>(PosApi + "registers")).Id);
        var shift = await client.PostJsonAsync<PosOpenInput, PosShiftDto>($"{PosApi}registers/{till.Id}/shifts", new PosOpenInput(100m));
        var basket = Basket(till, [Line(item)], Cash(20m));
        Assert.Equal(8.10m, (await client.PostJsonAsync<PosSaleInput, PosQuoteDto>(PosApi + "sales/quote", basket)).Change);

        // without a key nothing is sold, with the same one once
        using (var bare = await client.PostJsonAsync(PosApi + "sales", basket))
        {
            Assert.False(bare.IsSuccessStatusCode);
        }

        client.DefaultRequestHeaders.Add("Idempotency-Key", NewKey());
        var first = await client.PostJsonAsync<PosSaleInput, PosSaleDto>(PosApi + "sales", basket);
        Assert.Equal(first.Id, (await client.PostJsonAsync<PosSaleInput, PosSaleDto>(PosApi + "sales", basket)).Id);
        client.DefaultRequestHeaders.Remove("Idempotency-Key");
        Assert.Equal(1, (await client.GetJsonAsync<PageResult<PosSaleListItem>>(PosApi + "sales")).Total);
        using (var pdf = await client.GetAsync(At($"{PosApi}sales/{first.Id}/receipt.pdf")))
        {
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));
        }

        var back = await client.PostJsonAsync<PosCancelInput, PosSaleDto>($"{PosApi}sales/{first.Id}/cancel", new PosCancelInput("Falsch"));
        Assert.Equal((TillSaleKind.Cancellation, first.Id), (back.Kind, back.OriginalId));
        Assert.Equal(first.Id, (await client.GetJsonAsync<PosSaleDto>($"{PosApi}sales/{first.Id}")).Id);
        Assert.Equal(110m, (await client.PostJsonAsync<PosCashInput, PosShiftDto>($"{PosApi}shifts/{shift.Id}/cash-movements", new PosCashInput(CashMoveKind.Deposit, 10m, "Wechselgeld"))).ExpectedCash);
        var report = await client.PostJsonAsync<PosCloseInput, PosShiftReportDto>($"{PosApi}shifts/{shift.Id}/close", new PosCloseInput(110m));
        Assert.Equal((1L, 0m), (report.Shift.ClosingNumber, report.Shift.Difference));
        Assert.Equal(TillShiftState.Closed, (await client.GetJsonAsync<PosShiftReportDto>($"{PosApi}shifts/{shift.Id}/report")).Shift.State);
        Assert.Equal(1, (await client.GetJsonAsync<PageResult<PosShiftDto>>(PosApi + "shifts")).Total);
        client.DefaultRequestHeaders.Add("Idempotency-Key", NewKey());
        using var closed = await client.PostJsonAsync(PosApi + "sales", basket);
        await closed.ProblemAsync(HttpStatusCode.Conflict, "no_open_shift");
    }

    [DatabaseFact]
    public async Task Without_the_right_the_answer_is_403_and_nothing_happens()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var sale = await app.SellAsync(admin, till, item, 11.90m);
        var company = admin.CompanyId!.Value;
        using (var nobody = app.ClientAs(TestActors.Person(company, "items.read")))
        {
            foreach (var address in new[] { "registers", $"registers/{till.Id}", $"registers/{till.Id}/keys", "shifts", $"shifts/{shift.Id}", $"shifts/{shift.Id}/report", "sales", $"sales/{sale.Id}", $"sales/{sale.Id}/receipt.pdf" })
            {
                using var response = await nobody.GetAsync(At(PosApi + address));
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            foreach (var page in new[]
            {
                "/pos", "/pos/Sales", "/pos/Sales/Details?id=" + sale.Id, "/pos/Sales/Cancel?id=" + sale.Id, "/pos/Shifts", "/pos/Shifts/Details?id=" + shift.Id, "/pos/Shifts/Cash?id=" + shift.Id,
                "/pos/Shifts/Close?id=" + shift.Id, "/pos/Registers", "/pos/Registers/Edit?id=" + till.Id, "/pos/Registers/Key?register=" + till.Id,
            })
            {
                using var response = await nobody.GetAsync(At(page));
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, page);
            }
        }

        using (var reader = app.ClientAs(TestActors.Person(company, PosRights.Read)))
        {
            reader.DefaultRequestHeaders.Add("Idempotency-Key", NewKey());
            (string Address, object Body)[] posts =
            [
                ("sales", Basket(till, [Line(item)], Cash(11.90m))), ("sales/quote", Basket(till, [Line(item)])), ($"sales/{sale.Id}/cancel", new PosCancelInput("x")),
                ($"registers/{till.Id}/shifts", new PosOpenInput(0m)), ($"shifts/{shift.Id}/cash-movements", new PosCashInput(CashMoveKind.Deposit, 1m, "x")), ($"shifts/{shift.Id}/close", new PosCloseInput(0m)),
            ];
            foreach (var (address, body) in posts)
            {
                using var response = await reader.PostJsonAsync(PosApi + address, body);
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }
        }

        // tills and what a shift took in are for whoever may read, not for everybody who sells
        using (var seller = app.ClientAs(TestActors.Person(company, PosRights.Sell)))
        {
            foreach (var address in new[] { "registers", $"registers/{till.Id}", $"registers/{till.Id}/keys", $"shifts/{shift.Id}" })
            {
                using var response = await seller.GetAsync(At(PosApi + address));
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }
        }

        // who cancels has to sell as well: the money goes out of a drawer
        using var half = app.ClientAs(TestActors.Person(company, PosRights.Read, PosRights.Cancel));
        using var refused = await half.PostJsonAsync($"{PosApi}sales/{sale.Id}/cancel", new PosCancelInput("x"));
        await refused.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(1, await app.CountAsync(admin, "pos.\"Sale\""));
    }

    [DatabaseFact]
    public async Task Another_company_finds_nothing()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var sale = await app.SellAsync(admin, till, await app.ItemAsync(admin, "Kabel", 11.90m), 11.90m);
        var (stranger, _, _) = await app.OpenAsync();
        using var client = app.ClientAs(stranger);
        foreach (var address in new[] { $"registers/{till.Id}", $"shifts/{shift.Id}", $"shifts/{shift.Id}/report", $"sales/{sale.Id}", $"sales/{sale.Id}/receipt.pdf" })
        {
            using var response = await client.GetAsync(At(PosApi + address));
            await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        using var cancel = await client.PostJsonAsync($"{PosApi}sales/{sale.Id}/cancel", new PosCancelInput("x"));
        await cancel.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        using var close = await client.PostJsonAsync($"{PosApi}shifts/{shift.Id}/close", new PosCloseInput(1m));
        await close.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        Assert.Equal(0, (await client.GetJsonAsync<PageResult<PosSaleListItem>>(PosApi + "sales")).Total);
    }

    [DatabaseFact]
    public async Task While_the_module_is_off_the_answer_is_404()
    {
        var (admin, _) = await app.TillAsync();
        await app.SwitchAsync(admin, ModuleIds.Pos, false);
        using var client = app.ClientAs(admin);
        using var response = await client.GetAsync(At(PosApi + "registers"));
        await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
        using var page = await client.GetAsync(At("/pos"));
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }
}
