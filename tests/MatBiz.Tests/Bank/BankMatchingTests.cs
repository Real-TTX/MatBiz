using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Demo;
using MatBiz.Payments.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Bank.BankFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Bank;

/// <summary>What movements pay: suggestions, assigning by itself and by hand, splitting, too much and too little, taking back, all of it to the cent and once.</summary>
[Collection(BankCollection.Name)]
public sealed class BankMatchingTests(BankFactory app)
{
    private const string Allocations = "bank.\"BankAllocation\"";

    private const string Payments = "payments.\"Payment\"";

    [DatabaseFact]
    public async Task A_clear_incoming_payment_becomes_one_payment_on_its_invoice()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var import = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(OwnIban, 1238m, (Today, "Cafe Elbblick", CustomerIban, "Rechnung " + invoice.Number + " danke", 238m, "REF-1")), "auszug.xml"));
        Assert.Equal((1, 1), (import.Added, import.Matched));

        var movement = await app.AgreeAsync(admin, Assert.Single(await app.MovementsAsync(admin)).Id);
        Assert.Equal((BankTransactionState.Matched, true, 238m, 0m), (movement.State, movement.MatchedAutomatically, movement.Assigned, movement.Rest));
        Assert.True(movement.MatchScore >= Domain.Banking.PaymentMatcher.AutoThreshold);
        var allocation = Assert.Single(movement.Allocations);
        Assert.Equal((invoice.Id, invoice.Number, 238m), (allocation.DocumentId, allocation.DocumentNumber, allocation.Amount));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));
        await PaymentsFactory.DispatchAsync(app);
        Assert.Equal(0m, (await app.BalanceAsync(admin, invoice.Id)).Open);

        // the same file again, and matching again, book nothing
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(OwnIban, 1238m, (Today, "Cafe Elbblick", CustomerIban, "Rechnung " + invoice.Number + " danke", 238m, "REF-1")), "auszug.xml"));
        await app.MatchAsync(admin, m => m.AutoMatchAsync());
        Assert.Equal(1, await app.CountAsync(admin, Payments));
        Assert.Equal((1, 2), ((await app.BankEventsAsync(admin)).Count(e => e.Type == BankEvents.TransactionMatched), (await app.BankEventsAsync(admin)).Count(e => e.Type == BankEvents.StatementImported)));
        var told = Read<BankTransactionEvent>((await app.BankEventsAsync(admin)).Single(e => e.Type == BankEvents.TransactionMatched).Payload);
        Assert.Equal((movement.Id, 238m, BankTransactionState.Matched, true, allocation.PaymentId), (told.TransactionId, told.Assigned, told.State, told.Automatic, told.Allocations[0].PaymentId));
    }

    [DatabaseFact]
    public async Task An_amount_alone_is_only_a_suggestion()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Lieferung");
        Assert.Equal((BankTransactionState.Open, 0m), (movement.State, movement.Assigned));
        var match = Assert.Single(await app.MatchAsync(admin, m => m.CandidatesAsync(movement.Id)));
        Assert.Equal((invoice.Id, true, true, 238m, 0m), (match.DocumentId, match.AmountFits, match.CanAssign, match.SuggestedAmount, match.SuggestedDiscount));
        Assert.Contains(match.Reasons, r => r is { Code: "exact_amount", Text: "Betrag passt genau" });
        Assert.Equal((238m, 0), await app.OpenAsync(admin, invoice.Id));

        // the number, but not what is open: a suggestion too
        var partial = await app.MoveAsync(admin, account.Id, 100m, "Rechnung " + invoice.Number);
        Assert.Equal(BankTransactionState.Open, partial.State);
        var first = (await app.MatchAsync(admin, m => m.CandidatesAsync(partial.Id)))[0];
        Assert.Contains(first.Reasons, r => r.Code == "number" && r.Text.Contains(invoice.Number!, StringComparison.Ordinal));
        Assert.False(first.AmountFits);

        // the other direction has nothing to do with it
        var gone = await app.MoveAsync(admin, account.Id, -238m, "Rechnung " + invoice.Number);
        Assert.Empty(await app.MatchAsync(admin, m => m.CandidatesAsync(gone.Id, all: true)));

        // and with the setting off nothing happens by itself
        await app.SetAutoAsync(admin, false);
        var clear = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number, day: Today.AddDays(-1));
        Assert.Equal(BankTransactionState.Open, clear.State);
        Assert.Equal(1, (await app.MatchAsync(admin, m => m.AutoMatchAsync(accountId: account.Id))).Matched);
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, clear.Id)).State);
    }

    [DatabaseFact]
    public async Task Unassigning_takes_the_payment_back()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number);
        Assert.Equal(BankTransactionState.Matched, movement.State);
        var key = movement.Allocations[0].Id;

        // several at once, and once more: one reversal
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.MatchAsync(admin, m => m.UnassignAsync(movement.Id, key, "Falsche Rechnung"))));
        await app.MatchAsync(admin, m => m.UnassignAsync(movement.Id));
        var open = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Open, 0m, false, null), (open.State, open.Assigned, open.MatchedAutomatically, open.MatchScore));
        Assert.True(Assert.Single(open.Allocations).TakenBack);
        Assert.Equal(238m, (await app.ItemAsync(admin, invoice.Id)).Open);
        Assert.Equal(2, await app.CountAsync(admin, Payments));

        // what a person took back is not assigned by itself again
        Assert.Equal(0, (await app.MatchAsync(admin, m => m.AutoMatchAsync())).Matched);

        // the old name is used up, a new one books
        var part = await app.PartAsync(admin, invoice, 238m);
        Assert.Equal("id_taken", await CodeAsync(() => app.MatchAsync(admin, m => m.AssignAsync(movement.Id, [part with { Id = key }]))));
        await app.MatchAsync(admin, m => m.AssignAsync(movement.Id, [part]));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);
        Assert.Equal(0m, (await app.ItemAsync(admin, invoice.Id)).Open);
        await PaymentsFactory.DispatchAsync(app);
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);
    }

    [DatabaseFact]
    public async Task One_transfer_pays_two_invoices()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, 100m, contact);
        var second = await app.InvoiceForAsync(admin, 200m, contact);
        var movement = await app.MoveAsync(admin, account.Id, 300m, "Zwei Rechnungen");
        BankAllocationInput[] parts = [await app.PartAsync(admin, first, 100m), await app.PartAsync(admin, second, 200m)];
        var proposal = await app.MatchAsync(admin, m => m.ProposeAsync(movement.Id, [.. parts.Select(p => p.ItemId)]));
        Assert.Equal((0m, 300m), (proposal.Rest, proposal.Items.Sum(i => i.SuggestedAmount)));

        var matched = await app.MatchAsync(admin, m => m.AssignAsync(movement.Id, parts));
        Assert.Equal((BankTransactionState.Matched, 300m, false, 2), (matched.State, matched.Assigned, matched.MatchedAutomatically, matched.Allocations.Count));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, first.Id));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, second.Id));

        // the same call again answers with what stands
        await app.MatchAsync(admin, m => m.AssignAsync(movement.Id, parts));
        Assert.Equal(2, await app.CountAsync(admin, Payments));

        // one of them goes back, the other stays
        await app.MatchAsync(admin, m => m.UnassignAsync(movement.Id, parts[0].Id));
        var half = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Open, 200m, 100m), (half.State, half.Assigned, half.Rest));
        Assert.Equal((100m, 0m), ((await app.ItemAsync(admin, first.Id)).Open, (await app.ItemAsync(admin, second.Id)).Open));
        Assert.Contains((await app.MatchAsync(admin, m => m.CandidatesAsync(movement.Id))), c => c.DocumentId == first.Id && c.SuggestedAmount == 100m);
    }

    [DatabaseFact]
    public async Task Two_who_assign_the_same_movement_at_the_same_moment_book_it_once()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, 100m, contact);
        var second = await app.InvoiceForAsync(admin, 100m, contact);
        var movement = await app.MoveAsync(admin, account.Id, 100m, "Eine von zweien");
        var calls = new List<Task<string?>>();
        for (var i = 0; i < 6; i++)
        {
            // every person has a form of their own
            var part = await app.PartAsync(admin, i % 2 == 0 ? first : second, 100m);
            calls.Add(CodeAsync(() => app.MatchAsync(admin, m => m.AssignAsync(movement.Id, [part]))));
        }

        var codes = await Task.WhenAll(calls);
        Assert.Single(codes, c => c is null);
        Assert.All(codes.Where(c => c is not null), c => Assert.Equal("already_matched", c));
        Assert.Equal((1, 1), (await app.CountAsync(admin, Payments), await app.CountAsync(admin, Allocations)));
        Assert.Equal(100m, (await app.ItemAsync(admin, first.Id)).Open + (await app.ItemAsync(admin, second.Id)).Open);
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);

        // the same form pressed many times is one booking and no error
        var third = await app.InvoiceForAsync(admin, 50m, contact);
        var other = await app.MoveAsync(admin, account.Id, 50m, "Noch eine");
        var same = await app.PartAsync(admin, third, 50m);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.MatchAsync(admin, m => m.AssignAsync(other.Id, [same]))));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, third.Id));

        // two movements that want the same invoice: one gets it, the other stays whole
        var fourth = await app.InvoiceForAsync(admin, 70m, contact);
        BankTransactionDto[] twins = [await app.MoveAsync(admin, account.Id, 70m, "Zwilling"), await app.MoveAsync(admin, account.Id, 70m, "Zwilling")];
        BankAllocationInput[] wants = [await app.PartAsync(admin, fourth, 70m), await app.PartAsync(admin, fourth, 70m)];
        codes = await Task.WhenAll(twins.Select((t, i) => CodeAsync(() => app.MatchAsync(admin, m => m.AssignAsync(t.Id, [wants[i]])))));
        Assert.Single(codes, c => c is null);
        Assert.Equal((0m, 1), await app.OpenAsync(admin, fourth.Id));
        foreach (var twin in twins)
        {
            await app.AgreeAsync(admin, twin.Id);
        }
    }

    [DatabaseFact]
    public async Task Too_little_stays_open_and_too_much_becomes_a_credit_of_the_customer()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);

        // too little: the invoice keeps its rest
        var little = await app.MoveAsync(admin, account.Id, 37.99m, "Anzahlung");
        await app.MatchAsync(admin, async m => await m.AssignAsync(little.Id, [await app.PartAsync(admin, invoice, 37.99m)]));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, little.Id)).State);
        Assert.Equal(200.01m, (await app.ItemAsync(admin, invoice.Id)).Open);

        // too much: more than is open goes nowhere, the rest waits or stays as a credit
        var much = await app.MoveAsync(admin, account.Id, 250m, "Zu viel");
        Assert.Equal("exceeds_open", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(much.Id, [await app.PartAsync(admin, invoice, 250m)]))));
        Assert.Equal("exceeds_movement", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(much.Id, [await app.PartAsync(admin, invoice, 200.01m, credit: 50m)]))));
        Assert.Equal(1, await app.CountAsync(admin, Allocations));
        var part = await app.PartAsync(admin, invoice, 200.01m, credit: 49.99m);
        var proposal = await app.MatchAsync(admin, m => m.ProposeAsync(much.Id, [part.ItemId]));
        Assert.Equal((49.99m, true), (proposal.Rest, proposal.CanCredit));
        await app.MatchAsync(admin, m => m.AssignAsync(much.Id, [part]));
        var done = await app.AgreeAsync(admin, much.Id);
        Assert.Equal((BankTransactionState.Matched, 250m, 49.99m), (done.State, done.Assigned, done.Allocations[0].Credit));
        Assert.Equal(0m, (await app.ItemAsync(admin, invoice.Id)).Open);

        // back again: everything is as it was, to the cent
        await app.MatchAsync(admin, m => m.UnassignAsync(much.Id));
        await app.MatchAsync(admin, m => m.UnassignAsync(little.Id));
        Assert.Equal(238m, (await app.ItemAsync(admin, invoice.Id)).Open);
        Assert.Equal((250m, 37.99m), ((await app.AgreeAsync(admin, much.Id)).Rest, (await app.AgreeAsync(admin, little.Id)).Rest));

        foreach (var wrong in new[] { 0m, -5m, 0.001m })
        {
            Assert.Equal("invalid_amount", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(much.Id, [await app.PartAsync(admin, invoice, wrong)]))));
        }

        Assert.Equal("item_twice", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(much.Id, [await app.PartAsync(admin, invoice, 1m), await app.PartAsync(admin, invoice, 1m)]))));
    }

    [DatabaseFact]
    public async Task Cash_discount_is_proposed_and_only_a_person_takes_it()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m, change: d => d with { DocumentDate = Today.AddDays(-5), CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var movement = await app.MoveAsync(admin, account.Id, 233.24m, "Rechnung " + invoice.Number + " abzgl. Skonto");
        Assert.Equal(BankTransactionState.Open, movement.State);
        var match = Assert.Single(await app.MatchAsync(admin, m => m.CandidatesAsync(movement.Id)));
        Assert.Equal((233.24m, 4.76m, 4.76m, true), (match.SuggestedAmount, match.SuggestedDiscount, match.DiscountAllowed, match.AmountFits));

        // more discount than the terms give is refused by the module of the invoice, and nothing is left behind
        Assert.NotNull(await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 200m, 38m)]))));
        Assert.Equal((0, 0), (await app.CountAsync(admin, Allocations), await app.CountAsync(admin, Payments)));
        await app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 233.24m, 4.76m)]));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);
        Assert.Equal(0m, (await app.ItemAsync(admin, invoice.Id)).Open);
        await app.MatchAsync(admin, m => m.UnassignAsync(movement.Id));
        Assert.Equal(238m, (await app.ItemAsync(admin, invoice.Id)).Open);

        // after the period the money is only money
        var late = await app.InvoiceForAsync(admin, 238m, change: d => d with { DocumentDate = Today.AddDays(-20), CashDiscountPercent = 2m, CashDiscountDays = 10 });
        var after = await app.MoveAsync(admin, account.Id, 233.24m, "Rechnung " + late.Number);
        Assert.Equal(0m, (await app.MatchAsync(admin, m => m.CandidatesAsync(after.Id))).Single(c => c.DocumentId == late.Id).SuggestedDiscount);
    }

    [DatabaseFact]
    public async Task A_supplier_invoice_is_paid_and_taken_back()
    {
        var (admin, account) = await app.BankAsync();
        var paper = new SupplierPaper { Number = "HV-1", Iban = "DE75512108001245126199", Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" };
        var clear = await app.IncomingAsync(admin, paper);
        var movement = await app.MoveAsync(admin, account.Id, -238m, "Rechnung HV-1", "HiFi-Versand", paper.Iban);
        Assert.Equal((BankTransactionState.Matched, true), (movement.State, movement.MatchedAutomatically));
        Assert.Equal(0m, await app.PayableAsync(admin, clear.Id));
        await app.MatchAsync(admin, m => m.UnassignAsync(movement.Id));
        await app.AgreeAsync(admin, movement.Id);
        Assert.Equal(238m, await app.PayableAsync(admin, clear.Id));

        // with cash discount, by hand
        var less = await app.MoveAsync(admin, account.Id, -233.24m, "Rechnung HV-1", "HiFi-Versand", paper.Iban);
        Assert.Equal(BankTransactionState.Open, less.State);
        var match = (await app.MatchAsync(admin, m => m.CandidatesAsync(less.Id)))[0];
        Assert.Equal((BankItemKind.Incoming, "HV-1", 233.24m, 4.76m), (match.Kind, match.ExternalNumber, match.SuggestedAmount, match.SuggestedDiscount));
        var part = new BankAllocationInput { Id = Guid.CreateVersion7(), Kind = match.Kind, ItemId = match.ItemId, Amount = 233.24m, Discount = 4.76m };
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.MatchAsync(admin, m => m.AssignAsync(less.Id, [part]))));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, less.Id)).State);
        Assert.Equal(0m, await app.PayableAsync(admin, clear.Id));
        Assert.Equal("invalid_amount", await CodeAsync(() => app.MatchAsync(admin, m => m.AssignAsync(movement.Id, [part with { Id = null, Credit = 1m }]))));

        // two suppliers from one transfer, a part of the second only
        var one = await app.IncomingAsync(admin, new SupplierPaper { Number = "HV-2" });
        var two = await app.IncomingAsync(admin, new SupplierPaper { Number = "HV-3" });
        var sum = await app.MoveAsync(admin, account.Id, -300m, "Sammelzahlung", "HiFi-Versand", paper.Iban);
        var proposal = await app.MatchAsync(admin, m => m.ProposeAsync(sum.Id, [one.Id, two.Id]));
        Assert.Equal((0m, false, "238,62"), (proposal.Rest, proposal.CanCredit, string.Join(",", proposal.Items.Select(i => i.SuggestedAmount.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))));
        await app.MatchAsync(admin, m => m.AssignAsync(sum.Id, [.. proposal.Items.Select(i => new BankAllocationInput { Kind = i.Kind, ItemId = i.ItemId, Amount = i.SuggestedAmount })]));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, sum.Id)).State);
        Assert.Equal(176m, await app.PayableAsync(admin, one.Id) + await app.PayableAsync(admin, two.Id));
    }

    [DatabaseFact]
    public async Task What_a_crash_left_half_done_is_finished_once()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number);

        // the payment is booked, the movement does not know it yet
        await HalfAsync();
        Assert.Equal((BankTransactionState.Open, null), ((await app.MatchAsync(admin, m => m.FindAsync(movement.Id)))!.State, (await app.MatchAsync(admin, m => m.FindAsync(movement.Id)))!.Allocations[0].PaymentId));
        await app.MatchAsync(admin, m => m.AutoMatchAsync());
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);
        Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));

        // a person who assigns meanwhile finishes it too, and is told that it is done
        await HalfAsync();
        Assert.Equal("already_matched", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 1m)]))));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, movement.Id)).State);

        // nothing was booked under that name and the invoice is paid by now: the assignment goes, the movement waits
        await HalfAsync("\"PaymentId\" = NULL, \"AppId\" = gen_random_uuid()");
        await app.MatchAsync(admin, m => m.AutoMatchAsync());
        var open = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Open, 0), (open.State, open.Allocations.Count));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));

        async Task HalfAsync(string set = "\"PaymentId\" = NULL")
        {
            await app.ExecuteAsync(admin, Allocations, set);
            await app.ExecuteAsync(admin, "bank.\"BankTransaction\"", "\"State\" = 'Open', \"Assigned\" = 0");
        }
    }

    [DatabaseFact]
    public async Task A_payment_reversed_at_the_invoice_opens_the_movement()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number);
        var payment = movement.Allocations[0].PaymentId!.Value;
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(payment, new ReverseInput("Verbucht"), default));
        await PaymentsFactory.DispatchAsync(app);
        var open = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Open, 238m, true), (open.State, open.Rest, open.Allocations[0].TakenBack));
        Assert.Equal(BankEvents.TransactionUnmatched, (await app.BankEventsAsync(admin))[^1].Type);
    }

    [DatabaseFact]
    public async Task A_movement_of_a_closed_month_is_booked_today_and_counts_as_paid_on_its_day()
    {
        var (admin, account) = await app.BankAsync();
        var may = new DateOnly(2026, 5, 28);
        app.Locks[admin.CompanyId!.Value] = new DateOnly(2026, 5, 31);

        // ten days for two percent: in time on the day of the bank, too late today
        var invoice = await app.InvoiceForAsync(admin, 238m, change: d => d with { DocumentDate = new DateOnly(2026, 6, 1), CashDiscountPercent = 2m, CashDiscountDays = 5 });
        await app.SetAutoAsync(admin, false);
        var movement = await app.MoveAsync(admin, account.Id, 233.24m, "Rechnung " + invoice.Number, day: may);
        var item = await app.ItemAsync(admin, invoice.Id);
        var proposal = await app.MatchAsync(admin, m => m.ProposeAsync(movement.Id, [item.Item.Id]));
        Assert.Equal((Today, 4.76m), (proposal.BookedOn, proposal.Items[0].SuggestedDiscount));
        using var client = app.ClientAs(admin);
        Assert.Contains(
            "Mai 2026 ist festgeschrieben: Gebucht wird heute, als bezahlt gilt die Rechnung am 28.05.2026.",
            System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/bank/Assign?id={movement.Id}&item={item.Item.Id}")), StringComparison.Ordinal);

        var done = await app.MatchAsync(admin, m => m.AssignAsync(movement.Id, [new BankAllocationInput { Id = Guid.CreateVersion7(), Kind = BankItemKind.Invoice, ItemId = item.Item.Id, Amount = 233.24m, Discount = 4.76m }]));
        Assert.Equal((BankTransactionState.Matched, may), (done.State, done.BookingDate));
        var payment = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().GetAsync(done.Allocations[0].PaymentId!.Value));
        Assert.Equal((Today, may), (payment!.Date, payment.PaidOn));
        var after = await app.ItemAsync(admin, invoice.Id);
        Assert.Equal((0m, (DateOnly?)may), (after.Open, await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Payments.Data.PaymentsDbContext>().OpenItem.Where(i => i.AppId == item.Item.Id).Select(i => i.PaidDate).SingleAsync())));
        Assert.Equal(may, Assert.Single(after.Bookings, b => b.AllocationKind == AllocationKind.Payment).PaidOn);
        Assert.Contains("28.05.2026", await client.GetStringAsync("/payments/Payments/Details?id=" + payment.Id), StringComparison.Ordinal);

        // one of an open month says nothing of it
        var open = await app.InvoiceForAsync(admin, 119m);
        var now = await app.MoveAsync(admin, account.Id, 119m, "Rechnung " + open.Number);
        Assert.Null((await app.MatchAsync(admin, async m => await m.ProposeAsync(now.Id, [(await app.ItemAsync(admin, open.Id)).Item.Id]))).BookedOn);
    }

    [DatabaseFact]
    public async Task A_movement_of_a_closed_month_is_matched_by_itself_and_pays_a_supplier_too()
    {
        var (admin, account) = await app.BankAsync();
        var may = new DateOnly(2026, 5, 28);
        app.Locks[admin.CompanyId!.Value] = new DateOnly(2026, 5, 31);
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number, day: may);
        Assert.Equal(BankTransactionState.Matched, movement.State);
        var payment = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().GetAsync(movement.Allocations[0].PaymentId!.Value));
        Assert.Equal((Today, may), (payment!.Date, payment.PaidOn));

        var incoming = await app.IncomingAsync(admin, new SupplierPaper { Number = "S-28", Date = new DateOnly(2026, 6, 2) });
        await app.SetAutoAsync(admin, false);
        var paid = await app.MoveAsync(admin, account.Id, -238m, "S-28", day: may);
        var open = await app.MatchAsync(admin, m => m.CandidatesAsync(paid.Id));
        var done = await app.MatchAsync(admin, m => m.AssignAsync(paid.Id, [new BankAllocationInput { Id = Guid.CreateVersion7(), Kind = BankItemKind.Incoming, ItemId = open[0].ItemId, Amount = 238m }]));
        Assert.Equal(BankTransactionState.Matched, done.State);
        var booked = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<IPayablesReader>().PaymentsAsync(Today, Today)));
        Assert.Equal((incoming.Id, Today, may), (booked.InvoiceId, booked.Date, booked.PaidOn));
    }

    [DatabaseFact]
    public async Task Nobody_types_the_day_the_bank_booked()
    {
        var (admin, _) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var item = await app.ItemAsync(admin, invoice.Id);
        Assert.Equal("invalid_paid_day", await CodeAsync(() => app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().RecordAsync(
            new PaymentInput { Date = Today, PaidOn = Today.AddDays(-20), Amount = 238m, Allocations = [new AllocationInput(item.Item.Id, 238m)] }))));
    }

    [DatabaseFact]
    public async Task The_account_of_a_customer_is_known_after_the_first_assignment()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, 100m, contact);
        var movement = await app.MoveAsync(admin, account.Id, 100m, "Danke", "Privatkonto", CustomerIban);
        await app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, first, 100m)]));
        var second = await app.InvoiceForAsync(admin, 321m, contact);
        await app.InvoiceForAsync(admin, 321m);
        await app.SetAutoAsync(admin, false);
        var next = await app.MoveAsync(admin, account.Id, 321m, "Danke wieder", "Privatkonto", CustomerIban);
        var best = (await app.MatchAsync(admin, m => m.CandidatesAsync(next.Id)))[0];
        Assert.Equal(second.Id, best.DocumentId);
        Assert.Contains(best.Reasons, r => r.Code == "partner_iban");
    }

    [DatabaseFact]
    public async Task A_movement_without_an_invoice_is_set_aside_with_a_note()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var movement = await app.MoveAsync(admin, account.Id, 238m, "Umbuchung");
        Assert.Equal("required", await CodeAsync(() => app.MatchAsync(admin, m => m.IgnoreAsync(movement.Id, " "))));
        Assert.Equal("too_long", await CodeAsync(() => app.MatchAsync(admin, m => m.IgnoreAsync(movement.Id, new string('x', 501)))));
        var aside = await app.MatchAsync(admin, m => m.IgnoreAsync(movement.Id, "Eigenes Konto"));
        Assert.Equal((BankTransactionState.Ignored, "Eigenes Konto"), (aside.State, aside.Note));
        Assert.Empty(await app.MatchAsync(admin, m => m.CandidatesAsync(movement.Id, all: true)));
        Assert.Equal("ignored", await CodeAsync(() => app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 238m)]))));
        Assert.Equal(0, (await app.MatchAsync(admin, m => m.AutoMatchAsync())).Checked);
        var back = await app.MatchAsync(admin, m => m.ReopenAsync(movement.Id));
        Assert.Equal((BankTransactionState.Open, null), (back.State, back.Note));
        await app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, 238m)]));
        Assert.Equal("already_matched", await CodeAsync(() => app.MatchAsync(admin, m => m.IgnoreAsync(movement.Id, "x"))));
        Assert.Equal("already_matched", await CodeAsync(() => app.MatchAsync(admin, m => m.ReopenAsync(movement.Id))));
    }

    [DatabaseFact]
    public async Task The_demo_has_a_bank_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(demo);
        var admin = TestActors.Admin(context.CompanyId);
        var before = await StateAsync();
        Assert.Equal((1, 3, 1), (before.Count(t => t.State == BankTransactionState.Matched), before.Count(t => t.State == BankTransactionState.Open), before.Count(t => t.State == BankTransactionState.Ignored)));
        await seeder.RunAsync();
        Assert.Equal(before.Select(t => (t.Id, t.Revision)), (await StateAsync()).Select(t => (t.Id, t.Revision)));

        Task<IReadOnlyList<BankTransactionDto>> StateAsync() => demo.AsAsync(admin, async sp =>
            (await sp.GetRequiredService<MatBiz.Bank.Business.MatchingService>().ListAsync(new Contracts.Lists.ListRequest { PageSize = 100 })).Items);
    }
}
