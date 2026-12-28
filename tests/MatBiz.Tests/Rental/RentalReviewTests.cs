using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Audit;
using MatBiz.Rental;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Rental;

/// <summary>What the reviews of other modules asked for (E-12): who sees what, old pages that bill, early hand-outs, and money without tax.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalReviewTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task An_old_page_does_not_bill_what_it_never_showed()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        var back = await app.ReturnAsync(admin, contract);
        Assert.Equal("conflict", await CodeAsync(() => app.BillingAsync(admin, b => b.BillAsync(contract.Id, revision: contract.Revision))));
        Assert.Empty(await app.InvoicesAsync(admin));
        var billed = await app.BillingAsync(admin, b => b.BillAsync(contract.Id, revision: back.Revision));

        // the same page once more: the draft is there, no refusal
        Assert.Equal((billed.InvoiceId, true), Of(await app.BillingAsync(admin, b => b.BillAsync(contract.Id, revision: back.Revision))));

        static (Guid, bool) Of(RentalBillResultDto result) => (result.InvoiceId, result.Existing);
    }

    [DatabaseFact]
    public async Task What_changes_below_a_contract_raises_its_revision_and_stands_once_in_its_history()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        var before = await HistoryAsync();
        var paid = await app.DepositAsync(admin, contract, RentalDepositKind.Received, 50m);
        Assert.True(paid.Revision > contract.Revision);
        Assert.Equal(before + 1, await HistoryAsync());

        Task<int> HistoryAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().CountAsync(new RecordRef(RentalNames.ContractRecord, contract.Id)));
    }

    [DatabaseFact]
    public async Task Return_and_bill_at_once_leave_no_day_out()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        for (var round = 0; round < 4; round++)
        {
            var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin), await app.UnitAsync(admin));
            app.GoTo(Today.AddDays(2));
            await Task.WhenAll(
                CodeAsync(() => app.BillAsync(admin, contract)), CodeAsync(() => app.ReturnAsync(admin, contract)), CodeAsync(() => app.BillAsync(admin, contract)));
            Assert.Equal(RentalStatus.Returned, (await app.NowAsync(admin, contract)).Status);
            await CodeAsync(() => app.BillAsync(admin, contract));
            var now = await app.NowAsync(admin, contract);
            Assert.Equal((300m, 0m, 300m), (now.Rent, now.Unbilled, now.Billings.Sum(b => b.Amount)));
            app.GoTo(Today);
        }
    }

    [DatabaseFact]
    public async Task Counts_and_stock_are_for_those_who_may_know()
    {
        var (company, admin) = await app.RentalCompanyAsync(stock: true);
        var goods = await app.GoodsAsync(admin, 5m);
        var unit = await app.UnitAsync(admin, u => u with { ItemId = goods.Id });
        await app.ReturnAsync(admin, await app.OutAsync(admin, 0, RentalCycle.AtEnd, unit));
        var reader = TestActors.Person(company, RentalModule.Read);
        Assert.Equal((1, 0), ((await app.ContractsAsync(admin, c => c.SummaryAsync())).Due, (await app.ContractsAsync(reader, c => c.SummaryAsync())).Due));
        Assert.Equal(5m, (await app.UnitsAsync(admin, u => u.StockAsync(unit)))!.OnHand);
        Assert.Null(await app.UnitsAsync(reader, u => u.StockAsync(unit)));
        Assert.Equal("forbidden", await CodeAsync(() => app.BillingAsync(reader, b => b.DueAsync())));
        Assert.Equal("forbidden", await CodeAsync(() => app.UnitsAsync(TestActors.Person(company, "contacts.read"), u => u.AvailabilityAsync(Today, Today))));
    }

    [DatabaseFact]
    public async Task What_leaves_earlier_needs_to_be_free_and_costs_from_the_agreed_day()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var soon = await app.ReservedAsync(admin, 2, 3, RentalCycle.AtEnd, tent);
        var before = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, tent);
        Assert.Equal("not_free", await CodeAsync(() => app.HandOutAsync(admin, soon)));
        await app.ContractsAsync(admin, c => c.CancelAsync(before.Id));
        await app.HandOutAsync(admin, soon);
        Assert.Equal(0, await app.FreeAsync(admin, tent, 0, 0));
        app.GoTo(Today.AddDays(3));
        Assert.Equal((Today.AddDays(2), 100m), Of(await app.ReturnAsync(admin, soon)));

        static (DateOnly, decimal) Of(RentalContractDto contract) => (contract.FromDate, contract.Rent);
    }

    [DatabaseFact]
    public async Task A_unit_that_was_blocked_meanwhile_is_not_handed_out()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, tent);
        await app.UnitsAsync(admin, u => u.SaveAsync(new RentalUnitInput { Name = tent.Name, DayPrice = 50m, IsAvailable = false }, tent.Id));
        Assert.Equal("unit_blocked", await CodeAsync(() => app.HandOutAsync(admin, contract)));
        Assert.Equal(RentalStatus.Reserved, (await app.NowAsync(admin, contract)).Status);
    }

    [DatabaseFact]
    public async Task What_a_small_business_keeps_has_no_tax_inside()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        await app.MasterAsync(admin, c => c with { SmallBusiness = true });
        var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 119m);
        await app.ReturnAsync(admin, contract);
        var taxCase = Assert.Single(await app.ContractsAsync(admin, c => c.RetainedTaxCasesAsync()), k => k == "small-business");
        await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 119m, "Riss", taxCase);
        Assert.Equal(169m, (await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId)).Totals.Gross);
    }

    [DatabaseFact]
    public async Task Deposits_and_steps_wait_for_nobody_forever()
    {
        // two contracts with the same units in the other order, handed out, made longer and taken back at once
        var (_, admin) = await app.RentalCompanyAsync();
        var (one, two) = (await app.UnitAsync(admin, u => u with { Quantity = 2 }), await app.UnitAsync(admin, u => u with { Quantity = 2 }));
        var contracts = new[] { await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, one, two), await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, two, one) };
        await Task.WhenAll(contracts.Select(c => app.HandOutAsync(admin, c)));
        await Task.WhenAll(contracts.Select(c => app.ContractsAsync(admin, s => s.ChangeLineAsync(c.Id, c.Lines[0].Id, new RentalLineInput { ToDate = Today.AddDays(3) }))));
        await Task.WhenAll(contracts.Select(c => app.ReturnAsync(admin, c)));
        foreach (var contract in contracts)
        {
            Assert.Equal(RentalStatus.Returned, (await app.NowAsync(admin, contract)).Status);
        }
    }
}
