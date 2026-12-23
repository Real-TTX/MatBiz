using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Sales.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>The quotes and orders of the demo „Klangwerk".</summary>
public sealed class SalesDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_the_quote_of_the_mockup_and_a_second_run_changes_nothing()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        Task<T> DocsAsync<T>(Func<IDocuments, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<IDocuments>()));

        // the mockup, sum by sum
        var quote = (await DocsAsync(d => d.GetAsync(context.GetAppId("sales.quote.cafe"))))!;
        Assert.Equal(("AN-2026-0193", SalesDemo.CafeElbblick, "draft"), (quote.Number, quote.Contact?.Name, quote.State));
        Assert.Equal((5500.20m, 54.82m, 5445.38m, 1034.62m, 6480.00m), (quote.Totals.LinesTotal, quote.Totals.Discount, quote.Totals.Net, quote.Totals.Tax, quote.Totals.Gross));
        Assert.Equal(6, quote.Lines.Count(l => l.Kind == DocumentLineKind.Item));
        Assert.Empty(quote.Problems);

        // the search finds it by its number
        var found = await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SearchAsync("AN-2026-0193"));
        Assert.Contains(found.Groups.SelectMany(g => g.Items), i => i.Record.Type == SalesDocuments.Quote && i.Record.Id == quote.Id);

        var before = await StatesAsync();
        Assert.Equal(
            ["sales.delivery LS-2026-0204 issued", "sales.order AU-2026-0112 completed", "sales.order AU-2026-0113 confirmed", "sales.order AU-2026-0114 open", "sales.order AU-2026-0115 partlyDelivered",
                "sales.quote AN-2026-0189 accepted", "sales.quote AN-2026-0190 sent", "sales.quote AN-2026-0191 accepted", "sales.quote AN-2026-0192 sent", "sales.quote AN-2026-0193 draft"],
            before);
        await seeder.RunAsync();
        Assert.Equal(before, await StatesAsync());

        async Task<List<string>> StatesAsync()
        {
            var all = new List<string>();
            foreach (var type in new[] { SalesDocuments.Order, SalesDocuments.Quote, SalesDocuments.Delivery })
            {
                all.AddRange((await DocsAsync(d => d.ListAsync(new DocumentQuery(type)))).Items.Select(i => $"{i.TypeId} {i.Number} {i.State}"));
            }

            return [.. all.Order(StringComparer.Ordinal)];
        }
    }
}
