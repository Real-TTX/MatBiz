using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>What is open of an invoice: payments (as V-10 will tell them), credit notes, both at the same moment, and what other modules read.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingBalanceTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task An_older_balance_does_not_overwrite_a_newer_one()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);

        // the end of generation 2's first test: 200.00 of 238.00 are paid
        var partly = (await ApplyAsync(admin, invoice.Id, new BalanceInput(200m, 5, Today, 1)))!;
        Assert.Equal((200m, 38m, 1, 5L), (partly.Paid, partly.Open, partly.DunningLevel, partly.Sequence));
        var stored = await app.GetAsync(admin, invoice.Id);
        Assert.Equal((InvoiceStates.PartiallyPaid, true), (stored.State, stored.Revision > invoice.Revision));

        foreach (var sequence in new[] { 4L, 5L, 0L })
        {
            Assert.Equal(partly, await ApplyAsync(admin, invoice.Id, new BalanceInput(0m, sequence)));
        }

        Assert.Equal(stored.Revision, (await app.GetAsync(admin, invoice.Id)).Revision);

        // a newer one may take everything back: the payment bounced
        Assert.Equal((238m, InvoiceStates.Issued), ((await ApplyAsync(admin, invoice.Id, new BalanceInput(0m, 6)))!.Open, (await app.GetAsync(admin, invoice.Id)).State));
    }

    [DatabaseFact]
    public async Task A_paid_balance_publishes_paid_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await ApplyAsync(admin, invoice.Id, new BalanceInput(100m, 1));
        Assert.Equal(0, await PaidEventsAsync(company));

        // with 2 % cash discount taken; the day is that of the payment
        await ApplyAsync(admin, invoice.Id, new BalanceInput(233.24m, 2, Today.AddDays(-1), 0, 4.76m));
        var balance = await app.BalanceAsync(admin, invoice.Id);
        Assert.Equal((0m, 4.76m, Today.AddDays(-1)), (balance.Open, balance.Settled, balance.PaidDate));
        Assert.Equal((InvoiceStates.Paid, 1), ((await app.GetAsync(admin, invoice.Id)).State, await PaidEventsAsync(company)));

        // the same event again, another one that changes nothing about it, and a payment too much: still once
        await ApplyAsync(admin, invoice.Id, new BalanceInput(233.24m, 2, Today, 0, 4.76m));
        await ApplyAsync(admin, invoice.Id, new BalanceInput(233.24m, 3, Today, 0, 4.76m));
        await ApplyAsync(admin, invoice.Id, new BalanceInput(250m, 4, Today, 0, 4.76m));
        Assert.Equal((-16.76m, 1), ((await app.BalanceAsync(admin, invoice.Id)).Open, await PaidEventsAsync(company)));

        // open again and paid again: told again
        await ApplyAsync(admin, invoice.Id, new BalanceInput(100m, 5));
        await ApplyAsync(admin, invoice.Id, new BalanceInput(238m, 6));
        Assert.Equal(2, await PaidEventsAsync(company));
        var paid = (await app.EventsAsync(company)).Last(e => e.Type == InvoicingEvents.InvoicePaid).Event;
        Assert.Equal((invoice.Id, InvoiceStates.Paid, 238m), (paid.AppId, paid.State, paid.Payable));
    }

    [DatabaseFact]
    public async Task A_credit_note_lowers_what_is_open_and_too_much_paid_is_shown()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 10m, 10m)); // 119.00
        await ApplyAsync(admin, invoice.Id, new BalanceInput(83.30m, 1));

        // three of ten go back: what was open is exactly settled by it
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 3m));
        Assert.Equal((0m, InvoiceStates.Paid, 1), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.GetAsync(admin, invoice.Id)).State, await PaidEventsAsync(company)));

        // two more: 23.80 were paid too much, and the next balance of the payments does not lose the credit notes
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 2m));
        Assert.Equal(-23.80m, (await app.BalanceAsync(admin, invoice.Id)).Open);
        await ApplyAsync(admin, invoice.Id, new BalanceInput(83.30m, 2));
        Assert.Equal((-59.50m, -23.80m), ((await app.BalanceAsync(admin, invoice.Id)).Credited, (await app.BalanceAsync(admin, invoice.Id)).Open));

        // cancelled although money came in: everything of it is to be given back, and giving it back settles it
        Assert.Equal(InvoiceStates.Cancelled, (await app.CancelAsync(admin, invoice.Id)).State);
        Assert.Equal(-83.30m, (await app.BalanceAsync(admin, invoice.Id)).Open);
        await ApplyAsync(admin, invoice.Id, new BalanceInput(0m, 3));
        Assert.Equal((0m, InvoiceStates.Cancelled), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.GetAsync(admin, invoice.Id)).State));
        Assert.Equal(1, await PaidEventsAsync(company));
    }

    [DatabaseFact]
    public async Task A_balance_goes_to_an_issued_invoice_of_the_company_only()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DraftAsync(admin);
        var invoice = await app.InvoiceAsync(admin);
        await app.CancelAsync(admin, invoice.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        foreach (var id in new[] { draft.Id, credit.Id, Guid.NewGuid() })
        {
            Assert.Null(await ApplyAsync(admin, id, new BalanceInput(1m, 1)));
        }

        var other = await app.InvoiceAsync(admin);
        Assert.Null(await ApplyAsync(TestActors.Admin(await app.CompanyAsync()), other.Id, new BalanceInput(1m, 1)));
        Assert.Equal(0m, (await app.BalanceAsync(admin, other.Id)).Paid);

        // whoever books the payment need not write invoices
        Assert.Equal(1m, (await ApplyAsync(TestActors.Person(company), other.Id, new BalanceInput(1m, 1)))!.Paid);
    }

    // ----------------------------------------------------------------------------------------------------------------- at the same moment

    [DatabaseFact]
    public async Task Two_part_invoices_issued_at_the_same_moment_get_their_numbers_and_their_share()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 100m }, Line("Lautsprecher", 9m, 111.11m));
        var (first, second) = (await app.PartAsync(admin, order, 4m), await app.PartAsync(admin, order, 5m));
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(300);
        var issued = await Task.WhenAll(app.IssueAsync(admin, first), app.IssueAsync(admin, second));
        app.Probe.IssueDelay.Clear();

        Assert.Equal(["RE-2026-0001", "RE-2026-0002"], issued.Select(i => i.Number!).Order(StringComparer.Ordinal));
        Assert.Equal((order.Totals.Net, order.Totals.Discount), (issued.Sum(i => i.Totals.Net), issued.Sum(i => i.Totals.Discount)));
        Assert.Equal(2, (await app.EventsAsync(company)).Count(e => e.Type == InvoicingEvents.InvoiceIssued));
    }

    [DatabaseFact]
    public async Task Two_parts_that_want_the_same_pieces_never_both_go_out()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 9m, 100m));
        var drafts = new List<Contracts.Documents.DocumentDto>();
        foreach (var part in new[] { await app.PartAsync(admin, order, 4m), await app.PartAsync(admin, order, 5m) })
        {
            // both typed over to 6 of 9
            var input = DocumentInputs.From(part);
            drafts.Add(await app.DocsAsync(admin, d => d.UpdateAsync(part.Id, input with { Lines = [.. input.Lines.Select(l => l with { Quantity = 6m })] }, part.Revision)));
        }

        // a draft holds its pieces too: six and six of nine are too many for both, whoever is first
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(200);
        var codes = await Task.WhenAll(drafts.Select(d => CodeAsync(() => app.IssueAsync(admin, d))));
        app.Probe.IssueDelay.Clear();
        Assert.All(codes, code => Assert.Equal("document_problems", code));
        Assert.All(await Task.WhenAll(drafts.Select(d => app.GetAsync(admin, d.Id))), d => Assert.Equal((InvoiceStates.Draft, null), (d.State, d.Number)));

        // without the other one it goes through, and then three are left
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(drafts[1].Id, drafts[1].Revision);
            return true;
        });
        Assert.Equal("RE-2026-0001", (await app.IssueAsync(admin, drafts[0])).Number);
        Assert.Equal(3m, Assert.Single(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Open);
    }

    [DatabaseFact]
    public async Task A_cancellation_and_a_credit_note_at_the_same_moment_never_take_back_twice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(150);
        try
        {
            for (var round = 0; round < 4; round++)
            {
                var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 10m, 10m));
                var draft = round % 2 == 0 ? await app.CreditAsync(admin, invoice, 3m) : null;

                // with a draft that is issued now, or with one made and issued now
                var credit = CodeAsync(async () => await app.IssueAsync(admin, draft ?? await app.CreditAsync(admin, invoice, 3m)));
                var cancel = CodeAsync(() => app.DocsAsync(admin, d => d.TransitionAsync(invoice.Id, InvoiceActions.Cancel, null, "Falsch")));
                var codes = await Task.WhenAll(credit, cancel);

                var (now, balance, notes) = (await app.GetAsync(admin, invoice.Id), await app.BalanceAsync(admin, invoice.Id), await app.CreditNotesAsync(admin, invoice.Id));
                var issued = notes.Where(n => n.IssuedAt is not null).ToList();
                var context = $"round {round}: {string.Join(", ", codes.Select(c => c ?? "ok"))}, {now.State}, {issued.Count} issued";
                Assert.True(codes.Any(c => c is null), context);
                Assert.True(balance.Credited == issued.Sum(n => n.Totals.Payable), context);
                Assert.True(now.Phase == DocumentPhase.Cancelled ? balance.Credited == -119m : balance.Credited is 0m or -35.70m, context);
                Assert.True(codes[1] is null == (now.Phase == DocumentPhase.Cancelled), context);
            }
        }
        finally
        {
            app.Probe.IssueDelay.Clear();
        }
    }

    [DatabaseFact]
    public async Task A_payment_and_a_credit_note_at_the_same_moment_both_count()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 10m, 10m));
        var draft = await app.CreditAsync(admin, invoice, 5m);
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(200);
        await Task.WhenAll(app.IssueAsync(admin, draft), ApplyAsync(admin, invoice.Id, new BalanceInput(59.50m, 1)), ApplyAsync(admin, invoice.Id, new BalanceInput(59.50m, 1)));
        app.Probe.IssueDelay.Clear();
        var balance = await app.BalanceAsync(admin, invoice.Id);
        Assert.Equal((-59.50m, 59.50m, 0m), (balance.Credited, balance.Paid, balance.Open));
        Assert.Equal((InvoiceStates.Paid, 1), ((await app.GetAsync(admin, invoice.Id)).State, await PaidEventsAsync(company)));
    }

    // ------------------------------------------------------------------------------------------------------------------- IInvoiceReader

    [DatabaseFact]
    public async Task Other_modules_read_what_was_issued_with_its_signs()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.DraftAsync(admin); // never told
        var standing = await app.InvoiceAsync(admin); // 238.00
        var cancelled = await app.InvoiceAsync(admin, Line("Lautsprecher", 1m, 100m));
        await app.CancelAsync(admin, cancelled.Id);
        var early = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Montage", 1m, 50m)) with { DocumentDate = Today.AddDays(5), SupplyDate = Today.AddDays(-20) };
        var later = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, early)));

        // a person without any right of the module: the caller checks its own
        var month = (From: new DateOnly(2026, 6, 1), To: new DateOnly(2026, 6, 30));
        var reader = TestActors.Person(company);
        var all = await ReadAsync(reader, r => r.IssuedAsync(month.From, month.To));
        Assert.Equal([standing.Id, cancelled.Id, later.Id], all.Where(i => i.Invoice.TypeId == InvoicingDocuments.Invoice).Select(i => i.Invoice.AppId));
        Assert.Equal((DocumentPhase.Cancelled, 119m), (all.Single(i => i.Invoice.AppId == cancelled.Id).Phase, all.Single(i => i.Invoice.AppId == cancelled.Id).Invoice.Gross));
        var credit = Assert.Single(all, i => i.Invoice.TypeId == InvoicingDocuments.CreditNote);
        Assert.Equal((-119m, cancelled.Id, null), (credit.Invoice.Gross, credit.Invoice.CounterOfAppId!.Value, credit.Balance));
        Assert.Equal(standing.Totals.Gross + later.Totals.Gross, all.Sum(i => i.Invoice.Gross));
        Assert.Equal(238m, all[0].Balance!.Open);

        // by the day of supply the last one belongs to May
        Assert.DoesNotContain(await ReadAsync(reader, r => r.IssuedAsync(month.From, month.To, InvoiceDateKind.SupplyDate)), i => i.Invoice.AppId == later.Id);
        Assert.Equal(later.Id, Assert.Single(await ReadAsync(reader, r => r.IssuedAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31), InvoiceDateKind.SupplyDate))).Invoice.AppId);

        // open: what is still owed until a day, and what was paid too much; nothing of a cancelled one
        Assert.Equal([standing.Id, later.Id], (await ReadAsync(reader, r => r.OpenAsync())).Select(i => i.Invoice.AppId));
        Assert.Equal([standing.Id], (await ReadAsync(reader, r => r.OpenAsync(Today))).Select(i => i.Invoice.AppId));
        await ApplyAsync(admin, standing.Id, new BalanceInput(238m, 1));
        await ApplyAsync(admin, later.Id, new BalanceInput(100m, 1));
        Assert.Equal((later.Id, -40.50m), (await ReadAsync(reader, r => r.OpenAsync())).Select(i => (i.Invoice.AppId, i.Balance!.Open)).Single());

        Assert.Equal(standing.Number, (await ReadAsync(reader, r => r.GetAsync(standing.Id)))!.Invoice.Number);
        Assert.Null(await ReadAsync(reader, r => r.GetAsync(Guid.NewGuid())));
        Assert.Empty(await ReadAsync(TestActors.Admin(await app.CompanyAsync()), r => r.IssuedAsync(month.From, month.To)));

        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            Assert.False(await ReadAsync(reader, r => Task.FromResult(r.Available)));
            Assert.Empty(await ReadAsync(reader, r => r.IssuedAsync(month.From, month.To)));
            Assert.Empty(await ReadAsync(reader, r => r.OpenAsync()));
            Assert.Null(await ReadAsync(reader, r => r.GetAsync(standing.Id)));
        });
        Assert.True(await ReadAsync(reader, r => Task.FromResult(r.Available)));
    }

    private Task<InvoiceBalanceDto?> ApplyAsync(BizActor actor, Guid invoice, BalanceInput input) => app.InvoicesAsync(actor, i => i.ApplyBalanceAsync(invoice, input));

    private Task<T> ReadAsync<T>(BizActor actor, Func<IInvoiceReader, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<IInvoiceReader>()));

    private async Task<int> PaidEventsAsync(long company) => (await app.EventsAsync(company)).Count(e => e.Type == InvoicingEvents.InvoicePaid);
}
