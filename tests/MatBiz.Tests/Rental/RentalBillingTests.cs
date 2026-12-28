using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Rental;
using MatBiz.Rental;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Rental;

/// <summary>The rent on invoices (E-12): every day once, none forgotten, whatever happens to the drafts, the invoices and the days of the contract.</summary>
[Collection(RentalCollection.Name)]
public sealed class RentalBillingTests(RentalFactory app)
{
    [DatabaseFact]
    public async Task A_period_is_billed_once()
    {
        // ten weeks, every month: 15 June to 23 August
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 69, RentalCycle.Monthly, await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { WeekPrice = null, MonthPrice = null, DayPrice = 9.99m }));
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, contract)));
        var made = new List<Guid>();
        foreach (var day in new[] { 30, 61, 70 })
        {
            app.GoTo(Today.AddDays(day));
            var run = await app.BillAsync(admin, contract);
            Assert.False(run.Existing);
            made.Add(run.InvoiceId);

            // and at once again: the draft is there
            Assert.Equal((true, run.InvoiceId), Of(await app.BillAsync(admin, contract)));
        }

        var now = await app.NowAsync(admin, contract);
        var drafts = new List<Contracts.Documents.DocumentDto>();
        foreach (var id in made)
        {
            drafts.Add(await app.GetAsync(admin, id));
        }

        Assert.Equal((3, 3), (made.Distinct().Count(), (await app.InvoicesAsync(admin)).Count));
        Assert.Equal(now.Rent, drafts.Sum(d => d.Totals.Net));
        Assert.Equal((0m, (DateOnly?)Today.AddDays(69)), (now.Unbilled, now.BilledUntil));
        Assert.All(drafts, d => Assert.Equal(contract.Number, d.Reference));
        Assert.Equal([(Today, new DateOnly(2026, 7, 14)), (new DateOnly(2026, 7, 15), new DateOnly(2026, 8, 14)), (new DateOnly(2026, 8, 15), new DateOnly(2026, 8, 23))], drafts.Select(d => (d.SupplyDate!.Value, d.SupplyDateTo!.Value)));
        Assert.Contains("Mietzeit: 15.06.2026 bis 14.07.2026 (30 Tage)", drafts[0].Lines[0].Description, StringComparison.Ordinal);
        foreach (var line in now.Lines)
        {
            // no day twice and none left out
            var days = now.Billings.Where(b => b.LineId == line.Id).SelectMany(b => Enumerable.Range(b.FromDate.DayNumber, b.ToDate.DayNumber - b.FromDate.DayNumber + 1)).ToList();
            Assert.Equal((70, 70), (days.Count, days.Distinct().Count()));
        }

        // a draft that goes frees its days, and only those
        await app.DeleteDraftAsync(admin, made[1]);
        await app.DispatchAsync();
        Assert.Equal(drafts[1].Totals.Net, (await app.NowAsync(admin, contract)).Unbilled);
        var again = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal((drafts[1].Totals.Net, drafts[1].SupplyDate, drafts[1].SupplyDateTo), (again.Totals.Net, again.SupplyDate, again.SupplyDateTo));

        static (bool, Guid) Of(RentalBillResultDto result) => (result.Existing, result.InvoiceId);
    }

    [DatabaseFact]
    public async Task Two_people_at_once_make_one_draft()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.BillAsync(admin, contract)));
        Assert.Single(results.Select(r => r.InvoiceId).Distinct());
        Assert.Single(results, r => !r.Existing);
        Assert.Single(await app.InvoicesAsync(admin));
    }

    [DatabaseFact]
    public async Task A_cancelled_invoice_frees_its_days_and_a_copy_bills_and_frees_nothing()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        var billed = await app.BillAsync(admin, contract);
        var issued = await app.IssueAsync(admin, await app.GetAsync(admin, billed.InvoiceId));
        await app.DispatchAsync();
        await app.ContractsAsync(admin, c => c.CloseAsync(contract.Id));
        Assert.Equal(issued.Number, Assert.Single((await app.NowAsync(admin, contract)).Billings).InvoiceNumber);

        // a copy goes: the invoice still stands
        var copy = await app.CopyAsync(admin, billed.InvoiceId);
        await app.DeleteDraftAsync(admin, copy.Id);
        await app.DispatchAsync();
        Assert.Equal((RentalStatus.Closed, 0m), Of(await app.NowAsync(admin, contract)));

        // the invoice is taken back: the contract is open again
        await app.CancelAsync(admin, billed.InvoiceId);
        await app.DispatchAsync();
        Assert.Equal((RentalStatus.Returned, 150m), Of(await app.NowAsync(admin, contract)));

        // somebody wrote a copy of it instead: billing asks first
        var instead = await app.CopyAsync(admin, billed.InvoiceId);
        Assert.Equal("invoice_exists", await CodeAsync(() => app.BillAsync(admin, contract)));
        await app.IssueAsync(admin, instead);
        await app.DispatchAsync();
        Assert.Equal("invoice_exists", await CodeAsync(() => app.BillAsync(admin, contract)));
        Assert.Equal(150m, (await app.NowAsync(admin, contract)).Unbilled);
        Assert.False((await app.BillAsync(admin, contract, again: true)).Existing);

        static (RentalStatus, decimal) Of(RentalContractDto dto) => (dto.Status, dto.Unbilled);
    }

    [DatabaseFact]
    public async Task A_credit_over_a_part_frees_nothing()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 2, RentalCycle.AtEnd, await app.UnitAsync(admin), await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        var billed = await app.BillAsync(admin, contract);
        var issued = await app.IssueAsync(admin, await app.GetAsync(admin, billed.InvoiceId));
        await app.IssueAsync(admin, await app.CreditAsync(admin, issued, 1m));
        await app.DispatchAsync();
        Assert.Equal(0m, (await app.NowAsync(admin, contract)).Unbilled);
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, contract)));
    }

    [DatabaseFact]
    public async Task A_contract_that_became_longer_or_shorter_is_billed_exactly()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var (longer, shorter) = (await app.OutAsync(admin, 9, RentalCycle.Weekly, await app.UnitAsync(admin)), await app.OutAsync(admin, 20, RentalCycle.Weekly, await app.UnitAsync(admin)));
        app.GoTo(Today.AddDays(7));
        await app.BillAsync(admin, longer);
        await app.BillAsync(admin, shorter);

        // five days more: 15 days cost two weeks and a day, one week is billed
        var line = longer.Lines[0];
        await app.ContractsAsync(admin, c => c.ChangeLineAsync(longer.Id, line.Id, new RentalLineInput { UnitId = line.UnitId, ToDate = Today.AddDays(14) }));
        app.GoTo(Today.AddDays(14));
        await app.ReturnAsync(admin, longer);
        await app.BillAsync(admin, longer);
        Assert.Equal((450m, 0m, 450m), await TotalsAsync(longer));

        // what is billed is not taken back by a return: the invoice comes first
        Assert.Equal("billed_beyond", await CodeAsync(() => app.ReturnAsync(admin, shorter, new ReturnInput { ChargeUntil = Today.AddDays(5) })));
        await app.ReturnAsync(admin, shorter, new ReturnInput { ChargeUntil = Today.AddDays(8) });
        await app.BillAsync(admin, shorter);
        Assert.Equal((300m, 0m, 300m), await TotalsAsync(shorter));

        async Task<(decimal, decimal, decimal)> TotalsAsync(RentalContractDto contract)
        {
            var now = await app.NowAsync(admin, contract);
            return (now.Rent, now.Unbilled, now.Billings.Sum(b => b.Amount));
        }
    }

    [DatabaseFact]
    public async Task Days_that_cost_nothing_more_are_said_on_the_invoice()
    {
        // five days cost a week; the two after them are free
        var (_, admin) = await app.RentalCompanyAsync();
        var (tent, bench) = (await app.UnitAsync(admin), await app.UnitAsync(admin, u => u with { DayPrice = 0m, WeekPrice = null, MonthPrice = null }));
        var contract = await app.OutAsync(admin, 4, RentalCycle.AtEnd, tent, bench);
        await app.ReturnAsync(admin, contract);
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal([200m, 0m], invoice.Lines.Select(l => l.UnitPrice));
        Assert.EndsWith("Ohne Berechnung", invoice.Lines[1].Description, StringComparison.Ordinal);

        // nothing but free days makes no invoice, and the contract can be closed
        var free = await app.OutAsync(admin, 4, RentalCycle.AtEnd, bench);
        await app.ReturnAsync(admin, free);
        Assert.Equal("nothing_to_bill", await CodeAsync(() => app.BillAsync(admin, free)));
        Assert.Equal(RentalStatus.Closed, (await app.ContractsAsync(admin, c => c.CloseAsync(free.Id))).Status);
    }

    [DatabaseFact]
    public async Task Rent_that_is_not_billed_is_given_up_only_when_somebody_says_so()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        Assert.Equal("unbilled", await CodeAsync(() => app.ContractsAsync(admin, c => c.CloseAsync(contract.Id))));
        Assert.Equal(RentalStatus.Closed, (await app.ContractsAsync(admin, c => c.CloseAsync(contract.Id, waiveRent: true))).Status);
    }

    [DatabaseFact]
    public async Task What_happened_while_the_module_was_off_is_made_up_for()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        var billed = await app.BillAsync(admin, contract);
        await app.WhileOffAsync(company, ModuleIds.Rental, async () =>
        {
            await app.DeleteDraftAsync(admin, billed.InvoiceId);
            await app.DispatchAsync();
        });
        Assert.Equal(100m, (await app.NowAsync(admin, contract)).Unbilled);
    }

    [DatabaseFact]
    public async Task Billing_takes_its_right_and_those_of_the_invoices()
    {
        var (company, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        Assert.Equal("forbidden", await CodeAsync(() => app.BillAsync(TestActors.Person(company, RentalModule.Read, RentalModule.Write, RentalModule.Bill), contract)));
        Assert.Equal("forbidden", await CodeAsync(() => app.BillAsync(TestActors.Person(company, RentalModule.Read, RentalModule.ReadInvoices, RentalModule.WriteInvoices), contract)));
        Assert.Empty(await app.InvoicesAsync(admin));

        // whoever may not read invoices hears neither their numbers nor what stands on them
        await app.BillAsync(admin, contract);
        var writer = await app.NowAsync(TestActors.Person(company, RentalModule.Read, RentalModule.Write), contract);
        Assert.Empty(writer.Billings);
        Assert.Equal(0m, writer.Unbilled);
    }

    [DatabaseFact]
    public async Task A_customer_that_is_deleted_meanwhile_is_kept_and_another_one_can_pay()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);

        // the contract names it, although no invoice does yet
        Assert.Equal(ContactRemoval.Locked, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(contract.ContactId)));
        Assert.Equal("contact_locked", await CodeAsync(() => app.BillAsync(admin, contract)));
        using var client = app.ClientAs(admin);
        Assert.Contains("name=\"ContactId\"", await client.AssertPageAsync($"/rental/Contracts/Edit?id={contract.Id}"), StringComparison.Ordinal);
        var next = await app.CustomerAsync(admin, c => c with { Name = "Nachfolger GmbH" });
        await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = next }, contract.Id));
        Assert.Equal(next, (await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId)).ContactId);

        // money of a deposit came and went: also a contract that was given up keeps its customer
        var given = await app.ReservedAsync(admin, 5, 6, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.DepositAsync(admin, given, RentalDepositKind.Received, 500m);
        await app.DepositAsync(admin, given, RentalDepositKind.Refunded, 500m);
        await app.ContractsAsync(admin, c => c.CancelAsync(given.Id));
        Assert.Equal(ContactRemoval.Locked, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(given.ContactId)));

        // one that only stands in a draft, or in one that was given up, is deleted for good
        var never = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ContractsAsync(admin, c => c.CancelAsync(never.Id));
        Assert.Equal(ContactRemoval.Deleted, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(never.ContactId)));
        var draft = await app.DraftAsync(admin, 0, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        Assert.Equal(ContactRemoval.Deleted, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(draft.ContactId)));
        Assert.Equal("contact_locked", await CodeAsync(() => app.ContractsAsync(admin, c => c.ReserveAsync(draft.Id))));
    }

    [DatabaseFact]
    public async Task The_prices_are_net_for_every_company()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var contract = await app.OutAsync(admin, 1, RentalCycle.AtEnd, await app.UnitAsync(admin));
        await app.ReturnAsync(admin, contract);
        var taxed = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal((PriceMode.Net, 100m, 119m), (taxed.PriceMode, taxed.Totals.Net, taxed.Totals.Gross));

        // a small business charges no tax: the net price is what the customer pays
        await app.MasterAsync(admin, c => c with { SmallBusiness = true });
        await app.DeleteDraftAsync(admin, taxed.Id);
        var small = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal(("small-business", 100m, 100m), (small.TaxCase, small.Totals.Net, small.Totals.Gross));
    }

    [DatabaseFact]
    public async Task A_customer_abroad_has_the_tax_case_of_a_service()
    {
        var (_, admin) = await app.RentalCompanyAsync();
        var tent = await app.UnitAsync(admin);
        var customer = await app.CustomerAsync(admin, c => c with { Name = "Hotel Alpenblick GmbH", Street = "Herrengasse 3", PostalCode = "8010", City = "Graz", Country = "AT", VatId = "ATU87654321" });
        var contract = await app.ContractsAsync(admin, c => c.SaveAsync(new RentalContractInput { ContactId = customer, FromDate = Today, ToDate = Today, Lines = [new RentalLineInput { UnitId = tent.Id }] }));
        await app.ContractsAsync(admin, c => c.ReserveAsync(contract.Id));
        await app.HandOutAsync(admin, contract);
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, contract)).InvoiceId);
        Assert.Equal(("eu-service", DocumentPhase.Draft, 50m), (invoice.TaxCase, invoice.Phase, invoice.Totals.Gross));
        Assert.Equal(((DateOnly?)Today, null), (invoice.SupplyDate, invoice.SupplyDateTo));
    }
}
