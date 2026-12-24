using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Payments.Business;
using MatBiz.Reports.Data;
using MatBiz.Reports.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>How the single values come together: by events that come twice, late or beside a rebuild, and by reading everything anew.</summary>
[Collection(ReportsCollection.Name)]
public sealed class FactCollectorTests(ReportsFactory app)
{
    [DatabaseFact]
    public async Task An_event_delivered_twice_counts_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, null, Line("Box", 1m, 100m), Line("Kabel", 2m, 9.99m));
        await app.CancelAsync(admin, invoice.Id);
        await app.PayAsync(admin, (await app.InvoiceOnAsync(admin, invoice.ContactId!.Value, Today, 50m)).Id, 10m, Today);
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);

        // the same events again, with the same id and with another one, the last one first
        var events = (await app.EventsAsync(company)).Where(e => e.Type is InvoicingEvents.InvoiceIssued or InvoicingEvents.CreditNoteIssued).ToList();
        Assert.Equal(3, events.Count);
        foreach (var (type, said) in Enumerable.Reverse(events))
        {
            var envelope = Envelope(type, said);
            await app.HandleAsync(company, envelope);
            await app.HandleAsync(company, envelope);
        }

        Assert.Equal(before.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
        Assert.Equal((50m, 10m, 2m), (await app.ValueAsync(admin, ReportMeasures.Revenue), await app.ValueAsync(admin, ReportMeasures.Payments), await app.ValueAsync(admin, ReportMeasures.Invoices)));
    }

    [DatabaseFact]
    public async Task Rebuilding_twice_changes_nothing()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var documents = await MixedAsync(admin);
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);

        // events and reading say the same of the same document, so there is nothing to change
        Assert.Equal(new RebuildDto(documents, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(new RebuildDto(documents, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(before.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));

        // everything lost, one amount wrong: it is there again as it was
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        Assert.Equal(new RebuildDto(documents, documents), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Same(before, await app.FactsAsync(company));
        var wrong = before.First(f => f.Kind == FactKind.Revenue && f.Amount != 0m).DocumentAppId;
        await ChangeAsync(company, db => db.Fact.Where(f => f.DocumentAppId == wrong).ExecuteUpdateAsync(s => s.SetProperty(f => f.Amount, 1234m)));
        Assert.Equal(new RebuildDto(documents, 1), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Same(before, await app.FactsAsync(company));
    }

    [DatabaseFact]
    public async Task The_values_of_every_document_add_up_to_its_net_amount()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await MixedAsync(admin);
        await app.DispatchAsync();
        var facts = await app.FactsAsync(company);
        foreach (var group in facts.Where(f => f.Kind == FactKind.Revenue).GroupBy(f => f.DocumentAppId))
        {
            Assert.Equal((await app.GetAsync(admin, group.Key)).Totals.Net, group.Sum(f => f.Amount));
        }

        foreach (var group in facts.Where(f => f.Kind == FactKind.OrderIntake).GroupBy(f => (f.DocumentAppId, f.Step)))
        {
            Assert.Equal((group.Key.Step == Fact.Made ? 1m : -1m) * (await app.GetAsync(admin, group.Key.DocumentAppId)).Totals.Net, group.Sum(f => f.Amount));
        }

        // and the revenue is what the invoices and credit notes say
        var documents = facts.Where(f => f.Kind == FactKind.Revenue).Select(f => f.DocumentAppId).Distinct().ToList();
        var net = 0m;
        foreach (var id in documents)
        {
            net += (await app.GetAsync(admin, id)).Totals.Net;
        }

        Assert.Equal(net, await app.ValueAsync(admin, ReportMeasures.Revenue));
    }

    [DatabaseFact]
    public async Task Events_and_a_rebuild_at_the_same_moment_neither_double_nor_lose()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        for (var i = 1; i <= 8; i++)
        {
            await app.InvoiceOnAsync(admin, contact, Today, null, Line("Box", i, 100m), Line("Kabel", 1m, 0.99m));
        }

        var order = await app.OrderAsync(admin, null, Line("Regalbox", 1m, 80m));
        await app.ActAsync(admin, order, OrderActions.Cancel, "Doch nicht");
        var events = await app.EventsAsync(company);
        var work = new List<Task>();
        for (var round = 0; round < 2; round++)
        {
            work.Add(Task.Run(() => app.ReportAsync(admin, r => r.RebuildAsync())));
            work.Add(Task.Run(async () =>
            {
                foreach (var (type, said) in events.Where(e => e.Type == InvoicingEvents.InvoiceIssued))
                {
                    await app.HandleAsync(company, Envelope(type, said));
                }
            }));
            work.Add(Task.Run(() => app.HandleAsync(company, Envelope(SalesEvents.OrderCancelled, new SalesDocumentEvent { AppId = order.Id, TypeId = order.TypeId, State = OrderStates.Cancelled, Currency = "EUR" }))));
        }

        await Task.WhenAll(work);
        var facts = await app.FactsAsync(company);
        Assert.Equal((16, 3607.92m), (facts.Count(f => f.Kind == FactKind.Revenue), facts.Where(f => f.Kind == FactKind.Revenue).Sum(f => f.Amount)));
        Assert.Equal([-80m, 80m], facts.Where(f => f.Kind == FactKind.OrderIntake).Select(f => f.Amount).Order());
        await app.DispatchAsync();
        Assert.Equal(facts.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
    }

    [DatabaseFact]
    public async Task With_the_module_off_handlers_do_not_run_and_switching_on_catches_up()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, Today, 100m);
        await app.DispatchAsync();
        await app.WhileOffAsync(company, ModuleIds.Reports, async () =>
        {
            var second = await app.InvoiceOnAsync(admin, contact, Today, 200m);
            await app.PayAsync(admin, second.Id, 20m, Today);
            await app.DispatchAsync();
            Assert.Single(await app.FactsAsync(company));
        });

        // switched on: what happened meanwhile is there without another event, once
        var facts = await app.FactsAsync(company);
        Assert.Equal(3, facts.Count);
        await app.DispatchAsync();
        Assert.Equal(facts.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
        Assert.Equal((300m, 20m), (await app.ValueAsync(admin, ReportMeasures.Revenue), await app.ValueAsync(admin, ReportMeasures.Payments)));
    }

    [DatabaseFact]
    public async Task A_source_switched_off_takes_its_figures_along_and_brings_them_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, 100m);
        await app.PayAsync(admin, invoice.Id, 19m, Today);
        await app.OrderAsync(admin, null, Line("Regalbox", 1m, 80m));
        await app.DispatchAsync();
        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
        {
            Assert.DoesNotContain(ReportMeasures.Payments, await app.ReportAsync(admin, r => Task.FromResult(r.Measures())));
            Assert.Equal(100m, await app.ValueAsync(admin, ReportMeasures.Revenue));

            // reading anew while it is off leaves its values where they are; here they are gone for another reason
            await app.ReportAsync(admin, r => r.RebuildAsync());
            Assert.Single(await app.FactsAsync(company), f => f.Kind == FactKind.Payment);
            await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        });

        // the module payments says that it is on, and only its values are read
        await app.DispatchAsync();
        Assert.Equal([FactKind.Payment], (await app.FactsAsync(company)).Select(f => f.Kind));
        Assert.Equal(19m, await app.ValueAsync(admin, ReportMeasures.Payments));
    }

    /// <summary>Invoices and orders of every sort: a discount as percent and as an amount, prices with tax, a fee without tax, a credit note, a cancellation, a refund; how many documents they are.</summary>
    private async Task<int> MixedAsync(BizActor admin)
    {
        const string Reason = "Steuerfrei nach \u00a7 4 Nr. 8 UStG";
        var contact = await app.CustomerAsync(admin, "Hotel");
        DocumentLineInput[] lines =
        [
            Line("Box", 3m, 33.33m, 7.5m), Line("Buch", 1.5m, 19.99m, rate: "reduced"), Line("Kabel", 7m, 0.99m), Line("Geb\u00fchr", 1m, 12.34m) with { TaxCase = "exempt" }, Line("Rabatt", 1m, -4.44m),
        ];
        var percent = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 1, 31), d => d with { DiscountPercent = 3.33m, ExemptionReason = Reason }, lines);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 2, 28), d => d with { DiscountAmount = 17.77m, ExemptionReason = Reason }, lines);
        var gross = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 1), d => d with { PriceMode = PriceMode.Gross, DiscountPercent = 11.11m, ExemptionReason = Reason }, lines);
        await app.IssueAsync(admin, await app.CreditAsync(admin, percent, 1m, 0.5m));
        await app.CancelAsync(admin, gross.Id);
        var order = await app.OrderAsync(admin, d => d with { DiscountAmount = 17.77m, ExemptionReason = Reason }, lines);
        await app.ActAsync(admin, order, OrderActions.Cancel, "Doch nicht");
        await app.OrderAsync(admin, d => d with { PriceMode = PriceMode.Gross, ExemptionReason = Reason }, lines);
        var payment = await app.PayAsync(admin, percent.Id, 20m, new DateOnly(2026, 2, 3));
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(payment.Id, new ReverseInput("Falsch")));
        return 9;
    }

    private Task ChangeAsync(long company, Func<ReportsDbContext, Task<int>> change) =>
        app.AsAsync(TestActors.Admin(company), sp => change(sp.GetRequiredService<ReportsDbContext>()));

    private static void Same(List<Fact> expected, List<Fact> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(expected.Zip(actual), p => Assert.True(p.First.Says(p.Second), $"{p.First.Reference} {p.First.Step}/{p.First.Part}: {p.First.Amount} is {p.Second.Amount}"));
    }
}
