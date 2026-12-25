using System.Net;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What is open to suppliers and what was paid (W-04), and the read contracts tax, DATEV and accounting work with.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class PayablesTests(PurchasingFactory app)
{
    private const string Api = PurchasingFactory.Api;

    private static readonly DateOnly Today = new(2026, 6, 15);

    private Task<T> PayablesAsync<T>(BizActor actor, Func<PayablesService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PayablesService>()));

    private Task<SupplierPaymentDto> PayAsync(BizActor actor, Guid invoice, decimal amount, decimal discount = 0m, DateOnly? date = null, Guid? id = null) =>
        PayablesAsync(actor, p => p.PayAsync(invoice, new SupplierPaymentInput { Id = id, Amount = amount, CashDiscount = discount, Date = date, Method = "transfer", Reference = "SEPA 1" }));

    private async Task<PayableDto> BalanceAsync(BizActor actor, Guid invoice) => (await PayablesAsync(actor, p => p.GetAsync(invoice)))!.Balance;

    private async Task<(BizActor Admin, long Company, Contracts.Contacts.ContactDto Supplier)> StartAsync()
    {
        var (company, admin) = await app.CompanyAsync();
        return (admin, company.Id, await app.VendorAsync(admin));
    }

    [DatabaseFact]
    public async Task Part_payments_add_up_to_paid()
    {
        var (admin, company, _) = await StartAsync();
        var draft = await app.ImportAsync(admin, new SupplierPaper());
        Assert.Equal("not_approved", await DeliveryKit.CodeAsync(() => PayAsync(admin, draft.Id, 10m)));
        Assert.Null(await PayablesAsync(admin, p => p.GetAsync(draft.Id)));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        Assert.Equal(238m, (await BalanceAsync(admin, draft.Id)).Open);

        // what no booking can be
        foreach (var (amount, day, code) in new[] { (0m, Today, "invalid_amount"), (-1m, Today, "invalid_amount"), (1.234m, Today, "invalid_amount"), (238.01m, Today, "exceeds_open"), (1m, Today.AddDays(1), "date_future") })
        {
            Assert.Equal(code, await DeliveryKit.CodeAsync(() => PayAsync(admin, draft.Id, amount, date: day)));
        }

        Assert.Equal("unknown_method", await DeliveryKit.CodeAsync(() => PayablesAsync(admin, p => p.PayAsync(draft.Id, new SupplierPaymentInput { Amount = 1m, Method = "barter" }))));
        var first = await PayAsync(admin, draft.Id, 100m, date: new DateOnly(2026, 6, 12));
        Assert.Equal((SupplierPaymentKind.Payment, 100m, "transfer", "\u00dcberweisung", "SEPA 1", "RE-4711", true), (first.Kind, first.Amount, first.Method, first.MethodName, first.Reference, first.ExternalNumber, first.CanReverse));
        Assert.Equal(PurchaseInvoiceStates.PartiallyPaid, await app.StateAsync(admin, draft.Id));
        Assert.Equal("exceeds_open", await DeliveryKit.CodeAsync(() => PayAsync(admin, draft.Id, 138.01m)));
        Assert.Empty(await app.EventsAsync<PurchaseInvoiceEvent>(company, PurchasingEvents.InvoicePaid));

        await PayAsync(admin, draft.Id, 138m);
        Assert.Equal(PurchaseInvoiceStates.Paid, await app.StateAsync(admin, draft.Id));
        var balance = await BalanceAsync(admin, draft.Id);
        Assert.Equal((0m, 238m, SettlementState.Settled, (DateOnly?)Today, false), (balance.Open, balance.Paid, balance.State, balance.PaidDate, balance.Overdue));
        Assert.Equal("nothing_open", await DeliveryKit.CodeAsync(() => PayAsync(admin, draft.Id, 1m)));
        var paid = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company, PurchasingEvents.InvoicePaid));
        Assert.Equal((draft.Id, PurchaseInvoiceStates.Paid, 238m), (paid.InvoiceId, paid.State, paid.Payable));

        // the bookings stay, a reversal is one of its own
        var back = await PayablesAsync(admin, p => p.ReverseAsync(first.Id, new ReverseInput("falsches Konto")));
        Assert.Equal((-100m, (Guid?)first.Id, "falsches Konto", false), (back.Amount, back.ReversesId, back.Reason, back.CanReverse));
        Assert.Equal(PurchaseInvoiceStates.PartiallyPaid, await app.StateAsync(admin, draft.Id));
        var told = Assert.Single(await app.EventsAsync<SupplierPaymentEvent>(company, PurchasingEvents.PaymentReversed));
        Assert.Equal((back.Id, first.Id, draft.Id, "RE-4711", -100m, "EUR", "falsches Konto"), (told.Id, told.ReversesId, told.InvoiceId, told.ExternalNumber, told.Amount, told.Currency, told.Reason));
        Assert.Equal("already_reversed", await DeliveryKit.CodeAsync(() => PayablesAsync(admin, p => p.ReverseAsync(first.Id, new ReverseInput("noch einmal")))));
        Assert.Equal("is_reversal", await DeliveryKit.CodeAsync(() => PayablesAsync(admin, p => p.ReverseAsync(back.Id, new ReverseInput("noch einmal")))));
        Assert.Equal("required", await DeliveryKit.CodeAsync(() => RequiredAsync(admin, draft.Id)));
        var all = (await PayablesAsync(admin, p => p.GetAsync(draft.Id)))!;
        Assert.Equal((3, 100m, true), (all.Payments.Count, all.Balance.Open, all.CanPay));
        Assert.Equal(back.Id, all.Payments.Single(p => p.Id == first.Id).ReversedById);
        await PayAsync(admin, draft.Id, 100m);
        Assert.Equal(2, (await app.EventsAsync<PurchaseInvoiceEvent>(company, PurchasingEvents.InvoicePaid)).Count);
        Assert.Single(await app.EventsAsync<SupplierPaymentEvent>(company, PurchasingEvents.PaymentReversed));
    }

    private async Task RequiredAsync(BizActor admin, Guid invoice)
    {
        var second = (await PayablesAsync(admin, p => p.GetAsync(invoice)))!.Payments.First(p => p is { ReversesId: null, ReversedById: null });
        await PayablesAsync(admin, p => p.ReverseAsync(second.Id, new ReverseInput(null)));
    }

    [DatabaseFact]
    public async Task Cash_discount_settles_the_rest_and_lowers_the_input_tax()
    {
        var (admin, _, _) = await StartAsync();
        var paper = new SupplierPaper { Lines = [new("Geraet", 1m, 1000m), new("Buch", 1m, 100m, Percent: 7m)], Terms = "#SKONTO#TAGE=10#PROZENT=2.00#", Date = new DateOnly(2026, 6, 6) };
        var invoice = await app.ApprovedAsync(admin, paper);
        var balance = await BalanceAsync(admin, invoice.Id);
        Assert.Equal((1297m, 25.94m, 2m, (DateOnly?)new DateOnly(2026, 6, 16)), (balance.Open, balance.CashDiscount, balance.CashDiscountPercent, balance.CashDiscountUntil));

        Assert.Equal("discount_rest", await DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 1000m, 20m)));
        Assert.Equal("discount_too_high", await DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 1270m, 27m)));
        var payment = await PayAsync(admin, invoice.Id, 1271.06m, 25.94m);
        Assert.Equal(PurchaseInvoiceStates.Paid, await app.StateAsync(admin, invoice.Id));

        // 23.80 at 19 % and 2.14 at 7 %: net and tax of each rate fall
        Assert.Equal([(19m, 20m, 3.8m), (7m, 2m, 0.14m)], payment.DiscountTaxes.Select(t => (t.Percent, t.Net, t.Tax)));
        Assert.All(payment.DiscountTaxes, t => Assert.Equal(TaxCaseKeys.Input, t.TaxCase));
        var back = await PayablesAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("zurueck")));
        Assert.Equal((-25.94m, -22m, -3.94m), (back.CashDiscount, back.DiscountTaxes.Sum(t => t.Net), back.DiscountTaxes.Sum(t => t.Tax)));
        Assert.Equal((1297m, 0m), ((await BalanceAsync(admin, invoice.Id)).Open, (await BalanceAsync(admin, invoice.Id)).Discount));

        // the day after the last one there is none
        var late = await app.ApprovedAsync(admin, paper with { Number = "RE-2", Date = new DateOnly(2026, 6, 1) });
        Assert.Equal(0m, (await BalanceAsync(admin, late.Id)).CashDiscount);
        Assert.Equal("discount_late", await DeliveryKit.CodeAsync(() => PayAsync(admin, late.Id, 1271.06m, 25.94m)));

        // paid within the period and booked later is in time
        Assert.Equal(25.94m, (await PayAsync(admin, late.Id, 1271.06m, 25.94m, new DateOnly(2026, 6, 11))).CashDiscount);

        // at section 13b only the base falls: there is no tax in the price
        var reverse = await app.ApprovedAsync(admin, new SupplierPaper
        {
            Number = "RE-3", Date = new DateOnly(2026, 6, 6), Terms = paper.Terms, SellerVat = SupplierInvoiceKit.VatId, Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge",
        });
        var part = Assert.Single((await PayAsync(admin, reverse.Id, 980m, 20m)).DiscountTaxes);
        Assert.Equal((TaxCaseKeys.InputReverseCharge, 20m, 0m), (part.TaxCase, part.Net, part.Tax));
    }

    [DatabaseFact]
    public async Task Two_payments_at_the_same_moment_never_pay_more_than_is_open()
    {
        var (admin, company, _) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper());
        var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 238m))));
        Assert.Single(codes, c => c is null);
        Assert.All(codes.Where(c => c is not null), c => Assert.Equal("nothing_open", c));
        Assert.Equal((0m, 238m), ((await BalanceAsync(admin, invoice.Id)).Open, (await BalanceAsync(admin, invoice.Id)).Paid));

        // the same form twice at once books once, and says so
        var second = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-2" });
        var id = Guid.NewGuid();
        codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => DeliveryKit.CodeAsync(() => PayAsync(admin, second.Id, 10m, id: id))));
        Assert.Single(codes, c => c is null);
        Assert.All(codes.Where(c => c is not null), c => Assert.Equal("id_taken", c));

        // for another module (the bank) both calls have the same answer
        var key = Guid.NewGuid();
        var booked = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.AsAsync(admin, sp => sp.GetRequiredService<IPayablesBooking>().PayAsync("bank", second.Id, new SupplierPaymentInput { Id = key, Amount = 20m }))));
        Assert.Equal([key], booked.Select(b => b.Id).Distinct());
        Assert.All(booked, b => Assert.Equal("bank", b.Source));
        Assert.Equal(208m, (await BalanceAsync(admin, second.Id)).Open);
        var reversed = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => app.AsAsync(admin, sp => sp.GetRequiredService<IPayablesBooking>().ReverseAsync(key, "Rueckgabe"))));
        Assert.Single(reversed.Select(r => r.Id).Distinct());
        Assert.Equal(228m, (await BalanceAsync(admin, second.Id)).Open);
        Assert.Equal(4, await app.DbAsync(company, db => db.InvoicePayment.CountAsync()));
    }

    [DatabaseFact]
    public async Task Cancelling_a_paid_invoice_leaves_the_money_as_a_credit()
    {
        var (admin, company, _) = await StartAsync();
        var paper = new SupplierPaper { Lines = [new("Geraet", 1m, 100m)], Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" };
        var invoice = await app.ApprovedAsync(admin, paper);
        var payment = await PayAsync(admin, invoice.Id, 116.62m, 2.38m);
        await app.InvoicesAsync(admin, i => i.CancelAsync(invoice.Id, "Ware zurueck"));
        Assert.Equal(PurchaseInvoiceStates.Cancelled, await app.StateAsync(admin, invoice.Id));

        // the supplier owes what it got, and the cash discount ended with the invoice: its tax is taken back too
        var counter = Assert.Single(await PayablesAsync(admin, p => p.OpenAsync()));
        Assert.Equal((-116.62m, PurchasingDocuments.CreditNote, SettlementState.Credit), (counter.Open, counter.TypeId, counter.State));
        var ended = (await PayablesAsync(admin, p => p.GetAsync(invoice.Id)))!.Payments[0];
        Assert.Equal((SupplierPaymentKind.Cancellation, 0m, -2.38m, -2m, -0.38m, false), (ended.Kind, ended.Amount, ended.CashDiscount, ended.DiscountTaxes[0].Net, ended.DiscountTaxes[0].Tax, ended.CanReverse));
        Assert.Equal("nothing_open", await DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 1m)));

        // the money comes back
        var refund = await PayAsync(admin, counter.InvoiceId, 116.62m);
        Assert.Equal((SupplierPaymentKind.Refund, -116.62m), (refund.Kind, refund.Amount));
        Assert.Equal(PurchaseInvoiceStates.Paid, await app.StateAsync(admin, counter.InvoiceId));
        Assert.Empty(await PayablesAsync(admin, p => p.OpenAsync()));

        // over all bookings: no money moved, no discount was taken
        var all = await PayablesAsync(admin, p => p.PaymentsAsync(Today, Today));
        Assert.Equal((0m, 0m, 0m), (all.Sum(p => p.Amount), all.Sum(p => p.CashDiscount), all.SelectMany(p => p.DiscountTaxes).Sum(t => t.Tax)));

        // a payment that turns out never to have happened: refund first, then the payment, and nobody owes anything
        await PayablesAsync(admin, p => p.ReverseAsync(refund.Id, new ReverseInput("kam nicht")));
        var back = await PayablesAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("ging nie raus")));
        Assert.Equal((-116.62m, 0m), (back.Amount, back.CashDiscount));
        Assert.Empty(await PayablesAsync(admin, p => p.OpenAsync()));
        Assert.Equal((PurchaseInvoiceStates.Cancelled, PurchaseInvoiceStates.Paid), (await app.StateAsync(admin, invoice.Id), await app.StateAsync(admin, counter.InvoiceId)));
        Assert.Equal(0m, await app.DbAsync(company, db => db.SupplierInvoice.SumAsync(i => i.Credited)));
    }

    [DatabaseFact]
    public async Task A_part_that_comes_back_of_an_invoice_paid_with_discount_is_less_by_it()
    {
        var (admin, _, _) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper { Lines = [new("Geraet", 2m, 100m)], Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" });
        await PayAsync(admin, invoice.Id, 233.24m, 4.76m);
        var part = await app.DocsAsync(admin, d => d.CreateCounterAsync(invoice.Id, new CounterInput([new CounterLineInput(invoice.Lines[0].Id, 1m)])));
        part = await app.InvoicesAsync(admin, i => i.ApproveAsync(part.Id));
        var credit = await BalanceAsync(admin, part.Id);
        Assert.Equal((-119m, -2.38m), (credit.Open, credit.CashDiscount));
        var refund = await PayAsync(admin, part.Id, 116.62m, 2.38m);
        Assert.Equal((-116.62m, -2.38m, -0.38m), (refund.Amount, refund.CashDiscount, refund.DiscountTaxes.Sum(t => t.Tax)));
        Assert.Equal((0m, PurchaseInvoiceStates.Paid), ((await BalanceAsync(admin, part.Id)).Open, await app.StateAsync(admin, invoice.Id)));
    }

    [DatabaseFact]
    public async Task A_credit_goes_against_an_invoice_of_the_same_supplier()
    {
        var (admin, company, _) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper());
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Lines = [new("Bonus", 1m, 50m)] });
        await app.VendorAsync(admin, "Anderer GmbH", vatId: null, iban: null);
        var foreign = await app.ApprovedAsync(admin, new SupplierPaper { Seller = "Anderer GmbH", SellerVat = null, Iban = null });
        var francs = await app.ApprovedAsync(admin, new SupplierPaper { Number = "CHF-1", Currency = "CHF" });
        Assert.Equal([invoice.Id], (await PayablesAsync(admin, p => p.OffsetTargetsAsync(credit.Id))).Select(t => t.InvoiceId));
        Task<SupplierPaymentDto> OffsetAsync(Guid from, Guid to, decimal? amount = null) => PayablesAsync(admin, p => p.OffsetAsync(from, new SupplierOffsetInput(to, amount)));
        Assert.Equal("supplier_mismatch", await DeliveryKit.CodeAsync(() => OffsetAsync(credit.Id, foreign.Id)));
        Assert.Equal("currency_mismatch", await DeliveryKit.CodeAsync(() => OffsetAsync(credit.Id, francs.Id)));
        Assert.Equal("no_credit", await DeliveryKit.CodeAsync(() => OffsetAsync(invoice.Id, credit.Id)));
        Assert.Equal("exceeds_open", await DeliveryKit.CodeAsync(() => OffsetAsync(credit.Id, invoice.Id, 60m)));

        // both ways at once: they wait for each other and never stand still
        var codes = await Task.WhenAll(DeliveryKit.CodeAsync(() => OffsetAsync(credit.Id, invoice.Id)), DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 100m)), DeliveryKit.CodeAsync(() => OffsetAsync(credit.Id, invoice.Id)));
        Assert.Equal((2, 1), (codes.Count(c => c is null), codes.Count(c => c == "no_credit")));
        Assert.Equal((78.5m, 59.5m, 100m), ((await BalanceAsync(admin, invoice.Id)).Open, (await BalanceAsync(admin, invoice.Id)).Offset, (await BalanceAsync(admin, invoice.Id)).Paid));
        Assert.Equal((PurchaseInvoiceStates.PartiallyPaid, PurchaseInvoiceStates.Paid), (await app.StateAsync(admin, invoice.Id), await app.StateAsync(admin, credit.Id)));

        // taken back from either side, both are open again
        var there = (await PayablesAsync(admin, p => p.GetAsync(invoice.Id)))!.Payments.Single(p => p.Kind == SupplierPaymentKind.Offset);
        Assert.Equal((59.5m, (Guid?)credit.Id), (there.Offset, there.OffsetWithId));
        await PayablesAsync(admin, p => p.ReverseAsync(there.Id, new ReverseInput("doch auszahlen")));
        Assert.Equal((138m, -59.5m), ((await BalanceAsync(admin, invoice.Id)).Open, (await BalanceAsync(admin, credit.Id)).Open));
        Assert.Equal("already_reversed", await DeliveryKit.CodeAsync(async () =>
        {
            var here = (await PayablesAsync(admin, p => p.GetAsync(credit.Id)))!.Payments.First(p => p.ReversesId is null);
            await PayablesAsync(admin, p => p.ReverseAsync(here.Id, new ReverseInput("noch einmal")));
        }));
        Assert.Equal(0m, await app.DbAsync(company, db => db.InvoicePayment.SumAsync(p => p.Offset)));
    }

    [DatabaseFact]
    public async Task Payables_reader_returns_the_payments_of_a_period()
    {
        var (admin, company, supplier) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper { Terms = "#SKONTO#TAGE=30#PROZENT=3.00#", Due = new DateOnly(2026, 6, 14) });
        await PayAsync(admin, invoice.Id, 100m, date: new DateOnly(2026, 5, 31));
        var last = await PayAsync(admin, invoice.Id, 133.86m, 4.14m, new DateOnly(2026, 6, 1));
        var open = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-2", Due = new DateOnly(2026, 6, 14) });

        // whoever asks for another module needs no right of this one: the caller checks its own
        var nobody = TestActors.Person(company);
        var june = await app.AsAsync(nobody, sp => sp.GetRequiredService<IPayablesReader>().PaymentsAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)));
        var one = Assert.Single(june);
        Assert.Equal((last.Id, 133.86m, 4.14m, (Guid?)supplier.Id), (one.Id, one.Amount, one.CashDiscount, one.SupplierId));
        Assert.Equal((4.14m, 3.48m, 0.66m), (one.DiscountTaxes.Sum(t => t.Gross), one.DiscountTaxes.Sum(t => t.Net), one.DiscountTaxes.Sum(t => t.Tax)));
        Assert.Equal(2, (await app.AsAsync(nobody, sp => sp.GetRequiredService<IPayablesReader>().PaymentsAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 6, 30)))).Count);
        var item = Assert.Single(await app.AsAsync(nobody, sp => sp.GetRequiredService<IPayablesReader>().OpenAsync()));
        Assert.Equal((open.Id, 238m, true, "DE89370400440532013000"), (item.InvoiceId, item.Open, item.Overdue, item.Iban));
        Assert.Empty(await app.AsAsync(nobody, sp => sp.GetRequiredService<IPayablesReader>().OpenAsync(new DateOnly(2026, 6, 9))));

        // another company has its own
        var (_, stranger) = await app.CompanyAsync("Fremd");
        Assert.Empty(await app.AsAsync(stranger, sp => sp.GetRequiredService<IPayablesReader>().PaymentsAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31))));
        Assert.Equal("not_found", await DeliveryKit.CodeAsync(() => PayAsync(stranger, open.Id, 1m)));
        Assert.Equal("not_found", await DeliveryKit.CodeAsync(() => PayablesAsync(stranger, p => p.ReverseAsync(last.Id, new ReverseInput("x")))));
    }

    [DatabaseFact]
    public async Task The_purchase_invoice_reader_returns_approved_invoices_and_credit_notes_with_tax_lines()
    {
        var (admin, company, supplier) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper
        {
            Date = new DateOnly(2026, 5, 29), Supply = new DateOnly(2026, 4, 30), Lines = [new("Geraet", 1m, 200m), new("Buch", 1m, 100m, Percent: 7m), new("Kabel", 3m, 0.33m)], Allowances = [new(10m, "Bonus")], Rounding = 0.01m,
        });
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Preceding = "RE-4711", Lines = [new("Geraet", 1m, 50m)] });
        var reverse = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-2", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        await app.ImportAsync(admin, new SupplierPaper { Number = "RE-3" });
        await app.InvoicesAsync(admin, async i => await i.RejectAsync((await app.ImportAsync(admin, new SupplierPaper { Number = "RE-4" })).Id, "nein"));

        var nobody = TestActors.Person(company);
        Task<IReadOnlyList<ApprovedPurchaseInvoiceDto>> ReadAsync(DateOnly from, DateOnly to, PurchaseInvoiceDate by = PurchaseInvoiceDate.Invoice) =>
            app.AsAsync(nobody, sp => sp.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(from, to, by));
        var year = await ReadAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        Assert.Equal([invoice.Id, credit.Id, reverse.Id], year.Select(i => i.Id));
        Assert.Equal(["ER-2026-0001", "EG-2026-0001", "ER-2026-0002"], year.Select(i => i.Number));
        Assert.Equal((supplier.Id, SupplierInvoiceKit.VatId, "DE"), (year[0].SupplierId!.Value, year[0].SupplierVatId, year[0].SupplierCountry));

        // per rate as the paper has them, per cost category the same to the cent
        Assert.Equal([(7m, 100m, 7m), (19m, 190.99m, 36.29m)], year[0].Taxes.Select(t => (t.Percent, t.Net, t.Tax)).Order());
        foreach (var one in year)
        {
            Assert.Equal((one.Net, one.Tax), (one.Taxes.Sum(t => t.Net), one.Taxes.Sum(t => t.Tax)));
            Assert.Equal((one.Net, one.Tax, one.Taxes.Sum(t => t.SelfAssessedTax)), (one.Costs.Sum(c => c.Net), one.Costs.Sum(c => c.Tax), one.Costs.Sum(c => c.SelfAssessedTax)));
            Assert.Equal(one.Payable, one.Gross + one.Rounding - one.Prepaid);
            Assert.NotNull(one.OriginalFileId);
        }

        Assert.Equal((-50m, -9.5m, -59.5m, (Guid?)invoice.Id, "ER-2026-0001"), (year[1].Net, year[1].Tax, year[1].Payable, year[1].CounterOfId, year[1].CounterOfNumber));
        var owed = Assert.Single(year[2].Taxes);
        Assert.Equal((TaxCaseKeys.InputReverseCharge, 1000m, 0m, 190m), (owed.TaxCase, owed.Net, owed.Tax, owed.SelfAssessedTax));

        // the month by the date on it, by its arrival, by the supply
        Assert.Equal([invoice.Id], (await ReadAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31))).Select(i => i.Id));
        Assert.Equal(3, (await ReadAsync(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 15), PurchaseInvoiceDate.Received)).Count);
        Assert.Equal([invoice.Id], (await ReadAsync(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30), PurchaseInvoiceDate.Supply)).Select(i => i.Id));

        // taken back: both stand there and are nothing together
        await app.InvoicesAsync(admin, i => i.CancelAsync(reverse.Id, "falsch"));
        year = await ReadAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        var pair = year.Where(i => i.Id == reverse.Id || i.CounterOfId == reverse.Id).ToList();
        Assert.Equal((2, 0m, 0m, PurchaseInvoiceStates.Cancelled), (pair.Count, pair.Sum(i => i.Net), pair.SelectMany(i => i.Taxes).Sum(t => t.SelfAssessedTax), pair[0].State));
    }

    [DatabaseFact]
    public async Task A_closed_month_takes_no_payment()
    {
        var (admin, company, _) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper());
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Lines = [new("Bonus", 1m, 50m)] });
        var may = new DateOnly(2026, 5, 31);
        var payment = await PayAsync(admin, invoice.Id, 10m, date: may);
        app.Locks[company] = may;
        Assert.Equal("period_locked", await DeliveryKit.CodeAsync(() => PayAsync(admin, invoice.Id, 10m, date: may)));
        Assert.Equal("period_locked", await DeliveryKit.CodeAsync(() => PayablesAsync(admin, p => p.OffsetAsync(credit.Id, new SupplierOffsetInput(invoice.Id, Date: may)))));
        Assert.Equal("period_locked", await DeliveryKit.CodeAsync(() => PayablesAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("falsch", may)))));

        // the booking of the closed month stays; what takes it back is of a day that is open
        var back = await PayablesAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("falsch")));
        Assert.Equal((Today, 238m), (back.Date, (await BalanceAsync(admin, invoice.Id)).Open));
        Assert.Equal(10m, (await PayAsync(admin, invoice.Id, 10m, date: may.AddDays(1))).Amount);
    }

    [DatabaseFact]
    public async Task The_list_filters_what_is_open()
    {
        var (admin, _, supplier) = await StartAsync();
        var late = await app.ApprovedAsync(admin, new SupplierPaper { Number = "SPAET", Due = new DateOnly(2026, 6, 14) });
        var soon = await app.ApprovedAsync(admin, new SupplierPaper { Number = "BALD", Due = new DateOnly(2026, 6, 20), Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" });
        var far = await app.ApprovedAsync(admin, new SupplierPaper { Number = "FERN", Due = new DateOnly(2026, 8, 1) });
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS", TypeCode = "381", Due = null, Date = new DateOnly(2026, 6, 13) });
        var paid = await app.ApprovedAsync(admin, new SupplierPaper { Number = "BEZAHLT" });
        await PayAsync(admin, paid.Id, 238m);
        var client = app.ClientAs(admin);
        async Task<List<Guid>> IdsAsync(string query) => [.. (await client.GetJsonAsync<PageResult<PayableDto>>(Api + "payables" + query)).Items.Select(i => i.InvoiceId)];
        Assert.Equal([credit.Id, late.Id, soon.Id, far.Id], await IdsAsync(string.Empty));
        Assert.Equal([late.Id], await IdsAsync("?status=overdue"));
        Assert.Equal([late.Id, soon.Id], await IdsAsync("?status=due"));
        Assert.Equal([soon.Id], await IdsAsync("?status=discount"));
        Assert.Equal([credit.Id], await IdsAsync("?status=credit"));
        Assert.Equal([paid.Id], await IdsAsync("?status=settled"));
        Assert.Equal([far.Id], await IdsAsync("?q=fern"));
        Assert.Equal(4, (await IdsAsync("?contact=" + supplier.Id)).Count);
        Assert.Empty(await IdsAsync("?contact=" + Guid.NewGuid()));

        var summary = await client.GetJsonAsync<PurchaseInvoiceSummaryDto>(Api + "invoices/summary");
        Assert.Equal((0, 4, 2, 1), (summary.Drafts, summary.Open, summary.Due, summary.Overdue));
        Assert.Equal(("EUR", 476m, 476m, 238m), (summary.Sums[0].Currency, summary.Sums[0].Open, summary.Sums[0].Due, summary.Sums[0].Overdue));
    }

    [DatabaseFact]
    public async Task Payments_over_the_api_ask_for_their_right_and_come_once()
    {
        var (admin, company, _) = await StartAsync();
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper());
        var other = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-2" });
        var url = $"{Api}invoices/{invoice.Id}/payments";
        var reader = app.ClientAs(TestActors.Person(company, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite, PurchasingRights.InvoicesApprove));
        var client = app.ClientAs(TestActors.Person(company, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesPay));
        static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
        var id = Guid.NewGuid();
        using (var refused = await reader.PostAsync(new Uri(url, UriKind.Relative), Json(new { id, amount = 10m })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        Assert.False((await reader.GetJsonAsync<SupplierPaymentsDto>(url)).CanPay);
        using (var made = await client.PostAsync(new Uri(url, UriKind.Relative), Json(new { id, amount = 10m })))
        {
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        }

        using (var again = await client.PostAsync(new Uri(url, UriKind.Relative), Json(new { id, amount = 10m })))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        // the same id at another invoice is a mistake, not an answer
        using (var wrong = await client.PostAsync(new Uri($"{Api}invoices/{other.Id}/payments", UriKind.Relative), Json(new { id, amount = 10m })))
        {
            Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        }

        var state = await client.GetJsonAsync<SupplierPaymentsDto>(url);
        Assert.Equal((228m, 1, true), (state.Balance.Open, state.Payments.Count, state.CanPay));
        foreach (var (address, body) in new (string, object)[] { ($"payments/{id}/reverse", new { reason = "x" }), ($"invoices/{invoice.Id}/offset", new { invoiceId = other.Id }) })
        {
            using var refused = await reader.PostAsync(new Uri(Api + address, UriKind.Relative), Json(body));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var reversed = await client.PostAsync(new Uri($"{Api}payments/{id}/reverse", UriKind.Relative), Json(new { reason = "falsch" }));
        Assert.Equal(HttpStatusCode.Created, reversed.StatusCode);
        Assert.Equal(238m, (await client.GetJsonAsync<SupplierPaymentsDto>(url)).Balance.Open);

        // nobody without the right to read learns what is owed
        var (_, stranger) = await app.CompanyAsync("Fremd");
        using var foreign = await app.ClientAs(stranger).GetAsync(new Uri(url, UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var blind = await app.ClientAs(TestActors.Person(company, PurchasingRights.Read)).GetAsync(new Uri(Api + "payables", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, blind.StatusCode);
    }
}
