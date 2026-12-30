using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Rental;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Rental;
using MatBiz.Stock.Business;
using MatBiz.Tax.Business;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Rental.RentalFactory;

namespace MatBiz.Tests.Rental;

/// <summary>What the review of the module found (E-12): each rule here was missing or wrong once.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalAfterReviewTests(RentalFactory app)
{
    // ------------------------------------------------------------------------------------------------------------- money

    [DatabaseFact]
    public async Task Sections_with_another_tax_rate_get_an_invoice_of_their_own()
    {
        // ten weeks, every month: the sections end on 14 July with 19 %, and on 14 and 23 August with 20 %
        var (company, admin) = await app.RentalCompanyAsync();
        await RateAsync(company, admin, "DE", 20m, new DateOnly(2026, 8, 1));
        var contract = await app.OutAsync(admin, 69, RentalCycle.Monthly, await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { DayPrice = 0m, WeekPrice = null, MonthPrice = null }));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 120m);
        app.GoTo(Today.AddDays(70));
        await app.ReturnAsync(admin, contract, new ReturnInput { ChargeUntil = Today.AddDays(69) });
        await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 120m, "Riss", "taxable");

        // the page says the sum of the draft, and that something follows; what is kept waits for the last one
        var rent = (await app.NowAsync(admin, contract)).Unbilled;
        var first = await PreviewAsync();
        Assert.Equal((600m, rent - 600m, 0m, 2), (first.Amount, first.Following, first.Retained, first.Sections.Count));
        using var client = app.ClientAs(admin);
        var page = $"/rental/Contracts/Bill?id={contract.Id}";
        Assert.Contains("data-bill-following", await client.AssertPageAsync(page), StringComparison.Ordinal);
        var july = await DraftAsync();
        Assert.Equal((first.Amount, 714m, (DateOnly?)new DateOnly(2026, 7, 14)), (july.Totals.Net, july.Totals.Gross, july.SupplyDateTo));

        // the second one, without a question about the first
        var second = await PreviewAsync();
        Assert.Equal((rent - 600m, 0m, 120m), (second.Amount, second.Following, second.Retained));
        Assert.DoesNotContain("data-bill-following", await client.AssertPageAsync(page), StringComparison.Ordinal);
        var august = await DraftAsync();
        Assert.Equal((second.Amount + 100m, ((second.Amount * 1.2m) + 120m), (DateOnly?)new DateOnly(2026, 7, 15)), (august.Totals.Net, august.Totals.Gross, august.SupplyDate));
        Assert.Equal(0m, (await app.NowAsync(admin, contract)).Unbilled);
        Assert.True((await app.BillAsync(admin, contract)).Existing);

        Task<RentalDueDto> PreviewAsync() => app.BillingAsync(admin, b => b.PreviewAsync(contract.Id));

        async Task<DocumentDto> DraftAsync()
        {
            var run = await app.BillAsync(admin, contract);
            Assert.False(run.Existing);
            return await app.GetAsync(admin, run.InvoiceId);
        }
    }

    [DatabaseFact]
    public async Task Free_days_and_invoices_without_tax_are_not_split_by_a_new_rate()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        await RateAsync(company, admin, "DE", 20m, new DateOnly(2026, 7, 1));

        // the free days are over before the rate changes: they go along with what costs something
        var (bench, tent) = (await app.UnitAsync(admin, u => u with { DayPrice = 0m, WeekPrice = null, MonthPrice = null }), await app.UnitAsync(admin));
        var mixed = await ReservedAsync(await app.CustomerAsync(admin), (bench, 0, 2), (tent, 0, 19));
        app.GoTo(Today);
        await OutAndBackAsync(mixed);
        Assert.Equal(0m, (await app.BillingAsync(admin, b => b.PreviewAsync(mixed.Id))).Following);
        Assert.Equal(2, (await app.GetAsync(admin, (await app.BillAsync(admin, mixed)).InvoiceId)).Lines.Count);

        // a business in another country owes the tax itself, whatever the rate is here
        app.GoTo(Today);
        var customer = await app.CustomerAsync(admin, c => c with { Name = "Hotel Alpenblick GmbH", Street = "Herrengasse 3", PostalCode = "8010", City = "Graz", Country = "AT", VatId = "ATU87654321" });
        var abroad = await ReservedAsync(customer, (await app.UnitAsync(admin), 0, 2), (await app.UnitAsync(admin), 0, 19));
        await OutAndBackAsync(abroad);
        var due = await app.BillingAsync(admin, b => b.PreviewAsync(abroad.Id));
        Assert.Equal((0m, due.Amount), (due.Following, (await app.GetAsync(admin, (await app.BillAsync(admin, abroad)).InvoiceId)).Totals.Gross));

        async Task<RentalContractDto> ReservedAsync(Guid contact, params (RentalUnitDto Unit, int From, int To)[] lines)
        {
            var draft = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput
            {
                ContactId = contact, FromDate = Today, ToDate = Today.AddDays(19), Lines = [.. lines.Select(l => new RentalLineInput { UnitId = l.Unit.Id, FromDate = Today.AddDays(l.From), ToDate = Today.AddDays(l.To) })],
            }));
            return await app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id));
        }

        // the first line comes back in June, the second one in July: their sections end under different rates
        async Task OutAndBackAsync(RentalContractDto contract)
        {
            await app.HandOutAsync(admin, contract);
            app.GoTo(Today.AddDays(3));
            await app.ReturnAsync(admin, contract, new ReturnInput { ChargeUntil = Today.AddDays(2), Lines = [new ReturnLineInput(contract.Lines[0].Id)] });
            app.GoTo(Today.AddDays(20));
            await app.ReturnAsync(admin, contract, new ReturnInput { ChargeUntil = Today.AddDays(19) });
        }
    }

    [DatabaseFact]
    public async Task What_somebody_took_out_of_an_invoice_is_said_and_opened_again_on_purpose_only()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { DayPrice = 30m }));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 119m);
        await app.ReturnAsync(admin, contract);
        await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 119m, "Riss", "taxable");
        var invoice = (await app.BillAsync(admin, contract)).InvoiceId;
        var all = await app.NowAsync(admin, contract);
        Assert.False(all.HasMissing);
        Assert.Equal(all.Revision, (await app.BillingAsync(admin, b => b.ReopenAsync(contract.Id))).Revision);

        // the second unit and what was kept go out of the draft: it counts as billed, and the contract says that it is gone
        await RemoveAsync(invoice, 1, 2);
        await app.DispatchAsync();
        var now = await app.NowAsync(admin, contract);
        Assert.Equal((true, 0m), (now.HasMissing, now.Unbilled));
        Assert.Equal(90m, now.Billings.Single(b => b.IsMissing).Amount);
        Assert.True(now.Deposits.Single(d => d.Kind == RentalDepositKind.Retained).IsMissing);
        var same = await app.BillAsync(admin, contract);
        Assert.Equal((true, invoice), (same.Existing, same.InvoiceId));

        // whoever closes it hears that too, also without a right to the invoices
        var writer = TestActors.Person(company, RentalModule.Read, RentalModule.Write);
        Assert.Equal("unbilled", await CodeAsync(() => app.ContractsAsync(writer, c => c.CloseAsync(contract.Id))));
        var details = $"/rental/Contracts/Details?id={contract.Id}";
        using var theirs = app.ClientAs(writer);
        using var ours = app.ClientAs(admin);
        var seen = await theirs.AssertPageAsync(details);
        Assert.Contains("data-billing-missing", seen, StringComparison.Ordinal);
        Assert.DoesNotContain("data-billing-reopen", seen, StringComparison.Ordinal);
        Assert.Equal("forbidden", await CodeAsync(() => app.BillingAsync(writer, b => b.ReopenAsync(contract.Id))));
        Assert.Contains("data-billing-reopen", await ours.AssertPageAsync(details), StringComparison.Ordinal);

        // on purpose it is open again, and only that; sent twice it changes nothing more
        await Assert.ThrowsAsync<Contracts.BizConflictException>(() => app.BillingAsync(admin, b => b.ReopenAsync(contract.Id, now.Revision - 1)));
        using (var response = await ours.PostFormAsync(details, new Dictionary<string, string> { ["Id"] = contract.Id.ToString(), ["Revision"] = now.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) }, details + "&handler=Reopen"))
        {
            Assert.Equal((HttpStatusCode.Redirect, details), (response.StatusCode, response.Headers.Location!.ToString()));
        }

        var open = await app.NowAsync(admin, contract);
        Assert.Equal((false, 90m, 1), (open.HasMissing, open.Unbilled, open.Billings.Count));
        Assert.Equal(open.Revision, (await app.BillingAsync(admin, b => b.ReopenAsync(contract.Id, now.Revision))).Revision);
        var rest = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal((190m, 2), (rest.Totals.Net, rest.Lines.Count));
        Assert.NotEqual(invoice, rest.Id);
        Assert.Equal((false, 0m), ((await app.NowAsync(admin, contract)).HasMissing, (await app.NowAsync(admin, contract)).Unbilled));

        async Task RemoveAsync(Guid id, params int[] places)
        {
            var draft = await app.GetAsync(admin, id);
            var input = DocumentInputs.From(draft);
            await app.DocsAsync(admin, d => d.UpdateAsync(id, input with { Lines = [.. input.Lines!.Where((_, i) => !places.Contains(i))] }, draft.Revision));
        }
    }

    [DatabaseFact]
    public async Task What_is_kept_comes_to_its_amount_also_with_the_rate_of_another_country()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        await RateAsync(company, admin, "HU", 27m, new DateOnly(2026, 1, 1));
        var customer = await app.CustomerAsync(admin, c => c with { Name = "Vendeg Kft", Street = "Fo utca 1", PostalCode = "1011", City = "Budapest", Country = "HU" });
        var free = await app.UnitAsync(admin, u => u with { DayPrice = 0m, WeekPrice = null, MonthPrice = null });
        var contract = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = customer, FromDate = Today, ToDate = Today, Lines = [new RentalLineInput { UnitId = free.Id }] }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(contract.Id));
        await app.HandOutAsync(admin, contract);
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 100m);
        await app.ReturnAsync(admin, contract);
        await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 100m, "Riss", "oss");
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal((78.74m, 100m), (invoice.Totals.Net, invoice.Totals.Gross));
    }

    // ------------------------------------------------------------------------------------------------------------- the stock

    [DatabaseFact]
    public Task An_article_that_was_deleted_before_the_hand_out_holds_up_no_other_line() => GoneAsync(beforeTheHandOut: true);

    [DatabaseFact]
    public Task An_article_that_was_deleted_while_it_was_out_holds_up_no_other_line() => GoneAsync(beforeTheHandOut: false);

    private async Task GoneAsync(bool beforeTheHandOut)
    {
        var (company, admin) = await app.RentalCompanyAsync(stock: true);
        var (gone, goods) = (await app.GoodsAsync(admin, 5m), await app.GoodsAsync(admin, 5m));
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin, u => u with { ItemId = gone.Id }), await app.UnitAsync(admin, u => u with { ItemId = goods.Id }));
        if (beforeTheHandOut)
        {
            await DeleteAsync();
        }

        await app.HandOutAsync(admin, contract);
        Assert.Equal(4m, await app.OnHandAsync(admin, goods));
        if (!beforeTheHandOut)
        {
            await DeleteAsync();
        }

        await app.ReturnAsync(admin, contract);
        Assert.Equal(5m, await app.OnHandAsync(admin, goods));
        Assert.Equal([-1m, 1m], await app.MovementsAsync(admin, goods));

        // and nothing is left for the job to try for ever
        Assert.Equal(0, await app.DbAsync(admin, db => db.RentalLine.CountAsync(l => l.StockOutDate == null || l.StockInDate == null)));
        await app.JobAsync(company);

        Task DeleteAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().DeleteAsync(gone.Id));
    }

    [DatabaseFact]
    public async Task What_comes_back_brings_its_own_serial_number()
    {
        var (company, admin) = await app.RentalCompanyAsync(stock: true);
        await app.SwitchAsync(company, ModuleIds.Tracking, true);
        var item = await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Lautsprecher", SalesPrice = 100m, TracksStock = true }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<TrackingSetupService>().SetAsync(item.Id, new TrackingSetupInput(TrackingMode.Serial, false)));
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput
        {
            ItemId = item.Id, Quantity = 4m, Extensions = new Dictionary<string, JsonElement> { [TrackingNames.Numbers] = JsonSerializer.SerializeToElement(new { serials = "SN-1\nSN-2\nSN-3\nSN-4" }) },
        }));
        await app.DispatchAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin, u => u with { ItemId = item.Id }), await app.UnitAsync(admin, u => u with { ItemId = item.Id }));
        var pair = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd);
        var two = await app.UnitAsync(admin, u => u with { ItemId = item.Id, Quantity = 2 });
        await app.ContractsAsync(admin, c => c.AddLineAsync(pair.Id, new RentalLineInput { UnitId = two.Id, Quantity = 2 }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(pair.Id));
        await app.DispatchAsync();

        // somebody names what left: line one has SN-1, line two SN-2
        var open = (await AssignmentsAsync(a => a.OpenAsync(item.Id))).Items;
        Assert.Equal(2, open.Count);
        var order = await app.AsAsync(admin, async sp => (await sp.GetRequiredService<StockService>().MovementsAsync(Contracts.Lists.ListRequest.Default, item.Id)).Items.Where(m => m.ReferenceId == contract.Id).Select(m => m.Id).Reverse().ToList());
        await AssignmentsAsync(a => a.AssignAsync(order[0], new AssignmentInput { Serials = ["SN-1"] }));
        await AssignmentsAsync(a => a.AssignAsync(order[1], new AssignmentInput { Serials = ["SN-2"] }));

        // the second comes back first
        await app.ReturnAsync(admin, contract, new ReturnInput { Lines = [new ReturnLineInput(contract.Lines[1].Id)] });
        await app.DispatchAsync();
        Assert.Equal((SerialStatus.Out, SerialStatus.InStock), (await StatusAsync("SN-1"), await StatusAsync("SN-2")));

        // of two that left together one is missing: both are taken back, and one waits for its number
        await app.HandOutAsync(admin, pair);
        await app.DispatchAsync();
        var both = Assert.Single((await AssignmentsAsync(a => a.OpenAsync(item.Id))).Items);
        await AssignmentsAsync(a => a.AssignAsync(both.MovementId, new AssignmentInput { Serials = ["SN-3", "SN-4"] }));
        await app.ReturnAsync(admin, pair, new ReturnInput { Lines = [new ReturnLineInput((await app.NowAsync(admin, pair)).Lines[0].Id, RentalReturnState.Missing, 1)] });
        await app.DispatchAsync();
        Assert.Equal((SerialStatus.InStock, SerialStatus.InStock), (await StatusAsync("SN-3"), await StatusAsync("SN-4")));
        var waiting = Assert.Single((await AssignmentsAsync(a => a.OpenAsync(item.Id))).Items);
        await AssignmentsAsync(a => a.AssignAsync(waiting.MovementId, new AssignmentInput { Serials = ["SN-3"] }));
        Assert.Equal((SerialStatus.Out, SerialStatus.InStock), (await StatusAsync("SN-3"), await StatusAsync("SN-4")));

        Task<T> AssignmentsAsync<T>(Func<AssignmentService, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<AssignmentService>()));

        async Task<SerialStatus> StatusAsync(string number) => Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync(number, item.Id))).Status;
    }

    // ------------------------------------------------------------------------------------------------------------- two at once

    [DatabaseFact]
    public async Task The_units_of_a_new_contract_are_held_in_their_order()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (low, high) = (await app.UnitAsync(admin), await app.UnitAsync(admin));
        var contact = await app.CustomerAsync(admin);
        Task<RentalContractDto>? making = null;
        await app.DbAsync(admin, async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM rental.\"RentalUnit\" WHERE \"AppId\" = {low.Id} FOR UPDATE");
            making = Task.Run(() => app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput
            {
                ContactId = contact, FromDate = Today, ToDate = Today, Lines = [new RentalLineInput { UnitId = high.Id }, new RentalLineInput { UnitId = low.Id }],
            })));
            while (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted AND pg_backend_pid() = ANY(pg_blocking_pids(pid))").SingleAsync() == 0)
            {
                Assert.False(making.IsCompleted);
                await Task.Delay(20);
            }

            // it waits for the first unit and holds none behind it, as reserving and handing out do: nobody waits in a circle
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM rental.\"RentalUnit\" WHERE \"AppId\" = {high.Id} FOR UPDATE NOWAIT");
            await transaction.RollbackAsync();
            return true;
        });
        Assert.Equal([high.Id, low.Id], (await making!).Lines.Select(l => l.UnitId));
    }

    // ------------------------------------------------------------------------------------------------------------- held, out, back

    [DatabaseFact]
    public async Task A_piece_that_is_there_goes_out_also_when_another_one_is_late()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var pieces = await app.UnitAsync(admin, u => u with { Quantity = 2 });
        await app.OutAsync(admin, 0, RentalCycle.AtEnd, pieces);
        var (one, two) = (await app.ReservedAsync(admin, 1, 3, RentalCycle.AtEnd, pieces), await app.ReservedAsync(admin, 1, 3, RentalCycle.AtEnd, pieces));
        app.GoTo(Today.AddDays(1));

        // one is late, two are reserved, one is there: whoever comes first gets it, the other one has to wait
        await app.HandOutAsync(admin, one);
        Assert.Equal("not_free", await CodeAsync(() => app.HandOutAsync(admin, two)));

        // a reservation that cannot be kept can still be made shorter; other days have to be free
        var line = two.Lines[0];
        await app.ContractsAsync(admin, c => c.ChangeLineAsync(two.Id, line.Id, new RentalLineInput { UnitId = pieces.Id, ToDate = Today.AddDays(2) }));
        await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { FromDate = Today.AddDays(1), ToDate = Today.AddDays(1) }, two.Id));
        await app.ReservedAsync(admin, 5, 6, RentalCycle.AtEnd, pieces);
        await app.ReservedAsync(admin, 5, 6, RentalCycle.AtEnd, pieces);
        Assert.Equal("not_free", await CodeAsync(() => app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ToDate = Today.AddDays(5) }, two.Id))));
    }

    [DatabaseFact]
    public async Task Two_lines_that_leave_together_and_early_do_not_share_a_piece()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var pieces = await app.UnitAsync(admin, u => u with { Quantity = 2 });
        await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, pieces);
        var contact = await app.CustomerAsync(admin);
        var later = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput
        {
            ContactId = contact,
            FromDate = Today.AddDays(3),
            ToDate = Today.AddDays(8),
            Lines = [new RentalLineInput { UnitId = pieces.Id, ToDate = Today.AddDays(4) }, new RentalLineInput { UnitId = pieces.Id, FromDate = Today.AddDays(6) }],
        }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(later.Id));

        // one of them can leave today, both would take the piece of somebody else
        Assert.Equal("not_free", await CodeAsync(() => app.HandOutAsync(admin, later)));
        await app.HandOutAsync(admin, later, later.Lines[0].Id);
        Assert.Equal("not_free", await CodeAsync(() => app.HandOutAsync(admin, later, later.Lines[1].Id)));
    }

    [DatabaseFact]
    public async Task A_contract_that_starts_later_takes_all_of_its_lines_along()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await MadeAsync((1, 10), (5, 7), (1, 5), (6, 10));
        await app.ContractsAsync(admin, c => c.ReserveAsync(contract.Id));
        Assert.Equal([(11, 20), (15, 17), (11, 15), (16, 20)], await MovedAsync(11, 20));

        // longer or shorter: what starts or ends with the contract follows, what would lie outside is named
        Assert.Equal([(11, 25), (15, 17), (11, 15), (16, 25)], await MovedAsync(11, 25));
        Assert.Equal(("period", nameof(RentalContractInput.ToDate)), await RefusalAsync(() => MovedAsync(11, 16)));
        Assert.Equal(("period", nameof(RentalContractInput.FromDate)), await RefusalAsync(() => MovedAsync(16, 25)));
        Assert.Equal([(11, 25), (15, 17), (11, 15), (16, 25)], Days(await app.NowAsync(admin, contract)));

        async Task<List<(int, int)>> MovedAsync(int from, int to) =>
            Days(await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { FromDate = Today.AddDays(from), ToDate = Today.AddDays(to) }, contract.Id)));

        async Task<RentalContractDto> MadeAsync(params (int From, int To)[] days)
        {
            var lines = new List<RentalLineInput>();
            foreach (var (from, to) in days)
            {
                lines.Add(new RentalLineInput { UnitId = (await app.UnitAsync(admin)).Id, FromDate = Today.AddDays(from), ToDate = Today.AddDays(to) });
            }

            var contact = await app.CustomerAsync(admin);
            return await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = contact, FromDate = Today.AddDays(1), ToDate = Today.AddDays(10), Lines = lines }));
        }

        static List<(int, int)> Days(RentalContractDto dto) => [.. dto.Lines.Select(l => (l.FromDate.DayNumber - Today.DayNumber, l.ToDate.DayNumber - Today.DayNumber))];
    }

    [DatabaseFact]
    public async Task A_line_without_days_has_those_that_were_agreed()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (tent, bench, stage) = (await app.UnitAsync(admin), await app.UnitAsync(admin), await app.UnitAsync(admin));
        var contact = await app.CustomerAsync(admin);
        var made = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput
        {
            ContactId = contact, FromDate = Today, ToDate = Today.AddDays(9), Lines = [new RentalLineInput { UnitId = tent.Id, FromDate = Today.AddDays(2), ToDate = Today.AddDays(4) }, new RentalLineInput { UnitId = bench.Id }],
        }));
        Assert.Equal((Today, Today.AddDays(9)), (made.Lines[1].FromDate, made.Lines[1].ToDate));

        // on the page the agreed days go from line to line, also when the first one has fewer
        var draft = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = contact, FromDate = Today, ToDate = Today.AddDays(9) }));
        await app.ReservedAsync(admin, 8, 9, RentalCycle.AtEnd, stage);
        using var client = app.ClientAs(admin);
        var page = $"/rental/Contracts/Line?id={draft.Id}";
        var form = new Dictionary<string, string> { ["Id"] = draft.Id.ToString(), ["UnitId"] = tent.Id.ToString(), ["Quantity"] = "1", ["FromDate"] = "2026-06-17", ["ToDate"] = "2026-06-19", ["next"] = "true" };
        using var response = await client.PostFormAsync(page, form);
        var next = response.Headers.Location!.ToString();
        Assert.Equal(page + "&from=2026-06-15&to=2026-06-24", next);
        var shown = await client.AssertPageAsync(next);
        Assert.Contains("value=\"2026-06-15\"", shown, StringComparison.Ordinal);
        Assert.Contains("value=\"2026-06-24\"", shown, StringComparison.Ordinal);

        // the next one hands them on, and the picker says what is free on them
        using var again = await client.PostFormAsync(next, new Dictionary<string, string>(form) { ["UnitId"] = bench.Id.ToString() }, next);
        Assert.Equal(next, again.Headers.Location!.ToString());
        var units = JsonDocument.Parse(await client.GetStringAsync(next + "&handler=Units&q=" + stage.Number)).RootElement.GetProperty("items");
        Assert.Equal("Belegt", Assert.Single(units.EnumerateArray()).GetProperty("description").GetString());
    }

    [DatabaseFact]
    public async Task A_cancelled_contract_says_that_the_deposit_goes_back_first()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.ReservedAsync(admin, 1, 2, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 50m);
        var refused = await Assert.ThrowsAsync<Contracts.BizException>(() => app.ContractsAsync(admin, c => c.CancelAsync(contract.Id)));
        Assert.Equal(("deposit_open", "rental.Error.DepositOpen.Refund"), (refused.Code, refused.TextKey));
    }

    // ------------------------------------------------------------------------------------------------------------- the pages

    [DatabaseFact]
    public async Task What_is_not_out_is_not_offered_to_come_back()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.ReservedAsync(admin, 0, 2, RentalCycle.AtEnd, await app.UnitAsync(admin), await app.UnitAsync(admin));
        using var client = app.ClientAs(admin);
        var details = $"/rental/Contracts/Details?id={contract.Id}";
        await app.HandOutAsync(admin, contract, contract.Lines[0].Id);
        Assert.Contains("data-contract-return", await client.AssertPageAsync(details), StringComparison.Ordinal);
        await app.ReturnAsync(admin, contract);

        // one is back, the other one never left: the next step is to hand it out
        var page = await client.AssertPageAsync(details);
        Assert.DoesNotContain("data-contract-return", page, StringComparison.Ordinal);
        Assert.Matches("mat-btn--primary\"[^>]*data-contract-handout", page);
    }

    [DatabaseFact]
    public async Task A_refused_invoice_keeps_the_day_somebody_chose()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 20, RentalCycle.Weekly, await app.UnitAsync(admin));
        app.GoTo(Today.AddDays(15));
        using var client = app.ClientAs(admin);
        var page = $"/rental/Contracts/Bill?id={contract.Id}&until=2026-06-21";
        using var response = await client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = contract.Id.ToString(), ["Until"] = "2026-06-21", ["Revision"] = "1" }, page);
        Assert.Equal((HttpStatusCode.Redirect, page), (response.StatusCode, response.Headers.Location!.ToString()));
        Assert.Empty(await app.InvoicesAsync(admin));
    }

    [DatabaseFact]
    public async Task A_unit_without_a_working_piece_is_blocked_and_not_taken()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (broken, fine) = (await app.UnitAsync(admin, u => u with { Quantity = 3, OutOfService = 3 }), await app.UnitAsync(admin));
        using var client = app.ClientAs(admin);
        var unit = await client.AssertPageAsync($"/rental/Units/Details?id={broken.Id}");
        Assert.Contains("Gesperrt", unit, StringComparison.Ordinal);
        Assert.DoesNotContain("Belegt", unit, StringComparison.Ordinal);
        Assert.Contains("data-blocked", await client.AssertPageAsync("/rental/Calendar"), StringComparison.Ordinal);

        // the filter of the list says the same as its pills
        var blocked = await client.AssertPageAsync("/rental/Units?state=blocked&view=none");
        Assert.Contains(broken.Number, blocked, StringComparison.Ordinal);
        Assert.DoesNotContain(fine.Number, blocked, StringComparison.Ordinal);
        Assert.DoesNotContain(broken.Number, await client.AssertPageAsync("/rental/Units?state=available&view=none"), StringComparison.Ordinal);
        var draft = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd);
        var units = JsonDocument.Parse(await client.GetStringAsync($"/rental/Contracts/Line?id={draft.Id}&handler=Units&q={broken.Number}")).RootElement.GetProperty("items");
        Assert.Equal("Gesperrt", Assert.Single(units.EnumerateArray()).GetProperty("description").GetString());
    }

    [DatabaseFact]
    public async Task The_calendar_stays_on_its_page_and_speaks_of_what_it_shows()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        using var client = app.ClientAs(admin);
        var first = await app.UnitAsync(admin, u => u with { Name = "A" });
        Assert.Contains("In diesem Zeitraum ist nichts vermietet.", await client.AssertPageAsync("/rental/Calendar"), StringComparison.Ordinal);
        for (var i = 0; i < 50; i++)
        {
            await app.UnitAsync(admin);
        }

        // the only unit that is rented out stands on the first page
        await app.OutAsync(admin, 1, RentalCycle.AtEnd, first);
        var page = await client.AssertPageAsync("/rental/Calendar?view=week&from=2026-06-15&page=2");
        Assert.DoesNotContain("In diesem Zeitraum ist nichts vermietet.", page, StringComparison.Ordinal);
        Assert.Contains("Von diesen Mietger\u00e4ten", page, StringComparison.Ordinal);
        foreach (var way in new[] { "view=week&from=2026-06-08&page=2", "view=week&from=2026-06-22&page=2", "view=week&page=2", "view=week&from=2026-06-15&page=2", "view=month&from=2026-06-15&page=2" })
        {
            Assert.Contains("href=\"/rental/Calendar?" + way + "\"", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        }
    }

    /// <summary>A rate of the standard class from a day on, as somebody enters it in the tax settings.</summary>
    private async Task RateAsync(long company, BizActor admin, string country, decimal percent, DateOnly from)
    {
        await app.SwitchAsync(company, ModuleIds.Tax, true);
        await app.AsAsync(admin, sp => sp.GetRequiredService<TaxSettingsService>().SaveRateAsync(new RateInput(country, "standard", percent, from)));
    }
}
