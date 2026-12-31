using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Reports.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Reports;

/// <summary>The demo „Klangwerk" has no values of its own: the figures come from the documents the other modules made.</summary>
public sealed class ReportsDemoTests
{
    [DatabaseFact]
    public async Task The_figures_of_the_demo_are_those_of_its_documents()
    {
        await using var app = new BizFactory();
        var context = await app.Services.GetRequiredService<DemoSeeder>().RunAsync();
        await PaymentsFactory.DispatchAsync(app);
        var admin = TestActors.Admin(context.CompanyId);
        Task<T> ReportAsync<T>(Func<ReportService, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<ReportService>()));

        var invoices = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocuments>().ListAsync(
            new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100)) { AlsoTypes = [InvoicingDocuments.CreditNote] }));
        var issued = invoices.Items.Where(i => i.Number is not null && i.DocumentDate.Year == BizFactory.Start.Year).ToList();
        var year = new PeriodInput { Kind = PeriodKind.Year };
        var summary = await ReportAsync(r => r.SummaryAsync(year));
        Assert.Equal(issued.Sum(i => i.NetTotal), summary.Figures.Single(f => f.Measure == ReportMeasures.Revenue).Value);
        Assert.Equal(issued.Count(i => i.TypeId == InvoicingDocuments.Invoice), summary.Figures.Single(f => f.Measure == ReportMeasures.Invoices).Value);
        Assert.All(summary.Figures, f => Assert.True(f.Value > 0m, f.Measure));
        Assert.Equal((1, 0), (summary.CancelledInvoices, summary.LeftOut));
        Assert.NotEmpty(await ReportAsync(r => r.TopContactsAsync(year)));
        Assert.All(await ReportAsync(r => r.TopItemsAsync(year)), i => Assert.NotNull(i.Number));

        // read anew they stay the same
        Assert.Equal(0, (await ReportAsync(r => r.RebuildAsync())).Changed);
    }
}
