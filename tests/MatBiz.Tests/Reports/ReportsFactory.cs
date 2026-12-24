using System.Data.Common;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contacts.Data;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Items.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Payments.Business;
using MatBiz.Reports.Business;
using MatBiz.Reports.Data;
using MatBiz.Reports.Models;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Reports;

/// <summary>The app of the tests of the reports (W-05): the module with the real invoices, orders and payments. Events go out when a test says so (<see cref="DispatchAsync"/>).</summary>
public sealed class ReportsFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string ReportsApi = "/api/apps/v1/reports/";

    /// <summary>The rights of a person who sees every figure.</summary>
    public static readonly string[] Viewer = ["reports.read", "invoicing.read", "sales.orders.read", "payments.read", "contacts.read"];

    /// <summary>The year of the tests.</summary>
    public static readonly PeriodInput Year = new() { Kind = PeriodKind.Year };

    public ReportsFactory()
        : this(new QueryCount())
    {
    }

    private ReportsFactory(QueryCount queries)
        : base(services => services.ConfigureDbContext<ReportsDbContext>(o => o.AddInterceptors(queries)))
    {
        Queries = queries;
    }

    /// <summary>The queries on the tables of the reports.</summary>
    internal QueryCount Queries { get; }

    /// <summary>Runs <paramref name="action"/> with the figures as <paramref name="actor"/>.</summary>
    public Task<T> ReportAsync<T>(BizActor actor, Func<ReportService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ReportService>()));

    /// <summary>Runs <paramref name="action"/> with the views as <paramref name="actor"/>.</summary>
    public Task<T> ViewsAsync<T>(BizActor actor, Func<ReportViewService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ReportViewService>()));

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>A customer called <paramref name="name"/>.</summary>
    public Task<Guid> CustomerAsync(BizActor actor, string name) => CustomerAsync(actor, c => c with { Name = name });

    /// <summary>Calls the customer <paramref name="contact"/> <paramref name="name"/> from now on.</summary>
    public Task RenameAsync(BizActor actor, Guid contact, string name) => AsAsync(actor, sp =>
        sp.GetRequiredService<ContactService>().UpdateAsync(
            contact, new ContactInput { Kind = ContactKind.Company, Name = name, IsCustomer = true, Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Country = "DE", PaymentTermDays = 14 }, null));

    /// <summary>Takes the customer <paramref name="contact"/> away as if it had been deleted, although documents name it.</summary>
    public async Task ForgetAsync(BizActor actor, Guid contact) => Assert.Equal(1, await AsAsync(actor, sp =>
        sp.GetRequiredService<ContactsDbContext>().Contact.Where(c => c.AppId == contact).ExecuteUpdateAsync(s => s.SetProperty(c => c.UpdateState, UpdateState.Deleted))));

    /// <summary>An item called <paramref name="name"/>.</summary>
    public Task<ItemDto> ItemAsync(BizActor actor, string name, decimal price) =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = price, TracksStock = false }));

    /// <summary>An issued invoice for <paramref name="contact"/> on <paramref name="day"/>; <paramref name="change"/> gives it a discount or a currency.</summary>
    public async Task<DocumentDto> InvoiceOnAsync(BizActor actor, Guid contact, DateOnly day, Func<DocumentInput, DocumentInput>? change, params DocumentLineInput[] lines)
    {
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, contact, lines) with { DocumentDate = day };
        return await IssueAsync(actor, await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, change?.Invoke(input) ?? input)));
    }

    /// <summary>An issued invoice over <paramref name="net"/> before tax.</summary>
    public Task<DocumentDto> InvoiceOnAsync(BizActor actor, Guid contact, DateOnly day, decimal net) => InvoiceOnAsync(actor, contact, day, null, Line("Lautsprecher", 1m, net));

    /// <summary>A payment on <paramref name="invoice"/>.</summary>
    public Task<PaymentDto> PayAsync(BizActor actor, Guid invoice, decimal amount, DateOnly day) => AsAsync(actor, async sp =>
    {
        var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
        return await sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = day, Amount = amount, Allocations = [new AllocationInput(item.Id, amount)] });
    });

    /// <summary>The single values of a company, straight from the table, in the order of their keys.</summary>
    internal Task<List<Fact>> FactsAsync(long company) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<ReportsDbContext>().Fact.AsNoTracking().OrderBy(f => f.Kind).ThenBy(f => f.DocumentAppId).ThenBy(f => f.Step).ThenBy(f => f.Part).ToListAsync());

    /// <summary>Puts single values into a company, for figures no document is needed for.</summary>
    internal Task AddAsync(long company, params Fact[] facts) => AsAsync(TestActors.System(company), async sp =>
    {
        var db = sp.GetRequiredService<ReportsDbContext>();
        db.AddRange(facts);
        return await db.SaveChangesAsync();
    });

    /// <summary>Revenue of <paramref name="amount"/> on <paramref name="day"/>: an invoice of its own with one line.</summary>
    internal static Fact Revenue(DateOnly day, decimal amount, Guid? contact = null, string? name = null, Guid? item = null, string? itemName = null) => new()
    {
        Kind = FactKind.Revenue, FactDate = day, ComparedFrom = day, DocumentType = InvoicingDocuments.Invoice, DocumentAppId = Guid.CreateVersion7(), Part = 1, Reference = "RE-1", ContactAppId = contact, ContactName = name,
        ItemAppId = item, ItemName = itemName, Quantity = 1m, Amount = amount, Currency = "EUR", TaxCase = "taxable", TaxPercent = 19m, Documents = 1, Stands = true,
    };

    /// <summary>An event as the outbox hands it out, with an id of its own.</summary>
    public static EventEnvelope Envelope<T>(string type, T payload) =>
        new(Guid.CreateVersion7(), type, 1, Start.UtcDateTime, null, null, "test", null, JsonSerializer.SerializeToElement(payload, BizJson.Options));

    /// <summary>Hands <paramref name="envelope"/> to the module as the dispatcher does.</summary>
    public Task HandleAsync(long company, EventEnvelope envelope) => AsAsync(TestActors.System(company), sp => sp.GetRequiredService<FactCollector>().HandleAsync(envelope, default));

    /// <summary>The value of a figure of <paramref name="period"/>.</summary>
    public async Task<decimal?> ValueAsync(BizActor actor, string measure, PeriodInput? period = null) =>
        (await ReportAsync(actor, r => r.SummaryAsync(period ?? Year))).Figures.Single(f => f.Measure == measure).Value;

    /// <summary>Stores settings of the module in <paramref name="company"/>.</summary>
    public Task SetReportsAsync(long company, string key, string value) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Reports, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { [key] = value })));

    /// <summary>Days of one's own.</summary>
    public static PeriodInput Between(DateOnly from, DateOnly to) => new() { Kind = PeriodKind.Custom, From = from, To = to };
}

/// <summary>The test classes that share one <see cref="ReportsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ReportsCollection : ICollectionFixture<ReportsFactory>
{
    public const string Name = "reports";
}

/// <summary>Counts the queries of the reports while a test asks for it, and does something before one of them.</summary>
internal sealed class QueryCount : DbCommandInterceptor
{
    private int _count;

    /// <summary>What to do before a command runs; null for nothing. A test that sets it takes it away again.</summary>
    public Func<DbCommand, Task>? Before { get; set; }

    /// <summary>The queries since the last call.</summary>
    public int Take() => Interlocked.Exchange(ref _count, 0);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        if (Before is { } before)
        {
            await before(command);
        }

        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    /// <summary>What answers nothing (a lock, an update) is no query to count, but a test may come before it.</summary>
    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Before is { } before)
        {
            await before(command);
        }

        return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
