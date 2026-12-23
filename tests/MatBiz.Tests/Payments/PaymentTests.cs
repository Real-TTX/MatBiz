using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>Payments on the open items: parts, cash discount, several invoices at once, what is left over, and taking back.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PaymentTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task An_invoice_is_paid_in_parts_and_never_more_than_is_open()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.DraftAsync(admin, Line("Lautsprecher", 1m, PaymentsFactory.Net497));
        Assert.Null(await app.ItemsAsync(admin, i => i.ForDocumentAsync(draft.Id)));
        Assert.Equal("item_not_found", await CodeAsync(() => app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 1m, Allocations = [new AllocationInput(draft.Id, 1m)] }))));

        var invoice = await app.IssueAsync(admin, draft);
        Assert.Equal(497.40m, invoice.Totals.Payable);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        Assert.Equal((497.40m, 497.40m, SettlementState.Open, invoice.Number), (item.Amount, item.Open, item.State, item.DocumentNumber));

        await app.PayAsync(admin, invoice.Id, 200m);
        var part = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((297.40m, SettlementState.Partial, InvoiceStates.PartiallyPaid), (part.Open, part.Item.State, (await app.GetAsync(admin, invoice.Id)).State));

        Assert.Equal("exceeds_open", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 300m)));
        foreach (var wrong in new[] { 0m, -5m, 1.005m })
        {
            Assert.Equal("invalid_amount", await CodeAsync(() => app.PayAsync(admin, invoice.Id, wrong)));
        }

        Assert.Equal(297.40m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        await app.PayAsync(admin, invoice.Id, 297.40m);
        var paid = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((0m, SettlementState.Settled, InvoiceStates.Paid), (paid.Open, paid.Item.State, (await app.GetAsync(admin, invoice.Id)).State));
        Assert.Equal("nothing_open", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 0.01m)));
        Assert.Equal(2, paid.Bookings.Count);
    }

    [DatabaseFact]
    public async Task A_payment_within_the_discount_period_settles_the_item_with_discount()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await DiscountedAsync(admin); // 238.00, 2 % within 10 days
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        Assert.Equal((2m, Today.AddDays(5)), (item.DiscountPercent, item.DiscountUntil));

        // what is proposed: the whole rest less the discount; a little less than is open is the discount too
        var proposal = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(null, null, Today, [item.Id])));
        Assert.Equal((233.24m, 4.76m, 0m), (proposal.Amount, proposal.Items[0].Discount, proposal.Rest));

        // never booked by itself: without the discount passed on, 233.24 is a part payment
        var part = await app.PayAsync(admin, invoice.Id, 233.24m);
        Assert.Equal(4.76m, (await app.ItemOfAsync(admin, invoice.Id)).Open);
        await app.PayAsync(admin, p => p.ReverseAsync(part.Id, new ReverseInput("Ohne Skonto")));

        // refused: more than allowed, not the whole rest, too late
        Assert.Equal("discount_too_high", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 233m, 5m)));
        Assert.Equal("discount_rest", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 200m, 4m)));
        var paid = await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m);
        var settled = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((0m, 233.24m, 4.76m, InvoiceStates.Paid), (settled.Open, settled.Item.Paid, settled.Item.Discount, (await app.GetAsync(admin, invoice.Id)).State));

        // the discount lowers net and tax
        var discount = Assert.Single(paid.Allocations, a => a.Kind == AllocationKind.CashDiscount);
        Assert.Equal((19m, 4m, 0.76m, 4.76m), (discount.Taxes[0].Percent, discount.Taxes[0].Net, discount.Taxes[0].Tax, discount.Taxes[0].Gross));

        // too late by a day, and with a day of grace not
        var late = await app.InvoiceForAsync(admin, invoice.ContactId!.Value, i => i with { DocumentDate = Today.AddDays(-11), CashDiscountPercent = 2m, CashDiscountDays = 10 });
        Assert.Equal("discount_late", await CodeAsync(() => app.PayAsync(admin, late.Id, 233.24m, 4.76m)));
        Assert.Equal(238m, (await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(invoice.ContactId, null, Today)))).Amount);
        await app.SetPaymentsAsync(company, (PaymentsModule.GraceDaysKey, "1"));
        await app.PayAsync(admin, late.Id, 233.24m, 4.76m);
        Assert.Equal(0m, (await app.AgreeAsync(admin, late.Id)).Open);
    }

    [DatabaseFact]
    public async Task One_payment_settles_several_invoices()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var newer = await app.InvoiceForAsync(admin, contact, i => i with { DocumentDate = Today.AddDays(-20) }); // 238.00
        var older = await app.InvoiceForAsync(admin, contact, i => i with { DocumentDate = Today.AddDays(-40) }, Line("Kabel", 1m, 100m)); // 119.00
        var third = await app.InvoiceForAsync(admin, contact, null);
        await app.DispatchAsync();

        // the oldest due first, the rest stays open
        var proposal = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(contact, 300m)));
        Assert.Equal(
            [(older.Id, 119m), (newer.Id, 181m), (third.Id, 0m)],
            proposal.Items.Select(i => (i.Item.DocumentAppId, i.Amount)));
        var payment = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 300m, Method = "transfer", Reference = "Sammler", Allocations = proposal.ToAllocations() }));
        Assert.Equal((2, 0m, contact), (payment.Allocations.Count, payment.Unallocated, payment.ContactAppId));
        Assert.Equal(0m, (await app.AgreeAsync(admin, older.Id)).Open);
        Assert.Equal(57m, (await app.AgreeAsync(admin, newer.Id)).Open);
        Assert.Equal(238m, (await app.AgreeAsync(admin, third.Id)).Open);

        // only invoices of one contact, each once, and never more than the payment
        var stranger = await app.InvoiceAsync(admin);
        var foreign = (await app.ItemOfAsync(admin, stranger.Id)).Item.Id;
        var own = (await app.ItemOfAsync(admin, third.Id)).Item.Id;
        async Task<string?> RecordAsync(decimal amount, params AllocationInput[] allocations) =>
            await CodeAsync(() => app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = amount, Allocations = allocations })));
        Assert.Equal("contact_mismatch", await RecordAsync(20m, new AllocationInput(own, 10m), new AllocationInput(foreign, 10m)));
        Assert.Equal("invalid", await RecordAsync(20m, new AllocationInput(own, 10m), new AllocationInput(own, 10m)));
        Assert.Equal("exceeds_payment", await RecordAsync(9m, new AllocationInput(own, 10m)));
        Assert.Equal("contact_required", await RecordAsync(9m));
        Assert.Equal("unknown_method", await CodeAsync(() => app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 1m, Method = "gold", ContactId = contact }))));
        Assert.Equal("date_future", await CodeAsync(() => app.PayAsync(admin, third.Id, 1m, 0m, Today.AddDays(1))));
    }

    [DatabaseFact]
    public async Task What_is_paid_too_much_waits_at_the_payment_until_it_is_used_or_given_back()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, contact, null);
        var item = (await app.ItemOfAsync(admin, first.Id)).Item.Id;
        var payment = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 400m, Allocations = [new AllocationInput(item, 238m)] }));
        Assert.Equal((162m, true), (payment.Unallocated, payment.CanReverse));
        Assert.Equal((0m, 162m), (await SumAsync(admin, s => s.Receivable), await SumAsync(admin, s => s.Unallocated)));

        // the next invoice takes a part of it, a refund the rest
        var second = await app.InvoiceForAsync(admin, contact, null, Line("Kabel", 1m, 100m)); // 119.00
        var next = (await app.ItemOfAsync(admin, second.Id)).Item.Id;
        Assert.Equal("exceeds_payment", await CodeAsync(() => app.PayAsync(admin, p => p.AllocateAsync(payment.Id, new AllocateInput([new AllocationInput(next, 200m)])))));
        var used = await app.PayAsync(admin, p => p.AllocateAsync(payment.Id, new AllocateInput([new AllocationInput(next, 119m)])));
        Assert.Equal((PaymentKind.Allocation, 0m, payment.Id), (used.Kind, used.Amount, used.OriginId));
        Assert.Equal(0m, (await app.AgreeAsync(admin, second.Id)).Open);
        Assert.Equal("exceeds_payment", await CodeAsync(() => app.PayAsync(admin, p => p.RefundAsync(new RefundInput { PaymentId = payment.Id, Amount = 43.01m }))));
        var refund = await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { PaymentId = payment.Id }));
        Assert.Equal((-43m, PaymentKind.Refund), (refund.Amount, refund.Kind));
        Assert.Equal(0m, (await app.PayAsync(admin, p => p.GetAsync(payment.Id)))!.Unallocated);
        Assert.Equal("nothing_left", await CodeAsync(() => app.PayAsync(admin, p => p.RefundAsync(new RefundInput { PaymentId = payment.Id }))));

        // the refund first, then the payment: it takes along what was allocated later
        Assert.Equal("payment_refunded", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch")))));
        await app.PayAsync(admin, p => p.ReverseAsync(refund.Id, new ReverseInput("Falsch")));
        await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch")));
        Assert.Equal((238m, 119m), ((await app.AgreeAsync(admin, first.Id)).Open, (await app.AgreeAsync(admin, second.Id)).Open));
        Assert.Equal((0m, false), ((await app.PayAsync(admin, p => p.GetAsync(payment.Id)))!.Unallocated, (await app.PayAsync(admin, p => p.GetAsync(used.Id)))!.CanReverse));
        Assert.Equal("already_reversed", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(used.Id, new ReverseInput("Falsch")))));
        Assert.Equal(0m, await SumAsync(admin, s => s.Unallocated));
    }

    [DatabaseFact]
    public async Task A_reversed_payment_opens_the_item_again_and_the_invoice_follows()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await DiscountedAsync(admin);
        var payment = await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m);
        Assert.Equal(InvoiceStates.Paid, (await StateAsync(admin, invoice.Id)));

        Assert.Equal("required", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("  ")))));
        var reversal = await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Lastschrift geplatzt")));
        Assert.Equal((-233.24m, payment.Id, "Lastschrift geplatzt"), (reversal.Amount, reversal.ReversesId, reversal.Reason));
        var open = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((238m, 0m, 0m, InvoiceStates.Issued), (open.Open, open.Item.Paid, open.Item.Discount, await StateAsync(admin, invoice.Id)));

        // nothing was changed or deleted: both stand there, and each is taken back once
        var before = (await app.PayAsync(admin, p => p.GetAsync(payment.Id)))!;
        Assert.Equal((233.24m, reversal.Id, 2), (before.Amount, before.ReversedById, before.Allocations.Count));
        Assert.Equal("already_reversed", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Noch einmal")))));
        Assert.Equal("is_reversal", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(reversal.Id, new ReverseInput("Doch")))));

        // the correct one is booked anew
        await app.PayAsync(admin, invoice.Id, 238m);
        Assert.Equal((0m, InvoiceStates.Paid), ((await app.AgreeAsync(admin, invoice.Id)).Open, await StateAsync(admin, invoice.Id)));

        // other modules hear the amounts with their signs and the parts of the discount per rate
        var read = await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsAsync(Today, Today));
        Assert.Equal([233.24m, -233.24m, 238m], read.Select(p => p.Amount));
        Assert.Equal([4.76m, -4.76m], read.SelectMany(p => p.Allocations).Where(a => a.Kind == AllocationKind.CashDiscount).Select(a => a.Taxes.Sum(t => t.Gross)));
    }

    [DatabaseFact]
    public async Task A_rest_is_written_off_with_a_reason_and_the_right_for_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await app.PayAsync(admin, invoice.Id, 230m);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var staff = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Record, "invoicing.read");
        Assert.Equal("forbidden", await CodeAsync(() => app.PayAsync(staff, p => p.WriteOffAsync(item, new WriteOffInput(null, "Klein")))));
        Assert.Equal("required", await CodeAsync(() => app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(null, null)))));
        Assert.Equal("exceeds_open", await CodeAsync(() => app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(8.01m, "Klein")))));
        var written = await app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(null, "Kleinbetrag")));
        var settled = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((0m, 8m, InvoiceStates.Paid, "Kleinbetrag"), (settled.Open, settled.Item.WrittenOff, await StateAsync(admin, invoice.Id), written.Reason));

        // taking it back needs the same right
        Assert.Equal("forbidden", await CodeAsync(() => app.PayAsync(staff, p => p.ReverseAsync(written.Id, new ReverseInput("Doch")))));
        await app.PayAsync(admin, p => p.ReverseAsync(written.Id, new ReverseInput("Doch")));
        Assert.Equal(8m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task A_payment_in_a_locked_month_is_refused()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var payment = await app.PayAsync(admin, invoice.Id, 100m, 0m, new DateOnly(2026, 5, 31));
        app.Locks[company] = new DateOnly(2026, 5, 31);

        Assert.Equal("period_locked", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 10m, 0m, new DateOnly(2026, 5, 31))));
        Assert.Equal("period_locked", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch", new DateOnly(2026, 5, 31))))));
        await app.PayAsync(admin, invoice.Id, 10m, 0m, new DateOnly(2026, 6, 1));

        // the payment of a closed month is taken back today
        await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch")));
        Assert.Equal(228m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task IPaymentBooking_with_the_same_key_books_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        Task<PaymentDto> BookAsync(string source, string key, decimal amount) => app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentBooking>()
            .RecordAsync(source, key, new PaymentInput { Date = Today, Amount = amount, Allocations = [new AllocationInput(item, amount)] }));

        // eight at the same moment, then once more: one payment, and every call has it
        var made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => BookAsync("bank", "tx-1", 100m)));
        Assert.Single(made.Select(p => p.Id).Distinct());
        Assert.Equal(made[0].Id, (await BookAsync("bank", "tx-1", 238m)).Id);
        Assert.Equal((138m, "bank"), ((await app.AgreeAsync(admin, invoice.Id)).Open, made[0].Source));

        // the same key of another source is another payment
        Assert.NotEqual(made[0].Id, (await BookAsync("pos", "tx-1", 38m)).Id);
        Assert.Equal((1, 2, 2), await app.CountsAsync(company));

        // taking it back twice answers with the same reversal, and only its source does
        Task<PaymentDto> BackAsync(string source, string key) => app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentBooking>().ReverseAsync(source, key, made[0].Id, "Falsch zugeordnet"));
        var back = await BackAsync("bank", "tx-1");
        Assert.Equal(back.Id, (await BackAsync("bank", "tx-1")).Id);
        Assert.Equal(200m, (await app.AgreeAsync(admin, invoice.Id)).Open);

        // off, nobody can book
        await app.WhileOffAsync(company, Contracts.Modules.ModuleIds.Payments, async () =>
        {
            Assert.False(await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IPaymentBooking>().Available)));
            Assert.Equal("module_off", await CodeAsync(() => BookAsync("bank", "tx-2", 1m)));
        });
    }

    private async Task<decimal> SumAsync(BizActor actor, Func<OpenItemSumDto, decimal> value) => (await app.ItemsAsync(actor, i => i.SummaryAsync())).Sums.Sum(value);

    private async Task<string> StateAsync(BizActor actor, Guid invoice)
    {
        await app.DispatchAsync();
        return (await app.GetAsync(actor, invoice)).State;
    }

    /// <summary>238.00 with 2 % within 10 days, five of them over.</summary>
    private async Task<DocumentDto> DiscountedAsync(BizActor actor) =>
        await app.InvoiceForAsync(actor, await app.CustomerAsync(actor), i => i with { DocumentDate = Today.AddDays(-5), CashDiscountPercent = 2m, CashDiscountDays = 10 });
}
