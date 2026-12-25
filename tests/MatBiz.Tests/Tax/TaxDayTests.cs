using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using MatBiz.Tax;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>
/// The day a document counts (S-01, <see cref="TaxDay"/>): a credit note on its own, a cancellation on that of the document it takes back, in every figure of the module and in both readers. Counter
/// documents of the tests are of 15 June 2026.
/// </summary>
[Collection(TaxCollection.Name)]
public sealed class TaxDayTests(TaxFactory app)
{
    private static readonly TaxPeriod July = new(2026, TaxPeriodKind.Month, 7);
    private static readonly TaxPeriod December = new(2025, TaxPeriodKind.Month, 12);

    [DatabaseFact]
    public async Task A_credit_note_and_the_cancellation_after_it_each_find_their_period()
    {
        var (_, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 200m);
        await CreditHalfAsync(admin, invoice);
        Assert.Equal((200m, 38m), Of(await app.ReturnAsync(admin, May), "81"));
        Assert.Equal((-100m, -19m), Of(await app.ReturnAsync(admin, June), "81"));

        // what is left goes back to May: 200 - 100; June keeps its credit note, together they are nothing
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal((100m, 19m), Of(await app.ReturnAsync(admin, May), "81"));
        Assert.Equal((-100m, -19m), Of(await app.ReturnAsync(admin, June), "81"));
        Assert.Equal((0m, 0m), Of(await app.ReturnAsync(admin, new TaxPeriod(2026, TaxPeriodKind.Quarter, 2)), "81"));

        // the day shown is the day that put it there
        var may = (await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81"))).Documents.Items;
        Assert.Equal([(200m, InMay(4)), (-100m, InMay(4))], may.Select(d => (d.Base, d.Date)).OrderByDescending(d => d.Base));
        Assert.Equal((-100m, Today()), (await app.ReturnsAsync(admin, r => r.DocumentsAsync(June, "81"))).Documents.Items.Select(d => (d.Base, d.Date)).Single());
    }

    [DatabaseFact]
    public async Task Over_the_end_of_a_year_only_the_credit_note_changes_the_new_one()
    {
        var (_, admin, contact) = await StartAsync();
        var wrong = await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, 10), 1000m);
        await CreditHalfAsync(admin, await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, 12), 400m));
        await app.CancelAsync(admin, wrong.Id);

        Assert.Equal((400m, 76m), Of(await app.ReturnAsync(admin, December), "81"));
        Assert.Equal((-200m, -38m), Of(await app.ReturnAsync(admin, June), "81"));
    }

    [DatabaseFact]
    public async Task The_statements_count_on_the_same_day()
    {
        // the recapitulative statement
        var (_, admin, _) = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        await CreditHalfAsync(admin, await app.InvoiceOnAsync(admin, paris, InMay(4), 300m, change: Case(TaxCaseKeys.IntraEuSupply)));
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, paris, InMay(5), 80m, change: Case(TaxCaseKeys.IntraEuSupply))).Id);
        Assert.Equal(300m, (await app.StatementsAsync(admin, s => s.RecapitulativeAsync(May))).Goods);
        Assert.Equal(-150m, (await app.StatementsAsync(admin, s => s.RecapitulativeAsync(June))).Goods);

        // the one-stop shop: 100 and 60 of the first quarter, half of the 100 credited in the second, the 60 cancelled
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("FR", "standard", 20m, new DateOnly(2026, 1, 1))));
        var consumer = await app.CustomerAsync(admin, c => c with
        {
            Kind = Contracts.Contacts.ContactKind.Person, Name = null, FirstName = "Ada", LastName = "Muster", Country = "FR", PostalCode = "75001", City = "Paris",
        });
        await CreditHalfAsync(admin, await app.InvoiceOnAsync(admin, consumer, new DateOnly(2026, 2, 4), 100m, change: Case(TaxCaseKeys.Oss)));
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, consumer, new DateOnly(2026, 2, 5), 60m, change: Case(TaxCaseKeys.Oss))).Id);
        var (first, second) = (await app.StatementsAsync(admin, s => s.OssAsync(2026, 1)), await app.StatementsAsync(admin, s => s.OssAsync(2026, 2)));
        Assert.Equal(((100m, 20m), (-50m, -10m)), ((first.Net, first.Tax), (second.Net, second.Tax)));
    }

    [DatabaseFact]
    public async Task The_turnover_of_a_small_business_counts_on_the_same_day()
    {
        var (company, admin, contact) = await StartAsync();
        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        await CreditHalfAsync(admin, await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, 10), 1000m));
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, 11), 300m)).Id);

        var limits = await app.StatementsAsync(admin, s => s.SmallBusinessAsync());
        Assert.Equal((1000m, -500m), (limits.PreviousYear!.Turnover, limits.CurrentYear!.Turnover));
    }

    [DatabaseFact]
    public async Task A_late_cancellation_corrects_a_kept_return_and_a_late_credit_note_does_not()
    {
        var (_, admin, contact) = await StartAsync();
        var stands = await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        var wrong = await app.InvoiceOnAsync(admin, contact, InMay(5), 300m);
        await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));

        await CreditHalfAsync(admin, stands);
        Assert.Null((await app.ReturnAsync(admin, May)).Difference);

        await app.CancelAsync(admin, wrong.Id);
        var changed = await app.ReturnAsync(admin, May);
        Assert.Equal((247m, -57m), (changed.Payable, changed.Difference!.Payable)); // 19 % of 1300, less 19 % of 300
        var corrected = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));
        Assert.Equal((1, 190m), (corrected.Sequence, corrected.Payable));
        Assert.Equal((-500m, -95m), Of(await app.ReturnAsync(admin, June), "81"));
    }

    [DatabaseFact]
    public async Task What_a_supplier_takes_back_counts_when_it_arrives_and_a_cancelled_paper_when_it_arrived()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        await own.VendorsAsync(admin);
        var wrong = await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-1" }); // 200.00 + 38.00, arrived on 15 June
        var stands = await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", Lines = [new("Kabel", 2m, 50m)] }); // 100.00 + 19.00
        Assert.Equal((0m, 57m), Of(await own.ReturnAsync(admin, June), "66"));

        own.Clock.Advance(TimeSpan.FromDays(20)); // 5 July
        await own.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().CancelAsync(wrong.Id, "Falsch"));
        await own.ApprovedAsync(admin, new SupplierPaper { Number = "G-1", TypeCode = "381", Lines = [new("Bonus", 1m, 50m)] }); // -50.00 - 9.50
        var part = await own.DocsAsync(admin, d => d.CreateCounterAsync(stands.Id, new CounterInput([new CounterLineInput(stands.Lines[0].Id, 1m)]))); // -50.00 - 9.50
        await own.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().ApproveAsync(part.Id));

        Assert.Equal((0m, 19m), Of(await own.ReturnAsync(admin, June), "66"));
        Assert.Equal((0m, -19m), Of(await own.ReturnAsync(admin, July), "66"));
        Assert.Equal(new DateOnly(2026, 6, 15), (await own.ReturnsAsync(admin, r => r.DocumentsAsync(June, "66"))).Documents.Items.Select(d => d.Date).Distinct().Single());

        // the filter and the day shown are one rule
        Task<IReadOnlyList<ApprovedPurchaseInvoiceDto>> ReadAsync(DateOnly from, DateOnly to) =>
            own.AsAsync(admin, sp => sp.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.TaxDay));
        var all = await ReadAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        Assert.Equal(5, all.Count);
        foreach (var day in all.GroupBy(d => d.TaxDay))
        {
            Assert.Equal(day.Select(d => d.Id).Order(), (await ReadAsync(day.Key, day.Key)).Select(d => d.Id).Order());
        }
    }

    [DatabaseFact]
    public async Task The_filter_the_day_shown_and_the_sums_of_the_invoices_are_one_rule()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(20), 10m, change: d => d with { SupplyDateTo = new DateOnly(2026, 6, 3) }, dated: new DateOnly(2026, 6, 4));
        await app.InvoiceOnAsync(admin, contact, InMay(21), 20m, change: d => d with { SupplyDate = null }, dated: InMay(22));
        await CreditHalfAsync(admin, await app.InvoiceOnAsync(admin, contact, InMay(4), 200m, rate: "reduced"));
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, contact, InMay(5), 300m, dated: InMay(9))).Id);

        Task<T> ReadAsync<T>(Func<IInvoiceReader, Task<T>> read) => app.AsAsync(admin, sp => read(sp.GetRequiredService<IInvoiceReader>()));
        var all = await ReadAsync(r => r.IssuedAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), InvoiceDateKind.TaxDay));
        Assert.Equal(6, all.Count);
        Assert.Equal([InMay(4), InMay(5), InMay(5), InMay(22), new DateOnly(2026, 6, 3), Today()], all.Select(i => i.TaxDay).Order());
        foreach (var day in all.GroupBy(i => i.TaxDay))
        {
            Assert.Equal(day.Select(i => i.Invoice.AppId).Order(), (await ReadAsync(r => r.IssuedAsync(day.Key, day.Key, InvoiceDateKind.TaxDay))).Select(i => i.Invoice.AppId).Order());
            Assert.Equal(
                day.SelectMany(i => i.Invoice.Taxes).GroupBy(t => t.Percent).Select(g => (g.Key, g.Sum(t => t.Net), g.Sum(t => t.Tax))).Order(),
                (await ReadAsync(r => r.TaxesAsync(day.Key, day.Key, InvoiceDateKind.TaxDay))).Select(t => (t.Percent, t.Net, t.Tax)).Order());
        }
    }

    private static DateOnly Today() => new(2026, 6, 15);

    private async Task CreditHalfAsync(BizActor actor, DocumentDto invoice) => await app.IssueAsync(actor, await app.CreditAsync(actor, await app.GetAsync(actor, invoice.Id), 0.5m));

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }
}
