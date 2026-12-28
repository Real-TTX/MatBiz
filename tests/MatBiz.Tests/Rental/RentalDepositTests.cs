using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Rental.RentalFactory;

namespace MatBiz.Tests.Rental;

/// <summary>The deposit (E-12): what came, went back and is kept adds up, and what is kept goes on an invoice only with the tax case somebody chose.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalDepositTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task What_came_is_refunded_or_retained_with_a_reason()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var draft = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        Assert.Equal(("deposit_not_now", nameof(DepositInput.Kind)), await RefusalAsync(() => app.DepositAsync(admin, draft, RentalDepositKind.Received, 300m)));
        await app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id));
        await app.DepositAsync(admin, draft, RentalDepositKind.Received, 300m);

        // nothing was handed out, so nothing can be broken
        Assert.Equal("deposit_not_now", await CodeAsync(() => app.DepositAsync(admin, draft, RentalDepositKind.Retained, 10m, "Riss")));
        await app.HandOutAsync(admin, draft);
        await app.ReturnAsync(admin, draft);
        Assert.Equal(("reason_required", nameof(DepositInput.Reason)), await RefusalAsync(() => app.DepositAsync(admin, draft, RentalDepositKind.Retained, 80m, "  ")));
        Assert.Equal(220m, (await app.DepositAsync(admin, draft, RentalDepositKind.Retained, 80m, "Riss im Dach")).HeldDeposit);
        Assert.Equal(("deposit_balance", nameof(DepositInput.Amount)), await RefusalAsync(() => app.DepositAsync(admin, draft, RentalDepositKind.Refunded, 220.01m)));
        Assert.Equal("deposit_open", await CodeAsync(() => app.ContractsAsync(admin, c => c.CloseAsync(draft.Id, waiveRent: true))));
        var done = await app.DepositAsync(admin, draft, RentalDepositKind.Refunded, 220m);
        Assert.Equal((0m, 3), (done.HeldDeposit, done.Deposits.Count));

        // without the right entry before it nothing is taken back
        var received = done.Deposits.Single(d => d.Kind == RentalDepositKind.Received);
        Assert.Equal("deposit_balance", await CodeAsync(() => app.ContractsAsync(admin, c => c.RemoveDepositAsync(draft.Id, received.Id))));
        Assert.Equal(RentalStatus.Closed, (await app.ContractsAsync(admin, c => c.CloseAsync(draft.Id, waiveRent: true))).Status);
        Assert.Equal("contract_closed", await CodeAsync(() => app.ContractsAsync(admin, c => c.RemoveDepositAsync(draft.Id, received.Id))));
    }

    [DatabaseFact]
    public async Task The_same_entry_is_booked_once_and_two_refunds_at_once_never_give_back_more()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        var received = new DepositInput { Id = Guid.CreateVersion7(), Kind = RentalDepositKind.Received, Amount = 100m };
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.ContractsAsync(admin, c => c.AddDepositAsync(contract.Id, received))));
        Assert.Equal((100m, 1), Of(await app.NowAsync(admin, contract)));
        var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CodeAsync(() => app.DepositAsync(admin, contract, RentalDepositKind.Refunded, 100m))));
        Assert.Equal((1, 3), (codes.Count(c => c is null), codes.Count(c => c == "deposit_balance")));
        Assert.Equal((0m, 2), Of(await app.NowAsync(admin, contract)));

        static (decimal, int) Of(RentalContractDto dto) => (dto.HeldDeposit, dto.Deposits.Count);
    }

    [DatabaseFact]
    public async Task What_is_retained_goes_on_the_next_invoice_with_the_chosen_tax_case()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 200m);
        await app.ReturnAsync(admin, contract);
        Assert.Contains("taxable", await app.ContractsAsync(admin, c => c.RetainedTaxCasesAsync()));
        Assert.Equal(("tax_case", nameof(DepositInput.InvoiceTaxCase)), await RefusalAsync(() => app.DepositAsync(admin, contract, RentalDepositKind.Retained, 119m, "Riss", "erfunden")));

        // one that stays off the invoice, and one that goes along: exactly its amount with the tax inside
        await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 11m, "Fleck");
        var kept = (await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 119m, "Riss", "taxable")).Deposits.Single(d => d.Amount == 119m);
        var preview = await app.BillingAsync(admin, b => b.PreviewAsync(contract.Id));
        Assert.Equal((50m, 119m), (preview.Amount, preview.Retained));
        var billed = await app.BillAsync(admin, contract);
        var invoice = await app.GetAsync(admin, billed.InvoiceId);
        Assert.Equal([50m, 100m], invoice.Lines.Select(l => l.UnitPrice));
        Assert.Equal((178.5m, "Riss"), (invoice.Totals.Gross, invoice.Lines[1].Description));
        Assert.Equal("deposit_billed", await CodeAsync(() => app.ContractsAsync(admin, c => c.RemoveDepositAsync(contract.Id, kept.Id))));
        Assert.Equal("deposit_billed", await CodeAsync(() => app.ContractsAsync(admin, c => c.SetRetainedInvoiceAsync(contract.Id, kept.Id, null))));
        Assert.True((await app.BillAsync(admin, contract)).Existing);

        // the draft goes, and both wait again
        await app.DeleteDraftAsync(admin, billed.InvoiceId);
        await app.DispatchAsync();
        Assert.False((await app.NowAsync(admin, contract)).Deposits.Single(d => d.Id == kept.Id).IsBilled);
        Assert.Equal(178.5m, (await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId)).Totals.Gross);
    }

    [DatabaseFact]
    public async Task Something_retained_later_makes_an_invoice_of_its_own()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 0, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.DepositAsync(admin, contract, RentalDepositKind.Received, 200m);
        await app.ReturnAsync(admin, contract);
        await app.IssueAsync(admin, await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId));
        await app.DispatchAsync();
        var kept = (await app.DepositAsync(admin, contract, RentalDepositKind.Retained, 200m, "Verschmutzt")).Deposits.Single(d => d.Kind == RentalDepositKind.Retained);
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, contract)));
        await app.ContractsAsync(admin, c => c.SetRetainedInvoiceAsync(contract.Id, kept.Id, "taxable"));
        Assert.Equal("unbilled", await CodeAsync(() => app.ContractsAsync(admin, c => c.CloseAsync(contract.Id))));
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal((200m, contract.Number, (DateOnly?)Today), (invoice.Totals.Gross, invoice.Reference, invoice.SupplyDate));
        Assert.Equal(RentalStatus.Closed, (await app.ContractsAsync(admin, c => c.CloseAsync(contract.Id))).Status);
    }

    [DatabaseFact]
    public async Task A_unit_without_a_deposit_leaves_the_sum_open()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.ReservedAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { Deposit = null }));
        Assert.Null(contract.SuggestedDeposit);
        await app.ConfigureAsync(company, (MatBiz.Rental.RentalModule.DepositRequiredKey, "true"));
        Assert.Equal("deposit_missing", await CodeAsync(() => app.HandOutAsync(admin, contract)));

        // agreed is that there is none
        await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { AgreedDeposit = 0m }, contract.Id));
        Assert.Equal(RentalStatus.Out, (await app.HandOutAsync(admin, contract)).Status);
    }
}
