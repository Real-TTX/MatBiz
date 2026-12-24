using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Reports.Business;
using MatBiz.Reports.Data;
using MatBiz.Reports.Models;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Reports;

/// <summary>The expense in the reports (W-04 for W-05): approved supplier invoices, by their events and read anew, and who sees them.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class ExpenseFactsTests(PurchasingFactory app)
{
    private static readonly PeriodInput Year = new() { Kind = PeriodKind.Year };

    [DatabaseFact]
    public async Task Approved_supplier_invoices_are_expense_and_read_anew_they_are_the_same()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, items, order, _) = await app.BoughtAsync(admin);

        // one for an order, one with two rates, a freight and a discount of the whole paper, a credit note of the supplier
        var ordered = await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order));
        var mixed = await app.ApprovedAsync(admin, new SupplierPaper
        {
            Number = "RE-2", Lines = [new("Miete", 1m, 333.33m), new("Fachbuch", 3m, 19.99m, Percent: 7m), new("Fracht", 1m, 12.5m)], Allowances = [new(10m, "Treuerabatt")],
        });
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Preceding = "RE-2", Lines = [new("Miete", 1m, 33.33m)] });

        // a part goes back, and another invoice altogether; a draft is no expense yet
        var part = await app.DocsAsync(admin, d => d.CreateCounterAsync(ordered.Id, new CounterInput([new CounterLineInput(ordered.Lines[0].Id, 1m)])));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(part.Id));
        var wrong = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-3", Lines = [new("Irrtum", 1m, 5000m)] });
        await app.InvoicesAsync(admin, i => i.CancelAsync(wrong.Id, "falsch"));
        await app.ImportAsync(admin, new SupplierPaper { Number = "RE-4", Lines = [new("Entwurf", 1m, 700m)] });
        await app.DispatchAsync();

        var facts = await FactsAsync(company.Id);
        var net = 275m + mixed.Totals.Net + credit.Totals.Net - 100m;
        Assert.Equal(6, facts.Select(f => f.DocumentAppId).Distinct().Count());
        Assert.All(facts, f => Assert.Equal((FactKind.Expense, supplier.Id, "HiFi-Versand", "EUR"), (f.Kind, f.ContactAppId, f.ContactName, f.Currency)));
        Assert.Equal(net, facts.Sum(f => f.Amount));
        Assert.Equal(mixed.Totals.Net, facts.Where(f => f.DocumentAppId == mixed.Id).Sum(f => f.Amount));
        Assert.Equal(-33.33m, facts.Single(f => f.DocumentAppId == credit.Id).Amount);
        Assert.Equal([5000m, -5000m], facts.Where(f => f.ItemName == "Irrtum").OrderByDescending(f => f.Amount).Select(f => f.Amount));

        // the paper names no item of ours: it is the one that was ordered, and what goes back is the same one
        Assert.Equal([(items[0].Id, 100m), (items[1].Id, 75m)], facts.Where(f => f.ItemAppId != null).GroupBy(f => f.ItemAppId!.Value)
            .Select(g => (g.Key, g.Sum(f => f.Amount))).OrderByDescending(g => g.Item2));
        Assert.Equal(net, await ValueAsync(admin));

        // the same events once more, and everything read anew: nothing to change
        foreach (var id in facts.Select(f => f.DocumentAppId).Distinct())
        {
            var envelope = await app.EnvelopeAsync(company, PurchasingEvents.InvoiceApproved, id);
            await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<FactCollector>().HandleAsync(envelope, default));
        }

        Assert.Equal(facts.Select(f => f.Id), (await FactsAsync(company.Id)).Select(f => f.Id));
        Assert.Equal(new RebuildDto(6, 0), await ReportAsync(admin, r => r.RebuildAsync()));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ReportsDbContext>().Fact.ExecuteDeleteAsync());
        await ReportAsync(admin, r => r.RebuildAsync());
        var again = await FactsAsync(company.Id);
        Assert.Equal(facts.Count, again.Count);
        Assert.All(facts.Zip(again), p => Assert.True(p.First.Says(p.Second), $"{p.First.Reference}/{p.First.Part}: {p.First.Amount} is {p.Second.Amount}"));
        Assert.Equal(net, await ValueAsync(admin));
    }

    [DatabaseFact]
    public async Task Only_who_may_read_supplier_invoices_sees_the_expense()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin, "Geheim GmbH");
        await app.ApprovedAsync(admin, new SupplierPaper { Seller = "Geheim GmbH" });
        await app.DispatchAsync();

        var clerk = TestActors.Person(company.Id, "reports.read", "invoicing.read", "sales.orders.read", "payments.read", "contacts.read", "purchasing.read");
        Assert.DoesNotContain(ReportMeasures.Expense, (await ReportAsync(clerk, r => r.SummaryAsync(Year))).Figures.Select(f => f.Measure));
        Assert.Empty((await ReportAsync(clerk, r => r.FactsAsync(ListRequest.Default))).Items);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => ReportAsync(clerk, r => r.SeriesAsync(ReportMeasures.Expense, Year)))).Code);
        using (var client = app.ClientAs(clerk))
        {
            foreach (var address in new[] { "/reports", "/reports/Facts", "/reports/Views/Edit" })
            {
                var page = await client.AssertPageAsync(address);
                Assert.DoesNotContain("Geheim", page, StringComparison.Ordinal);
                Assert.DoesNotContain("Aufwand", page, StringComparison.Ordinal);
            }
        }

        // the one who may sees it on the page, among the single values and by supplier
        var buyer = TestActors.Person(company.Id, "reports.read", PurchasingRights.InvoicesRead, "contacts.read");
        Assert.Equal([(ReportMeasures.Expense, 200m)], (await ReportAsync(buyer, r => r.SummaryAsync(Year))).Figures.Select(f => (f.Measure, f.Value!.Value)));
        using var reader = app.ClientAs(buyer);
        var shown = await reader.AssertPageAsync("/reports?period=year");
        Assert.Contains("data-figure=\"expense\" data-value=\"200", shown, StringComparison.Ordinal);
        Assert.Contains("Aufwand netto", shown, StringComparison.Ordinal);
        Assert.Contains("Geheim GmbH", await reader.AssertPageAsync("/reports/Facts"), StringComparison.Ordinal);
        Assert.Contains("Geheim GmbH", await reader.GetStringAsync(new Uri("/reports/Views/Edit?handler=Contacts&q=Geheim", UriKind.Relative)), StringComparison.Ordinal);
        var view = await app.AsAsync(buyer, sp => sp.GetRequiredService<ReportViewService>().RunAsync(
            new ViewDefinition { Measure = ReportMeasures.Expense, GroupBy = ReportGroups.Contact, Period = "thisYear" }));
        Assert.Equal(("Lieferant", "Geheim GmbH", 200m), (view.Columns[0].Title, view.Rows.Single().Name, view.Rows.Single().Value!.Value));
    }

    private Task<T> ReportAsync<T>(BizActor actor, Func<ReportService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<ReportService>()));

    private async Task<decimal?> ValueAsync(BizActor actor) => (await ReportAsync(actor, r => r.SummaryAsync(Year))).Figures.Single(f => f.Measure == ReportMeasures.Expense).Value;

    private Task<List<Fact>> FactsAsync(long company) => app.AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<ReportsDbContext>().Fact.AsNoTracking().OrderBy(f => f.Kind).ThenBy(f => f.DocumentAppId).ThenBy(f => f.Step).ThenBy(f => f.Part).ToListAsync());
}
