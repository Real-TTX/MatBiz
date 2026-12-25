using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Used;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using MatBiz.Used.Data;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Used.UsedKit;

namespace MatBiz.Tests.Used;

/// <summary>One invoice with everything that happens to it, booked at once or afterwards (E-01): the figures are the same.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class MarginBookTests(PaymentsFactory app)
{
    private static readonly DateOnly May = new(2026, 5, 28);

    private static readonly MarginQuery Year = new(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

    [DatabaseFact]
    public async Task A_cash_discount_is_not_booked_twice_when_a_price_becomes_known_later()
    {
        // 449.00 bought for 249.00, and 300.00 whose price nobody entered
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var (known, unknown) = (await PricedAsync(admin, "Thorens", 449m, 249m), await app.SinglePieceAsync(admin, "Dual", 300m));
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [known, unknown], WithDiscount);
        var invoice = await IssueWhileOffAsync(company, draft);
        var payment = await app.PayAsync(admin, invoice.Id, 734.02m, 14.98m);
        await app.DispatchAsync();
        Assert.Equal(191.02m, (await app.TotalsAsync(admin)).Margin);

        await PriceAsync(admin, unknown, 200m);
        var rows = await RowsAsync(admin, invoice.Id);
        Assert.Equal([(known, 8.98m, 191.02m, 30.50m), (unknown, 6m, 94m, 15.01m)], Sums(rows));
        Assert.Empty((await app.TotalsAsync(admin)).Missing);

        await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch gebucht")));
        await app.DispatchAsync();
        Assert.Equal([(known, 0m, 200m, 31.93m), (unknown, 0m, 100m, 15.97m)], Sums(await RowsAsync(admin, invoice.Id)));

        static List<(Guid, decimal, decimal, decimal)> Sums(List<MarginRecord> rows) =>
            [.. rows.GroupBy(r => r.LineAppId).OrderBy(g => g.Sum(r => r.PurchasePrice)).Reverse().Select(g => (g.First().ItemAppId!.Value, g.Sum(r => r.Discount), g.Sum(r => r.Margin), g.Sum(r => r.MarginVat)))];
    }

    [DatabaseFact]
    public async Task A_discount_before_a_credit_note_counts_the_same_live_and_caught_up()
    {
        await DiscountThenCreditAsync(live: true);
        await DiscountThenCreditAsync(live: false);
    }

    private async Task DiscountThenCreditAsync(bool live)
    {
        // two of 100.00 bought for 50.00 each; 4.00 of discount, then the first one comes back: 98.00 - 50.00
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await PricedAsync(admin, "Eins", 100m, 50m), await PricedAsync(admin, "Zwei", 100m, 50m)], WithDiscount);
        if (!live)
        {
            await app.SwitchAsync(company, on: false);
        }

        var invoice = await app.IssueAsync(admin, draft);
        Tick();
        await app.PayAsync(admin, invoice.Id, 196m, 4m);
        Tick();

        // the event of the payment is still waiting when the credit note is issued
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.DispatchAsync();
        if (!live)
        {
            await app.SwitchAsync(company, on: true);
        }

        var rows = await RowsAsync(admin, invoice.Id);
        Assert.Equal(
            [(MarginRecordKind.Sale, 50m), (MarginRecordKind.Sale, 50m), (MarginRecordKind.CashDiscount, -2m), (MarginRecordKind.CashDiscount, -2m), (MarginRecordKind.CreditNote, -48m)],
            rows.Select(r => (r.Kind, r.Margin)));
        Assert.Equal((98m, 50m, 48m, 7.66m), (rows.Sum(r => r.SalePrice), rows.Sum(r => r.PurchasePrice), rows.Sum(r => r.Margin), rows.Sum(r => r.MarginVat)));
    }

    [DatabaseFact]
    public async Task Nothing_is_missing_of_a_sale_that_was_taken_back()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);

        // in francs nobody can enter a margin; the invoice of May goes back in June
        var francs = await IssueWhileOffAsync(company, await app.SaleDraftAsync(
            admin, InvoicingDocuments.Invoice, [await PricedAsync(admin, "Franken", 449m, 249m)], d => d with { Currency = "CHF", DocumentDate = May }));
        Assert.Equal(MarginGapReason.Currency, Assert.Single((await app.TotalsAsync(admin, Year)).Missing).Reason);
        await app.CancelAsync(admin, francs.Id);
        Assert.Empty((await app.TotalsAsync(admin, Year)).Missing);

        // a price is missing: in the month of the sale nothing is asked for once it is back, part of it is not enough
        var item = await app.SinglePieceAsync(admin, "Tonabnehmer", 50m, i => i with { IsUnique = false });
        var june = await IssueWhileOffAsync(company, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], Twice));
        await app.IssueAsync(admin, await app.CreditAsync(admin, june, 1m));
        Assert.Single((await app.TotalsAsync(admin, Year)).Missing);
        await app.IssueAsync(admin, await app.CreditAsync(admin, june, 1m));
        Assert.Empty((await app.TotalsAsync(admin, Year)).Missing);

        // a later month took it back: by the date of the document the margin of May is missing all the same; in the return both stand in May and are nothing, so nobody is reminded
        var may = await IssueWhileOffAsync(company, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => d with { DocumentDate = May }));
        await app.CancelAsync(admin, may.Id);
        Assert.Empty((await app.TotalsAsync(admin, Year)).Missing);
        Assert.Equal((0, (DateOnly?)null), await app.MarginAsync(admin, async m => (await m.GapsAsync(default), await m.FirstGapAsync(default))));
        var byDate = Year with { By = InvoiceDateKind.InvoiceDate };
        var gap = Assert.Single((await app.TotalsAsync(admin, byDate)).Missing);
        Assert.Equal((may.Id, MarginGapReason.PurchasePrice), (gap.DocumentId, gap.Reason));

        // the events and catching up bring none of them back
        await app.DispatchAsync();
        await app.SwitchAsync(company, on: false);
        await app.SwitchAsync(company, on: true);
        Assert.Equal(gap.Id, Assert.Single((await app.TotalsAsync(admin, byDate)).Missing).Id);
        await app.CloseAsync(admin, gap.Id, 20m);
        Assert.Equal((30m, 0), await app.TotalsAsync(admin, new MarginQuery(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31), InvoiceDateKind.InvoiceDate)) is var before ? (before.Margin, before.Missing.Count) : default);
        Assert.Equal(-30m, (await app.TotalsAsync(admin, June with { By = InvoiceDateKind.InvoiceDate })).Margin);

        static DocumentInput Twice(DocumentInput input) => input with { Lines = [.. input.Lines!.Select(l => l with { Quantity = 2m })] };
    }

    [DatabaseFact]
    public async Task A_sale_and_its_credit_note_in_two_months_of_the_return_wait_for_the_price()
    {
        // delivered in May, invoiced in June and taken back whole in June: the same month by both dates of the documents, not by the day of the tax
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var item = await app.SinglePieceAsync(admin, "Tonabnehmer", 50m);
        var invoice = await IssueWhileOffAsync(company, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => d with { DocumentDate = new DateOnly(2026, 6, 2), SupplyDate = May }));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));

        var inMay = new MarginQuery(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));
        foreach (var month in new[] { inMay, June })
        {
            Assert.Equal((invoice.Id, May), Assert.Single((await app.TotalsAsync(admin, month)).Missing) is var gap ? (gap.DocumentId, gap.TaxDay) : default);
        }

        Assert.Equal((1, (DateOnly?)new DateOnly(2026, 5, 1)), await app.MarginAsync(admin, async m => (await m.GapsAsync(default), await m.FirstGapAsync(default))));
        await app.CloseAsync(admin, (await app.TotalsAsync(admin, June)).Missing[0].Id, 20m);
        Assert.Equal((30m, -30m), ((await app.TotalsAsync(admin, inMay)).Margin, (await app.TotalsAsync(admin, June)).Margin));
    }

    [DatabaseFact]
    public async Task The_tax_of_a_sale_caught_up_is_that_of_the_company_when_it_was_issued()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        await IssueWhileOffAsync(
            company,
            await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await PricedAsync(admin, "Thorens", 449m, 249m)]),
            () => app.AsAsync(admin, async sp =>
            {
                var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
                await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, master.ToInput() with { SmallBusiness = true }, master.Revision);
            }));
        var entry = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal((19m, 168.07m, 31.93m), (entry.RatePercent, entry.MarginNet, entry.MarginVat));
    }

    [DatabaseFact]
    public async Task An_invoice_dated_before_the_voucher_has_its_margin_with_the_issue()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m);
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => d with { DocumentDate = Today.AddDays(-1) });
        await app.BuyAsync(admin, item, 249m, Today);
        await app.IssueAsync(admin, draft);
        await app.DispatchAsync();
        Assert.Equal((31.93m, 0), await app.TotalsAsync(admin) is var totals ? (totals.MarginVat, totals.Missing.Count) : default);
    }

    [DatabaseFact]
    public async Task A_voucher_stays_while_a_sale_rests_on_its_price()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m);
        var first = await app.BuyAsync(admin, item, 249m);
        var sold = await app.SellAsync(admin, item);
        var second = await app.BuyAsync(admin, item, 300m, Today);
        Assert.Equal([UsedError.PieceSold], await CancelVoucherAsync(admin, first));

        // the invoice went back: nothing rests on it any more, and the piece keeps what was paid last
        await app.CancelAsync(admin, sold.Id);
        Assert.Empty(await CancelVoucherAsync(admin, first));
        Assert.Equal((300m, second.Id), await app.PieceAsync(admin, item) is var piece ? (piece.PurchasePrice, piece.VoucherId) : default);

        // several of a kind: the second voucher has the same price, the sale rests on the first one
        var many = await app.SinglePieceAsync(admin, "Tonabnehmer", 50m, i => i with { IsUnique = false });
        var ten = await app.BuyAsync(admin, many, 10m);
        var three = await app.SellAsync(admin, many);
        var more = await app.BuyAsync(admin, many, 10m);
        Assert.Equal([UsedError.PieceSold], await CancelVoucherAsync(admin, ten));
        Assert.Empty(await CancelVoucherAsync(admin, more));
        await app.IssueAsync(admin, await app.CreditAsync(admin, three, 1m));
        Assert.Empty(await CancelVoucherAsync(admin, ten));
    }

    [DatabaseFact]
    public async Task Cancelling_the_voucher_in_between_opens_no_sale_from_before_it()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        await app.SellAsync(admin, item);
        var second = await app.BuyAsync(admin, item, 260m, Today);
        var again = await app.SellAsync(admin, item);
        await app.BuyAsync(admin, item, 270m, Today);

        // the second sale is taken back, so nothing rests on the second voucher; the piece came in with the third one
        await app.CancelAsync(admin, again.Id);
        Assert.Empty(await CancelVoucherAsync(admin, second));
        Assert.Equal((UsedItemStatus.Available, 270m), await app.PieceAsync(admin, item) is var piece ? (piece.Status, piece.PurchasePrice!.Value) : default);
        await app.SellAsync(admin, item);
    }

    [DatabaseFact]
    public async Task The_bookings_of_a_document_come_in_the_order_they_were_made()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceForAsync(admin, await app.CustomerAsync(admin), WithDiscount);
        var other = await app.InvoiceForAsync(admin, await app.CustomerAsync(admin), null);
        await app.DispatchAsync();
        var paid = await app.PayAsync(admin, invoice.Id, 233.24m, 4.76m);
        Tick();
        await app.PayAsync(admin, other.Id, 10m);
        await app.PayAsync(admin, p => p.ReverseAsync(paid.Id, new ReverseInput("Falsch", Today)));
        var found = await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsOfAsync([invoice.Id]));
        Assert.Equal([(paid.Id, (Guid?)null, 4.76m), (found[1].Id, paid.Id, -4.76m)], found.Select(p => (p.Id, p.ReversesId, p.Allocations.Single(a => a.Kind == AllocationKind.CashDiscount).Amount)));
        Assert.True(found[0].BookedAt < found[1].BookedAt);
        Assert.Empty(await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsOfAsync([])));
    }

    /// <summary>
    /// The same credit notes, cash discounts and reversals in the same order, once with the module on and once with it off for a while and a price that is entered later:
    /// the entries are the same, they add up, and everything taken back leaves nothing.
    /// </summary>
    [DatabaseFact]
    public async Task Whatever_happens_to_an_invoice_live_and_caught_up_are_the_same()
    {
        for (var seed = 1; seed <= 4; seed++)
        {
            var live = await PlayAsync(seed, onAt: null);
            Assert.Equal(live, await PlayAsync(seed, onAt: seed * 2));
            Assert.Contains(live, e => e.Kind == MarginRecordKind.CashDiscount);
            Assert.Contains(live, e => e.Kind == MarginRecordKind.CreditNote);
        }
    }

    private sealed record Booked(int Line, int Step, MarginRecordKind Kind, decimal Quantity, decimal Discount, decimal SalePrice, decimal PurchasePrice, decimal Margin, decimal Vat);

    /// <summary>Plays the steps of a seed; <paramref name="onAt"/>: the module is off from the issue until before this step, and the last price is entered two steps later.</summary>
    private async Task<List<Booked>> PlayAsync(int seed, int? onAt)
    {
        var random = new Random(seed);
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        Guid[] items =
        [
            await PricedAsync(admin, "Einzeln", 449m, 249.50m),
            await PricedAsync(admin, "Drei", 33.33m, 20.01m, unique: false),
            await app.SinglePieceAsync(admin, "Zwei", 151.77m, i => i with { IsUnique = false, PurchasePrice = onAt is null ? 80.05m : null }),
        ];
        decimal[] left = [1m, 3m, 2m];
        var draft = await app.SaleDraftAsync(
            admin, InvoicingDocuments.Invoice, items, d => WithDiscount(d) with { DiscountPercent = 3m, Lines = [.. d.Lines!.Select((l, i) => l with { Quantity = left[i] })] });
        if (onAt is not null)
        {
            await app.SwitchAsync(company, on: false);
        }

        var invoice = await app.IssueAsync(admin, draft);
        await app.DispatchAsync();
        var steps = new Dictionary<Guid, int> { [invoice.Id] = 0 };
        Guid? standing = null;
        for (var step = 1; step <= 11; step++)
        {
            Tick();
            if (step == onAt)
            {
                await app.SwitchAsync(company, on: true);
            }

            if (step == onAt + 2)
            {
                await PriceAsync(admin, items[2], 80.05m);
            }

            // the payment and the credit note come in every run, the rest as it falls
            var what = step switch { 2 => 1, 3 => 0, _ => random.Next(3) };
            var line = Enumerable.Range(0, 3).OrderBy(_ => random.Next()).FirstOrDefault(i => left[i] > (i == 2 ? 1m : 0m), -1);
            if (what == 0 && line >= 0)
            {
                left[line]--;
                var note = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, [.. Enumerable.Range(0, 3).Select(i => i == line ? 1m : 0m)]));
                steps[note.Id] = step;
                await app.DispatchAsync();
            }
            else if (what == 1 && standing is null && (await app.ItemOfAsync(admin, invoice.Id)).Item is { Open: > 1m } item)
            {
                // its event waits: a credit note may be issued before it is handed out
                var proposal = await app.PayAsync(admin, p => p.ProposeAsync(new PaymentProposalQuery(invoice.ContactId, null, Today, [item.Id])));
                standing = (await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = proposal.Amount, Allocations = proposal.ToAllocations() }))).Id;
                steps[standing.Value] = step;
            }
            else if (what == 2 && standing is { } paid)
            {
                steps[(await app.PayAsync(admin, p => p.ReverseAsync(paid, new ReverseInput("Zurueck")))).Id] = step;
                standing = null;
            }
        }

        await app.DispatchAsync();
        var rows = await RowsAsync(admin, invoice.Id);
        foreach (var line in rows.GroupBy(r => r.LineAppId))
        {
            var sale = Assert.Single(line, r => r.Kind == MarginRecordKind.Sale);
            var state = MarginScheme.State(new MarginSale(sale.Quantity, sale.SalePrice, sale.PurchasePrice, sale.RatePercent), left[Position(sale)], line.Sum(r => r.Discount));
            Assert.Equal(state, new MarginAmounts(line.Sum(r => r.Quantity), line.Sum(r => r.SalePrice), line.Sum(r => r.PurchasePrice), line.Sum(r => r.Margin), line.Sum(r => r.MarginNet), line.Sum(r => r.MarginVat)));
        }

        // what the payments say of the discount is what the lines have
        var payments = await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsOfAsync([.. steps.Keys]));
        Assert.All(payments, p => Assert.Equal(p.Allocations.Where(a => a.Kind == AllocationKind.CashDiscount).Sum(a => a.Amount), rows.Where(r => r.SourceAppId == p.Id).Sum(r => r.Discount)));

        // once more changes nothing
        await app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<MarginBook>().CatchUpAsync(CancellationToken.None));
        Assert.Equal(rows.Select(r => r.AppId), (await RowsAsync(admin, invoice.Id)).Select(r => r.AppId));

        // all of it back: nothing is left
        Tick();
        if (left.Sum() > 0m)
        {
            await app.CancelAsync(admin, invoice.Id);
        }

        await app.DispatchAsync();
        var end = await RowsAsync(admin, invoice.Id);
        Assert.All(end.GroupBy(r => r.LineAppId), l => Assert.Equal((0m, 0m, 0m, 0m, 0m), (l.Sum(r => r.Quantity), l.Sum(r => r.SalePrice), l.Sum(r => r.Margin), l.Sum(r => r.MarginVat), l.Sum(r => r.Discount))));
        return [.. rows.Select(r => new Booked(Position(r), steps[r.SourceAppId], r.Kind, r.Quantity, r.Discount, r.SalePrice, r.PurchasePrice, r.Margin, r.MarginVat)).OrderBy(b => b.Line).ThenBy(b => b.Step)];

        int Position(MarginRecord row) => Array.IndexOf(items, row.ItemAppId!.Value);
    }

    /// <summary>A moment later: things happen one after the other.</summary>
    private void Tick() => app.Clock.Advance(TimeSpan.FromSeconds(1));

    private async Task<Guid> PricedAsync(BizActor actor, string name, decimal gross, decimal cost, bool unique = true) =>
        await app.SinglePieceAsync(actor, name, gross, i => i with { IsUnique = unique, PurchasePrice = cost });

    private Task PriceAsync(BizActor actor, Guid item, decimal cost) => app.PiecesAsync(actor, async p =>
    {
        var piece = (await p.GetAsync(item))!;
        return await p.SaveAsync(item, new UsedItemInput { Revision = piece.Revision, Condition = piece.Condition, SerialNumber = piece.SerialNumber, IsUnique = piece.IsUnique, MarginScheme = true, PurchasePrice = cost });
    });

    private async Task<DocumentDto> IssueWhileOffAsync(long company, DocumentDto draft, Func<Task>? then = null)
    {
        await app.SwitchAsync(company, on: false);
        var invoice = await app.IssueAsync(TestActors.Admin(company), draft);
        await (then?.Invoke() ?? Task.CompletedTask);
        await app.SwitchAsync(company, on: true);
        return invoice;
    }

    private Task<IReadOnlyList<string>> CancelVoucherAsync(BizActor actor, DocumentDto voucher) => ProblemsAsync(() => app.ActAsync(actor, voucher, VoucherActions.Cancel, "Falsch"));

    private Task<List<MarginRecord>> RowsAsync(BizActor actor, Guid invoice) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<UsedDbContext>().MarginRecord.AsNoTracking().Where(r => r.InvoiceAppId == invoice).OrderBy(r => r.Id).ToListAsync());
}
