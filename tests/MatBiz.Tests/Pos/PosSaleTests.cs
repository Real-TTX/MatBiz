using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>Selling at the till: one issued receipt per sale with a gapless number, however often it is sent, and taken back only by a counter receipt.</summary>
[Collection(PosCollection.Name)]
public sealed class PosSaleTests(PosFactory app)
{
    [DatabaseFact]
    public async Task A_sale_issues_one_receipt_with_tax_per_rate()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var cable = await app.ItemAsync(admin, "Kabel", 11.90m);
        var book = await app.ItemAsync(admin, "Buch", 10.70m, rate: "reduced");
        var basket = Basket(till, [Line(cable, 2m), Line(book)], Cash(50m)) with { Total = 34.50m };
        var quote = await app.SalesAsync(admin, s => s.QuoteAsync(basket));
        Assert.Equal((34.50m, 15.50m, true), (quote.Total, quote.Change, quote.CanPay));

        var sale = await app.SalesAsync(admin, s => s.CompleteAsync(basket, NewKey()));
        Assert.Equal((34.50m, 30m, 4.50m, 50m, 15.50m), (sale.Total, sale.Net, sale.Tax, sale.Tendered, sale.Change));
        Assert.Equal("KB-2026-000001", sale.Number);
        Assert.Equal([(19m, 20m, 3.80m), (7m, 10m, 0.70m)], sale.Taxes.OrderByDescending(t => t.Percent).Select(t => (t.Percent, t.Net, t.Tax)));
        var payment = Assert.Single(sale.Payments);
        Assert.Equal((TenderKind.Cash, 34.50m, 50m), (payment.Kind, payment.Amount, payment.Given));
        Assert.Equal(shift.Id, sale.ShiftId);

        // the receipt is a document of the core: issued, with its number, and nobody changes it
        var receipt = await app.GetAsync(admin, sale.Id);
        Assert.Equal((PosNames.Receipt, sale.Number, 34.50m), (receipt.TypeId, receipt.Number, receipt.Totals.Payable));
        Assert.NotEqual(DocumentPhase.Draft, receipt.Phase);
        Assert.NotNull(await CodeAsync(() => app.DocsAsync(admin, d => d.CreateAsync(PosNames.Receipt, new DocumentInput { Lines = [InvoicingLine()] }))));

        // the next number follows, also after a sale that was refused
        Assert.Equal("too_little", await CodeAsync(() => app.SellAsync(admin, till, cable, 5m)));
        Assert.Equal("total_changed", await CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(basket with { Total = 1m }, NewKey()))));
        Assert.Equal("KB-2026-000002", (await app.SellAsync(admin, till, cable, 11.90m)).Number);
        Assert.Equal(2, (await app.SalesAsync(admin, s => s.ListAsync(ListRequest.Default))).Total);
    }

    [DatabaseFact]
    public async Task The_same_key_makes_one_sale()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        await app.PutInAsync(admin, item, 10m);
        var (key, basket) = (NewKey(), Basket(till, [Line(item)], Cash(20m)));

        // a double click: all of them at once
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.SalesAsync(admin, s => s.CompleteAsync(basket, key))));
        Assert.Single(answers.Select(a => a.Id).Distinct());

        // a lost answer: once more later
        Assert.Equal(answers[0].Number, (await app.SalesAsync(admin, s => s.CompleteAsync(basket, key))).Number);
        Assert.Equal((1L, 1L, 9m), (await app.CountAsync(admin, "pos.\"Sale\""), await app.CountAsync(admin, "pos.\"SalePayment\""), await app.OnHandAsync(admin, item)));

        // another basket is not the same sale
        Assert.Equal("key_reused", await CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(basket with { Lines = [Line(item, 2m)] }, key))));
        Assert.Equal("key_required", await CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(basket, " "))));
        Assert.Equal("KB-2026-000002", (await app.SellAsync(admin, till, item, 11.90m)).Number);
    }

    [DatabaseFact]
    public async Task Two_tills_at_once_number_without_gaps()
    {
        var (admin, first, _) = await app.OpenAsync(stock: true);
        var second = await app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Name = "Kasse 2", Code = "2" }));
        await app.ShiftsAsync(admin, s => s.OpenAsync(second.Id, new PosOpenInput(0m)));
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        await app.PutInAsync(admin, item, 20m);
        var sales = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => app.SellAsync(admin, i % 2 == 0 ? first : second, item, 11.90m)));
        Assert.Equal(Enumerable.Range(1, 8).Select(n => $"KB-2026-{n:000000}"), sales.Select(s => s.Number).Order(StringComparer.Ordinal));
        Assert.Equal(12m, await app.OnHandAsync(admin, item));
        Assert.Equal((4 * 11.90m) + 100m, (await app.ShiftsAsync(admin, s => s.CurrentAsync(first.Id)))!.ExpectedCash);
    }

    [DatabaseFact]
    public async Task No_sale_without_an_open_shift()
    {
        var (admin, till) = await app.TillAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        Assert.Equal("no_open_shift", await CodeAsync(() => app.SellAsync(admin, till, item, 11.90m)));
        Assert.Equal(0, await app.CountAsync(admin, "documents.\"Document\""));
    }

    [DatabaseFact]
    public async Task A_cancellation_is_a_counter_receipt()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var basket = Basket(till, [Line(item, 2m)], new PosTenderInput(TenderKind.Card, 10m, "4711"), Cash(20m));
        var sale = await app.SalesAsync(admin, s => s.CompleteAsync(basket, NewKey()));
        Assert.Equal("required", await CodeAsync(() => app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput(" ")))));

        // twice at once: one counter receipt
        var answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Falscher Artikel")))));
        var back = Assert.Single(answers.DistinctBy(a => a.Id));
        Assert.Equal((TillSaleKind.Cancellation, -23.80m, -20m, -3.80m, sale.Id, "KB-2026-000002"), (back.Kind, back.Total, back.Net, back.Tax, back.OriginalId, back.Number));
        Assert.Equal([(TenderKind.Card, -10m), (TenderKind.Cash, -13.80m)], back.Payments.Select(p => (p.Kind, p.Amount)));
        Assert.Equal(-23.80m, (await app.GetAsync(admin, back.Id)).Totals.Payable);

        // the first receipt stays as it was and knows its counter receipt
        var original = (await app.SalesAsync(admin, s => s.FindAsync(sale.Id)))!;
        Assert.Equal((23.80m, back.Id, false), (original.Total, original.CancelledById, original.CanCancel));
        Assert.Equal((100m, 0m), ((await app.ShiftsAsync(admin, s => s.FindAsync(shift.Id)))!.ExpectedCash, (await app.ShiftsAsync(admin, s => s.ReportAsync(shift.Id))).Total));
        Assert.Equal("not_cancellable", await CodeAsync(() => app.SalesAsync(admin, s => s.CancelAsync(back.Id, new PosCancelInput("x")))));

        // the core does not do it past the till either
        var other = await app.SellAsync(admin, till, item, 11.90m);
        Assert.NotNull(await CodeAsync(() => app.DocsAsync(admin, d => d.TransitionAsync(other.Id, "cancel", null, "x"))));
        Assert.Null((await app.SalesAsync(admin, s => s.FindAsync(other.Id)))!.CancelledById);
    }

    [DatabaseFact]
    public async Task Money_that_is_not_there_is_not_given_back()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Verstaerker", 500m);
        var sale = await app.SellAsync(admin, till, item, 500m);
        await app.ShiftsAsync(admin, s => s.MoveCashAsync(shift.Id, new PosCashInput(CashMoveKind.Withdrawal, 550m, "Bank")));
        Assert.Equal("not_enough_cash", await CodeAsync(() => app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")))));
        Assert.Null((await app.SalesAsync(admin, s => s.FindAsync(sale.Id)))!.CancelledById);
    }

    [DatabaseFact]
    public async Task Swiss_cash_is_rounded_on_the_receipt()
    {
        var (admin, till, _) = await app.OpenAsync("CH");
        var item = await app.ItemAsync(admin, "Kabel", 9.98m);
        var sale = await app.SellAsync(admin, till, item, 20m);
        Assert.Equal(("CHF", 10m, 10m), (sale.Currency, sale.Total, sale.Change));
        Assert.Equal(sale.Total, sale.Net + sale.Tax + sale.Rounding);
        Assert.NotEqual(0m, sale.Rounding);
        Assert.False(sale.IsTraining);
        Assert.Equal("coins", await CodeAsync(() => app.SellAsync(admin, till, item, 10.02m)));
        var back = await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")));
        Assert.Equal((-10m, -sale.Rounding), (back.Total, back.Rounding));
    }

    [DatabaseFact]
    public async Task The_smallest_coin_is_the_one_of_the_currency()
    {
        var (admin, till) = await app.TillAsync("CH");
        await app.CompanyAsAsync(admin, c => c with { Currency = "EUR" });
        await app.ShiftsAsync(admin, s => s.OpenAsync(till.Id, new PosOpenInput(100m)));
        var item = await app.ItemAsync(admin, "Kabel", 9.99m);
        var basket = Basket(till, [Line(item)], Cash(9.99m));
        Assert.Null((await app.SalesAsync(admin, s => s.QuoteAsync(basket))).PaymentProblem);
        var sale = await app.SalesAsync(admin, s => s.CompleteAsync(basket, NewKey()));
        Assert.Equal(("EUR", 9.99m, 0m), (sale.Currency, sale.Total, sale.Change));
    }

    [DatabaseFact]
    public async Task Money_still_typed_counts_for_the_change_and_not_for_the_suggestions()
    {
        var (admin, till, _) = await app.OpenAsync();
        var basket = Basket(till, [Line(await app.ItemAsync(admin, "Kabel", 47m))], Cash(20m));
        var quote = await app.SalesAsync(admin, s => s.QuoteAsync(basket, Cash(30m)));
        Assert.Equal(3m, quote.Change);
        Assert.Equal(27m, quote.Suggestions[0]);
        Assert.Contains(30m, quote.Suggestions);
        Assert.DoesNotContain(quote.Suggestions, s => s >= 47m && s != 50m);
        Assert.Equal(quote.Suggestions, (await app.SalesAsync(admin, s => s.QuoteAsync(basket))).Suggestions);
    }

    [DatabaseFact]
    public async Task The_tile_of_today_does_not_count_what_was_taken_back()
    {
        var (admin, till, _) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        await app.SellAsync(admin, till, item, 11.90m);
        var wrong = await app.SellAsync(admin, till, item, 11.90m);
        await app.SalesAsync(admin, s => s.CancelAsync(wrong.Id, new PosCancelInput("Falsch")));
        Assert.Equal((11.90m, 1), await app.SalesAsync(admin, s => s.DayAsync(Invoicing.InvoicingFactory.Today, "EUR", CancellationToken.None)));
    }

    [DatabaseFact]
    public async Task A_small_business_shows_no_tax_and_says_why()
    {
        var (admin, till, _) = await app.OpenAsync();
        await app.CompanyAsAsync(admin, c => c with { SmallBusiness = true });
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var sale = await app.SellAsync(admin, till, item, 11.90m);
        Assert.Equal((11.90m, 0m), (sale.Total, sale.Tax));
        Assert.NotEmpty(sale.Notes);
        Assert.All(sale.Taxes, t => Assert.Equal((0m, 0m), (t.Percent, t.Tax)));
    }

    [DatabaseFact]
    public async Task Used_goods_and_items_without_a_price_are_refused_with_a_word()
    {
        var (admin, till, _) = await app.OpenAsync();
        await app.SwitchAsync(admin, ModuleIds.Used, true);
        var used = await app.ItemAsync(admin, "Plattenspieler", 449m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<UsedItemService>().SaveAsync(used.Id, new UsedItemInput { Condition = "gebraucht", SerialNumber = "SN-1", IsUnique = true, MarginScheme = true }));
        var quote = await app.SalesAsync(admin, s => s.QuoteAsync(Basket(till, [Line(used)])));
        Assert.False(quote.CanPay);
        Assert.Contains("Rechnung", Assert.Single(quote.Lines[0].Problems), StringComparison.Ordinal);
        Assert.Equal("used_item", await CodeAsync(() => app.SellAsync(admin, till, used, 449m)));

        var open = await app.ItemAsync(admin, "Reparatur", null);
        Assert.Equal("price_missing", await CodeAsync(() => app.SellAsync(admin, till, open, 10m)));
        var typed = Basket(till, [Line(open) with { UnitPrice = 35m, DiscountPercent = 10m }], Cash(31.50m));
        Assert.Equal(31.50m, (await app.SalesAsync(admin, s => s.CompleteAsync(typed, NewKey()))).Total);
        Assert.Equal(1, await app.CountAsync(admin, "pos.\"Sale\""));
    }

    [DatabaseFact]
    public async Task The_customer_of_the_settings_stands_on_the_receipt_and_a_lost_one_does_not_stop_the_till()
    {
        var (admin, till, _) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        Assert.Null((await app.SellAsync(admin, till, item, 11.90m)).ContactName);
        var contact = await app.CustomerAsync(admin, c => c with { Number = "K-LADEN", Name = "Laufkundschaft" });
        await app.PosSettingAsync(admin, "pos.defaultContact", "K-LADEN");
        Assert.Equal(contact, (await app.SellAsync(admin, till, item, 11.90m)).ContactId);
        await app.PosSettingAsync(admin, "pos.defaultContact", "K-WEG");
        Assert.True(await app.SalesAsync(admin, s => s.IsDefaultContactLostAsync()));
        Assert.Null((await app.SellAsync(admin, till, item, 11.90m)).ContactId);
    }

    private static DocumentLineInput InvoicingLine() => Invoicing.InvoicingFactory.Line("Freitext", 1m, 10m);
}
