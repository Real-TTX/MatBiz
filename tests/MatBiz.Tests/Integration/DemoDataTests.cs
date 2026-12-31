using System.Text;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>What the demo „Klangwerk" shows of the sales chain as a whole (V-12); what one module brings is tested with that module.</summary>
public sealed class DemoDataTests(KlangwerkFixture demo) : IClassFixture<KlangwerkFixture>
{
    [DatabaseFact]
    public async Task The_seeder_runs_twice_without_duplicates()
    {
        var (app, _) = await demo.SeededAsync();
        var before = await CountsAsync();
        await app.Services.GetRequiredService<DemoSeeder>().RunAsync();
        await PaymentsFactory.DispatchAsync(app);
        Assert.Equal(before, await CountsAsync());

        // the rows of what a person sees; logs, the outbox and the runs of the seeder itself may grow
        Task<string[]> CountsAsync() => app.AsAsync(demo.Admin, async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>().Database;
            string[] tables = ["contacts.\"Contact\"", "items.\"Item\"", "kernel.\"Document\"", "kernel.\"DocumentLine\"", "payments.\"OpenItem\"", "payments.\"Payment\"", "payments.\"DunningNotice\""];
            var counts = new List<string>();
            foreach (var table in tables)
            {
#pragma warning disable EF1002 // the names stand above
                counts.Add(table + " " + await db.SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM {table}").SingleAsync());
#pragma warning restore EF1002
            }

            Assert.All(counts, c => Assert.False(c.EndsWith(" 0", StringComparison.Ordinal), c));
            return counts.ToArray();
        });
    }

    [DatabaseFact]
    public async Task Every_issued_demo_invoice_has_pdf_and_xml()
    {
        var (app, context) = await demo.SeededAsync();
        var businesses = 0;
        var invoices = await demo.InvoicesAsync();
        var issued = invoices.Where(i => i.Phase != DocumentPhase.Draft).ToList();
        Assert.True(issued.Count >= 27, "issued: " + issued.Count);
        await app.AsAsync(demo.Admin, async sp =>
        {
            var output = sp.GetRequiredService<IDocumentOutput>();
            foreach (var invoice in issued)
            {
                // a private person gets the PDF alone (V-09)
                var document = (await sp.GetRequiredService<IDocuments>().GetAsync(invoice.Id))!;
                Assert.Equal(document.Contact!.IsBusiness, document.EInvoiceFormat != EInvoiceFormat.None);
                businesses += document.Contact.IsBusiness ? 1 : 0;
                var kinds = (await output.ArtifactsAsync(invoice.Id)).Select(a => a.Kind).ToList();
                Assert.True(kinds.Contains(DocumentArtifactKind.Pdf) && kinds.Contains(DocumentArtifactKind.Xml) == document.Contact.IsBusiness, $"{invoice.Number}: {string.Join(", ", kinds)}");
            }

            // stored under this name is not enough: that of the mockup is read
            Assert.True(businesses >= 15, "businesses: " + businesses);
            var mockup = context.GetAppId("invoicing.invoice.mockup");
            Assert.Equal("%PDF-", Encoding.ASCII.GetString((await output.PdfAsync(mockup)).Content, 0, 5));
            Assert.Contains("RE-2026-0431", Encoding.UTF8.GetString((await output.XmlAsync(mockup)).Content), StringComparison.Ordinal);
        });
    }

    [DatabaseFact]
    public async Task Every_month_of_last_year_and_this_one_has_revenue()
    {
        await demo.SeededAsync();
        var months = (await demo.InvoicesAsync()).Where(i => i.Phase == DocumentPhase.Issued).Select(i => new DateOnly(i.DocumentDate.Year, i.DocumentDate.Month, 1)).ToHashSet();
        for (var month = new DateOnly(2025, 1, 1); month <= new DateOnly(2026, 6, 1); month = month.AddMonths(1))
        {
            Assert.Contains(month, months);
        }
    }

    [DatabaseFact]
    public async Task The_list_has_something_in_every_view_and_both_dunning_letters()
    {
        var (app, context) = await demo.SeededAsync();
        foreach (var status in new[] { InvoiceList.Open, InvoiceList.Overdue, InvoiceList.Draft, InvoiceList.Paid })
        {
            Assert.NotEmpty(await demo.InvoicesAsync(status));
        }

        // reminded: a letter of each level the mockup shows
        async Task<(int Level, string? Name)> LevelAsync(string name)
        {
            var item = await app.AsAsync(demo.Admin, sp => sp.GetRequiredService<OpenItemService>().ForDocumentAsync(context.GetAppId("invoicing.invoice." + name)));
            return (item!.Item.DunningLevel, item.Item.DunningName);
        }

        Assert.Equal((2, "1. Mahnung"), await LevelAsync("reminded"));
        Assert.Equal((3, "2. Mahnung"), await LevelAsync("dunned"));
    }

    [DatabaseFact]
    public async Task One_invoice_goes_to_another_country_of_the_union_and_one_is_of_13b()
    {
        var (app, _) = await demo.SeededAsync();
        var cases = new List<(string? Case, decimal Tax)>();
        foreach (var invoice in (await demo.InvoicesAsync()).Where(i => i.Phase == DocumentPhase.Issued && i.NetTotal == i.GrossTotal))
        {
            var document = (await app.AsAsync(demo.Admin, sp => sp.GetRequiredService<IDocuments>().GetAsync(invoice.Id)))!;
            cases.Add((document.TaxCase, document.Totals.Tax));
        }

        // an invoice over used goods says no tax either: its lines are of the margin scheme (E-01)
        Assert.Equal([(TaxCaseKeys.IntraEuSupply, 0m), (TaxCaseKeys.ReverseCharge, 0m)], cases.Where(c => c.Case != TaxCaseKeys.Taxable).Order());
    }

    [DatabaseFact]
    public async Task In_the_first_days_of_a_year_the_demo_is_as_full_as_in_june()
    {
        await using var app = new BizFactory();
        app.Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));
        var context = await app.Services.GetRequiredService<DemoSeeder>().RunAsync();
        await PaymentsFactory.DispatchAsync(app);
        var admin = TestActors.Admin(context.CompanyId);

        var mockup = (await app.AsAsync(admin, sp => sp.GetRequiredService<IDocuments>().GetAsync(context.GetAppId("invoicing.invoice.mockup"))))!;
        Assert.Equal("RE-2027-0431", mockup.Number);
        var summary = await app.AsAsync(admin, sp => sp.GetRequiredService<InvoiceService>().SummaryAsync());
        Assert.True(summary is { Overdue: >= 3, Drafts: >= 2, Paid: >= 12 }, summary.ToString());

        // numbers and dates agree in both years
        var issued = (await KlangwerkFixture.InvoicesAsync(app, admin, null)).Where(i => i.Number is not null).OrderBy(i => i.Number, StringComparer.Ordinal).ToList();
        Assert.Equal([2026, 2027], issued.Select(i => i.DocumentDate.Year).Distinct());
        foreach (var name in InvoicingDemo.Invoices)
        {
            Assert.NotNull(context.FindAppId("invoicing.invoice." + name));
        }
    }
}

/// <summary>The demo in an app of its own, seeded once for the class when the first test asks for it.</summary>
public sealed class KlangwerkFixture : IAsyncDisposable, IDisposable
{
    private BizFactory? _app;
    private DemoContext? _context;

    /// <summary>The administrator in the demo's company.</summary>
    public BizActor Admin => TestActors.Admin(_context!.CompanyId);

    /// <summary>The app with the demo in it.</summary>
    public async Task<(BizFactory App, DemoContext Context)> SeededAsync()
    {
        if (_context is null)
        {
            _app = new BizFactory();
            _context = await _app.Services.GetRequiredService<DemoSeeder>().RunAsync();
            await PaymentsFactory.DispatchAsync(_app);
        }

        return (_app!, _context);
    }

    /// <summary>The invoices of the list in one of its views; all of them without one.</summary>
    public Task<List<InvoiceListItem>> InvoicesAsync(string? status = null) => InvoicesAsync(_app!, Admin, status);

    internal static Task<List<InvoiceListItem>> InvoicesAsync(BizFactory app, BizActor admin, string? status)
    {
        var filters = new Dictionary<string, string>(StringComparer.Ordinal) { [InvoiceList.KindFilter] = "invoice" };
        if (status is not null)
        {
            filters[InvoiceList.StatusFilter] = status;
        }

        return app.AsAsync(admin, async sp => await sp.GetRequiredService<InvoiceService>().AllAsync(new ListRequest { Filters = filters }, default).ToListAsync());
    }

    public void Dispose() => _app?.Dispose();

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}
