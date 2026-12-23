using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Payments.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>Credit notes, cancellations, offsets, refunds, events in any order, bookings at the same moment, and the module switched on later.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PaymentCorrectionTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_credit_note_is_offset_against_an_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.InvoiceForAsync(admin, contact, null); // 2 x 100.00 = 238.00

        // open: the credit note goes against its own invoice at once, and nothing is told as a payment
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        var half = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((119m, 119m, 0m, -119m), (half.Open, half.Item.Credited, half.Family[1].Open, half.Family[1].Amount));
        Assert.Equal((2, 0, 0), await app.CountsAsync(company));

        // paid, and then the rest goes back: the company owes it
        await app.PayAsync(admin, invoice.Id, 119m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        var owed = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((-119m, SettlementState.Credit), (owed.Open, owed.Family[2].State));

        // with another invoice of the contact, as far as that is open
        var other = await app.InvoiceForAsync(admin, contact, null, Line("Kabel", 1m, 50m)); // 59.50
        var target = (await app.ItemOfAsync(admin, other.Id)).Item.Id;
        var credit = owed.Family[2].Id;
        Assert.Equal("exceeds_open", await CodeAsync(() => app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, target, 60m)))));
        Assert.Equal("no_credit", await CodeAsync(() => app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(target, target)))));
        var stranger = (await app.ItemOfAsync(admin, (await app.InvoiceAsync(admin)).Id)).Item.Id;
        Assert.Equal("contact_mismatch", await CodeAsync(() => app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, stranger)))));
        var offset = await app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, target)));
        Assert.Equal((PaymentKind.Offset, 0m, 2), (offset.Kind, offset.Amount, offset.Allocations.Count));
        Assert.Equal((-59.50m, 0m), ((await app.AgreeAsync(admin, invoice.Id)).Open, (await app.AgreeAsync(admin, other.Id)).Open));
        Assert.Equal(InvoiceStates.Paid, (await app.GetAsync(admin, other.Id)).State);

        // the rest is given back, never more than is owed
        Assert.Equal("exceeds_open", await CodeAsync(() => app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit, Amount = 60m }))));
        var refund = await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit }));
        Assert.Equal((-59.50m, 0m), (refund.Amount, (await app.AgreeAsync(admin, invoice.Id)).Open));

        // and all of it can be taken back
        await app.PayAsync(admin, p => p.ReverseAsync(offset.Id, new ReverseInput("Falsch")));
        await app.PayAsync(admin, p => p.ReverseAsync(refund.Id, new ReverseInput("Falsch")));
        Assert.Equal((-119m, 59.50m), ((await app.AgreeAsync(admin, invoice.Id)).Open, (await app.AgreeAsync(admin, other.Id)).Open));
    }

    [DatabaseFact]
    public async Task A_cancelled_invoice_leaves_no_open_item()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var untouched = await app.InvoiceAsync(admin);
        await app.CancelAsync(admin, untouched.Id);
        var gone = await app.AgreeAsync(admin, untouched.Id);
        Assert.Equal((0m, true), (gone.Open, gone.Item.Cancelled));
        Assert.All(gone.Family, i => Assert.Equal(0m, i.Open));
        Assert.Equal(0, (await app.ItemsAsync(admin, i => i.SummaryAsync())).Open);

        // paid with cash discount and a rest written off: only the money is given back
        var invoice = await app.InvoiceForAsync(admin, await app.CustomerAsync(admin), i => i with { CashDiscountPercent = 2m, CashDiscountDays = 10 });
        await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m);
        await app.CancelAsync(admin, invoice.Id);
        var back = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((-233.24m, 0m), (back.Open, back.Item.Discount));
        var credit = back.Family.Single(i => i.Open < 0m);
        await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit.Id }));
        Assert.Equal(0m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        Assert.Equal("nothing_open", await CodeAsync(() => app.PayAsync(admin, invoice.Id, 1m)));
    }

    [DatabaseFact]
    public async Task A_swiss_invoice_asks_for_its_rounded_amount_and_cancelled_leaves_no_cent()
    {
        var admin = TestActors.Admin(await app.CompanyAsync("Schweiz", "CH"));
        var contact = await app.CustomerAsync(admin, c => c with { Country = "CH", PostalCode = "8004", City = "Zuerich" });
        var invoice = await app.InvoiceForAsync(admin, contact, null, Line("Kabel", 3m, 33.33m));
        Assert.NotEqual(0m, invoice.Totals.Rounding);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        Assert.Equal((invoice.Totals.Payable, "CHF"), (item.Amount, item.Currency));

        // credit notes rounded one by one do not add up to it; what is over is evened out at the end
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.AgreeAsync(admin, invoice.Id);
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(0m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task The_invoice_always_shows_what_its_items_say_over_a_mixed_sequence()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        Func<DocumentInput, DocumentInput> discount = i => i with { CashDiscountPercent = 3m, CashDiscountDays = 14 };
        var a = await app.InvoiceForAsync(admin, contact, discount, Line("Lautsprecher", 10m, 100m)); // 1190.00
        var b = await app.InvoiceForAsync(admin, contact, null, Line("Kabel", 7m, 33.33m));

        // part payment, discount, credit note, offset with another invoice, refund, reversals, cancellation: the numbers by hand
        await StepAsync(1190m);
        await app.PayAsync(admin, a.Id, 500m);
        await StepAsync(690m);
        var last = await app.PayAsync(admin, a.Id, 669.30m, 20.70m);
        await StepAsync(0m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, a, 2m)); // 238.00
        await StepAsync(-238m);
        var credit = (await app.ItemOfAsync(admin, a.Id)).Family.Single(i => i.Open < 0m).Id;
        var target = (await app.ItemOfAsync(admin, b.Id)).Item.Id;
        var offset = await app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, target, 100m)));
        await StepAsync(-138m);
        var refund = await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit, Amount = 38m }));
        await StepAsync(-100m);
        await app.PayAsync(admin, p => p.ReverseAsync(last.Id, new ReverseInput("Geplatzt")));
        await StepAsync(590m); // 1190 - 238 - 500 + 100 to the other invoice + 38 given back
        await app.PayAsync(admin, p => p.ReverseAsync(offset.Id, new ReverseInput("Falsch")));
        await StepAsync(490m);
        await app.PayAsync(admin, p => p.ReverseAsync(refund.Id, new ReverseInput("Falsch")));
        await StepAsync(452m);
        var item = (await app.ItemOfAsync(admin, a.Id)).Item.Id;
        await app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(2m, "Kleinbetrag")));
        await StepAsync(450m);
        await app.CancelAsync(admin, a.Id);
        await StepAsync(-500m);
        var back = (await app.ItemOfAsync(admin, a.Id)).Family.Single(i => i.Open < 0m).Id;
        await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = back }));
        await StepAsync(0m);
        Assert.Equal(277.64m, (await app.AgreeAsync(admin, b.Id)).Open);

        // an invoice with a deduction, paid with a dunning fee on top: one credit note is below zero, one above
        var c = a = await app.InvoiceForAsync(admin, contact, null, Line("Boxen", 2m, 50m), Line("Abzug", -1m, 10m)); // 107.10
        await StepAsync(107.10m);
        item = (await app.ItemOfAsync(admin, c.Id)).Item.Id;
        var more = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 112.10m, Allocations = [new AllocationInput(item, 107.10m)] }));
        var fee = await app.PayAsync(admin, p => p.BookFeeAsync(more.Id, new FeeInput()));
        Assert.Equal(5m, fee.Fee);
        await StepAsync(0m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, c, 1m, 0m)); // -59.50
        await StepAsync(-59.50m);
        credit = (await app.ItemOfAsync(admin, c.Id)).Family.Single(i => i.Open < 0m).Id;
        offset = await app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit, target, 50m)));
        await StepAsync(-9.50m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, c, 0m, 1m)); // +11.90, more than the credit that is left
        await StepAsync(2.40m);
        await app.PayAsync(admin, p => p.WriteOffAsync(item, new WriteOffInput(2.40m, "Kleinbetrag")));
        await StepAsync(0m);
        await app.PayAsync(admin, p => p.ReverseAsync(more.Id, new ReverseInput("Geplatzt"))); // and its fee
        await StepAsync(107.10m);
        Assert.Equal("already_reversed", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(fee.Id, new ReverseInput("Falsch")))));
        await app.CancelAsync(admin, c.Id);
        await StepAsync(50m); // nothing was paid, but its credit settled a part of the other invoice
        await app.PayAsync(admin, p => p.ReverseAsync(offset.Id, new ReverseInput("Falsch")));
        await StepAsync(0m);
        Assert.Equal(277.64m, (await app.AgreeAsync(admin, b.Id)).Open);

        async Task StepAsync(decimal open)
        {
            Assert.Equal(open, (await app.AgreeAsync(admin, a.Id)).Open);
            await app.AgreeAsync(admin, b.Id);
        }
    }

    [DatabaseFact]
    public async Task Whatever_is_booked_the_invoice_and_its_items_say_the_same()
    {
        foreach (var seed in new[] { 1, 2, 3 })
        {
            await ShuffleAsync(seed);
        }
    }

    /// <summary>Forty bookings, credit notes and reversals over three invoices of a contact, in an order that is the same in every run; then everything is taken back.</summary>
    private async Task ShuffleAsync(int seed)
    {
        var random = new Random(seed);
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        List<DocumentDto> invoices = [];
        for (var i = 0; i < 3; i++)
        {
            // the second one has a deduction, whose credit note alone is above zero
            DocumentLineInput[] lines = i == 1 ? [Line("Kabel", 6m, 17.77m + (i * 9.13m)), Line("Abzug", -1m, 20m)] : [Line("Kabel", 6m, 17.77m + (i * 9.13m))];
            invoices.Add(await app.InvoiceForAsync(admin, contact, d => d with { CashDiscountPercent = 2m, CashDiscountDays = 10 }, lines));
        }

        var left = invoices.ToDictionary(i => i.Id, _ => 6);
        var deducted = false;
        List<Guid> booked = [];
        for (var step = 0; step < 40; step++)
        {
            // the credit notes of the deduction and the fees come in every run, the rest as it falls
            var credited = step is 5 or 15;
            var invoice = credited ? invoices[1] : invoices[random.Next(invoices.Count)];
            var family = (await app.ItemOfAsync(admin, invoice.Id)).Family;
            var item = family[0];
            var credit = family.FirstOrDefault(i => i.Open < 0m);
            switch (credited ? 3 : step % 10 == 9 ? 7 : random.Next(8))
            {
                case 0 or 1 when item.Open > 0m:
                    booked.Add((await app.PayAsync(admin, invoice.Id, Math.Max(0.01m, Math.Round(item.Open * random.Next(1, 101) / 100m, 2)))).Id);
                    break;
                case 2 when item.Open > 1m:
                    var proposal = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(contact, null, Today, [item.Id])));
                    booked.Add((await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = proposal.Amount, Allocations = proposal.ToAllocations() }))).Id);
                    break;
                case 3 when left[invoice.Id] > 1:
                    if (invoice == invoices[1] && left[invoice.Id] < 6 && !deducted)
                    {
                        deducted = true;
                        var above = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 0m, 1m));
                        Assert.Equal(23.80m, above.Totals.Payable);
                        break;
                    }

                    left[invoice.Id]--;
                    await app.IssueAsync(admin, await (invoice == invoices[1] ? app.CreditAsync(admin, invoice, 1m, 0m) : app.CreditAsync(admin, invoice, 1m)));
                    break;
                case 4 when credit is not null:
                    var open = new List<OpenItemDto>();
                    foreach (var other in invoices.Where(i => i.Id != invoice.Id))
                    {
                        open.Add((await app.ItemOfAsync(admin, other.Id)).Item);
                    }

                    booked.Add(open.FirstOrDefault(i => i.Open > 0m) is { } target
                        ? (await app.PayAsync(admin, p => p.OffsetAsync(new OffsetInput(credit.Id, target.Id)))).Id
                        : (await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit.Id }))).Id);
                    break;
                case 5 when item.Open > 0m:
                    booked.Add((await app.PayAsync(admin, p => p.WriteOffAsync(item.Id, new WriteOffInput(Math.Min(item.Open, 1.23m), "Kleinbetrag")))).Id);
                    break;
                case 6 when booked.Count > 0:
                    var one = booked[random.Next(booked.Count)];
                    booked.Remove(one);

                    // a fee went back with its payment before
                    Assert.Contains(await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(one, new ReverseInput("Zurueck")))), new[] { null, "already_reversed" });
                    break;
                case 7:
                    // a cent too much, or money for a fee: both stay at the payment, and a part of it is booked as a fee
                    var paid = Math.Max(0m, item.Open);
                    var receipt = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput
                    {
                        Date = Today, Amount = paid + 7.50m, ContactId = contact, Allocations = paid > 0m ? [new AllocationInput(item.Id, paid)] : [],
                    }));
                    booked.Add(receipt.Id);
                    booked.Add((await app.PayAsync(admin, p => p.BookFeeAsync(receipt.Id, new FeeInput(random.Next(1, 8))))).Id);
                    break;
            }

            await app.AgreeAsync(admin, invoice.Id);
        }

        // everything at the end, one after the other: cancelled, and what came in goes back
        Assert.True(deducted, "the deduction was never credited");
        foreach (var invoice in invoices)
        {
            await app.AgreeAsync(admin, invoice.Id);
            await app.CancelAsync(admin, invoice.Id);
            var cancelled = await app.AgreeAsync(admin, invoice.Id);
            Assert.Equal((0m, 0m, true), (cancelled.Item.Discount, cancelled.Item.WrittenOff, cancelled.Open <= 0m));
            foreach (var credit in cancelled.Family.Where(i => i.Open < 0m))
            {
                await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit.Id }));
            }

            Assert.Equal(0m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        }

        // no booking was ever changed: the money of all of them is what the items say
        var read = await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsAsync(Today, Today));
        Assert.Equal(0m, read.Sum(p => p.Allocations.Where(a => a.Kind == AllocationKind.Offset).Sum(a => a.Amount)));
        var rests = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentsDbContext>().Payment.SumAsync(p => p.Unallocated));
        Assert.Equal(read.Sum(p => p.Amount), rests + read.Sum(p => p.Fee + p.Allocations.Where(a => a.Kind == AllocationKind.Payment).Sum(a => a.Amount)));
        Assert.Contains(read, p => p.Fee != 0m);
    }

    [DatabaseFact]
    public async Task An_event_delivered_twice_opens_one_item()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var issued = (await app.EventsAsync(company)).Single(e => e.Type == InvoicingEvents.InvoiceIssued).Event;

        // six at the same moment, by its handler and once more by the way it always comes
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => HandleAsync(admin, InvoicingEvents.InvoiceIssued, issued)));
        await app.DispatchAsync();
        Assert.Equal((1, 0, 0), await app.CountsAsync(company));
        await app.PayAsync(admin, invoice.Id, 38m);
        await HandleAsync(admin, InvoicingEvents.InvoiceIssued, issued);
        Assert.Equal(200m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        Assert.Equal((1, 1, 1), await app.CountsAsync(company));
    }

    [DatabaseFact]
    public async Task A_credit_note_that_comes_before_its_invoice_loses_nothing()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        var other = await app.InvoiceAsync(admin);
        await app.CancelAsync(admin, other.Id);

        // the last event first
        foreach (var (type, data) in Enumerable.Reverse(await app.EventsAsync(company)))
        {
            await HandleAsync(admin, type, data);
        }

        Assert.Equal((4, 0, 0), await app.CountsAsync(company));
        Assert.Equal((119m, 0m), ((await app.AgreeAsync(admin, invoice.Id)).Open, (await app.AgreeAsync(admin, other.Id)).Open));
        Assert.Equal((4, 0, 0), await app.CountsAsync(company));
    }

    [DatabaseFact]
    public async Task Switching_the_module_on_catches_up_with_issued_invoices()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var known = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, known.Id, 100m);
        await app.AgreeAsync(admin, known.Id);

        DocumentDto open = null!, credited = null!, overpaid = null!, cancelled = null!, draft = null!;
        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
        {
            open = await app.InvoiceForAsync(admin, contact, null);
            credited = await app.InvoiceForAsync(admin, contact, null);
            await app.IssueAsync(admin, await app.CreditAsync(admin, credited, 1m));
            overpaid = await app.InvoiceForAsync(admin, contact, null);
            await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(overpaid.Id, new BalanceInput(250m, 3, Today)));
            cancelled = await app.InvoiceForAsync(admin, contact, null);
            await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(cancelled.Id, new BalanceInput(50m, 1, Today)));
            await app.CancelAsync(admin, cancelled.Id);
            draft = await app.DraftAsync(admin);

            // what the module knew was cancelled without it
            await app.CancelAsync(admin, known.Id);
            await app.DispatchAsync();
        });

        // before any event: the items are there and say what the invoices say
        Assert.Equal((-100m, 238m, 119m), (await OpenAsync(known), await OpenAsync(open), await OpenAsync(credited)));
        Assert.Equal((-12m, -50m), (await OpenAsync(overpaid), await OpenAsync(cancelled)));
        Assert.Null(await app.ItemsAsync(admin, i => i.ForDocumentAsync(draft.Id)));
        var counts = await app.CountsAsync(company);
        Assert.Equal((8, 3), (counts.Items, counts.Payments)); // five invoices, three credit notes; one payment, two states taken over

        // off and on again: nothing twice, and a payment goes on from there
        await app.WhileOffAsync(company, ModuleIds.Payments, () => Task.CompletedTask);
        await app.DispatchAsync();
        Assert.Equal(counts, await app.CountsAsync(company));
        await app.PayAsync(admin, open.Id, 238m);
        foreach (var credit in (await app.AgreeAsync(admin, cancelled.Id)).Family.Where(i => i.Open < 0m))
        {
            await app.PayAsync(admin, p => p.RefundAsync(new RefundInput { ItemId = credit.Id }));
        }

        Assert.Equal((0m, 0m), ((await app.AgreeAsync(admin, open.Id)).Open, (await app.AgreeAsync(admin, cancelled.Id)).Open));

        async Task<decimal> OpenAsync(DocumentDto invoice)
        {
            var detail = await app.ItemOfAsync(admin, invoice.Id);
            Assert.Equal((await app.BalanceAsync(admin, invoice.Id)).Open, detail.Open);
            return detail.Open;
        }
    }

    [DatabaseFact]
    public async Task Two_payments_at_the_same_moment_never_take_more_than_is_open()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        for (var round = 0; round < 3; round++)
        {
            var first = await app.InvoiceForAsync(admin, contact, null);
            var second = await app.InvoiceForAsync(admin, contact, null);
            var (a, b) = ((await app.ItemOfAsync(admin, first.Id)).Item.Id, (await app.ItemOfAsync(admin, second.Id)).Item.Id);

            // both over both invoices, named in the opposite order: one of them books, nobody waits forever
            var results = await Task.WhenAll(
                CodeAsync(() => BookAsync(new AllocationInput(a, 238m), new AllocationInput(b, 238m))),
                CodeAsync(() => BookAsync(new AllocationInput(b, 238m), new AllocationInput(a, 238m))),
                CodeAsync(() => BookAsync(new AllocationInput(b, 238m))));
            Assert.Contains(results, r => r is null);
            Assert.All(results.Where(r => r is not null), r => Assert.Equal("nothing_open", r));
            Assert.InRange((await app.AgreeAsync(admin, first.Id)).Open, 0m, 238m);
            Assert.Equal(0m, (await app.AgreeAsync(admin, second.Id)).Open);
        }

        Task<PaymentDto> BookAsync(params AllocationInput[] allocations) =>
            app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = allocations.Sum(x => x.Amount), Allocations = allocations }));
    }

    [DatabaseFact]
    public async Task A_payment_and_a_cancellation_at_the_same_moment_leave_the_money_to_give_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        for (var round = 0; round < 3; round++)
        {
            var invoice = await app.InvoiceAsync(admin);
            await app.DispatchAsync();
            var paid = CodeAsync(() => app.PayAsync(admin, invoice.Id, 100m));
            var cancelled = app.CancelAsync(admin, invoice.Id);
            await Task.WhenAll(paid, cancelled, app.DispatchAsync());

            // the payment came first and is to be given back, or it found nothing open
            var open = (await app.AgreeAsync(admin, invoice.Id)).Open;
            Assert.Equal(await paid is null ? -100m : 0m, open);
        }
    }

    [DatabaseFact]
    public async Task A_payment_and_a_credit_note_at_the_same_moment_add_up()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        for (var round = 0; round < 3; round++)
        {
            var invoice = await app.InvoiceAsync(admin);
            var note = await app.CreditAsync(admin, invoice, 1m);
            await app.DispatchAsync();
            var paid = CodeAsync(() => app.PayAsync(admin, invoice.Id, 238m));
            await Task.WhenAll(paid, app.IssueAsync(admin, note), app.DispatchAsync());
            var open = (await app.AgreeAsync(admin, invoice.Id)).Open;
            Assert.Equal(await paid is null ? -119m : 119m, open);
        }
    }

    private Task HandleAsync(BizActor admin, string type, InvoiceEvent data) => app.AsAsync(TestActors.System(admin.CompanyId), sp =>
        sp.GetRequiredService<InvoiceEventHandler>().HandleAsync(
            new EventEnvelope(Guid.NewGuid(), type, 1, InvoicingFactory.Start.UtcDateTime, null, null, "test", null, System.Text.Json.JsonSerializer.SerializeToElement(data, BizJson.Options)), CancellationToken.None));
}
