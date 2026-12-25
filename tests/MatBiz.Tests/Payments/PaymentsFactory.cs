using System.Collections.Concurrent;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Mail;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Payments;

/// <summary>
/// The app of the tests of payments and dunning (V-10): the module with the real invoices. Events go out when a test says so (<see cref="DispatchAsync"/>), and
/// months are closed per company (<see cref="Locks"/>), as the module tax will (S-03).
/// </summary>
public sealed class PaymentsFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string PaymentsApi = "/api/apps/v1/payments/";

    /// <summary>An amount before tax that makes an invoice over 497.40.</summary>
    public const decimal Net497 = 417.98m;

    public PaymentsFactory()
        : base(services =>
        {
            services.AddSingleton<PeriodProbe>();
            services.AddSingleton<TestMailTransport>();
            services.AddSingleton<CapturedLog>();
            services.AddSingleton<ILoggerProvider>(sp => sp.GetRequiredService<CapturedLog>());
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
            var numbers = services.Last(s => s.ServiceType == typeof(INumbers));
            services.AddScoped<INumbers>(sp => new TestNumbers(
                (INumbers)(numbers.ImplementationFactory?.Invoke(sp) ?? ActivatorUtilities.CreateInstance(sp, numbers.ImplementationType!)), sp.GetRequiredService<PeriodProbe>(), sp.GetRequiredService<IBizHost>()));
            services.AddScoped<IPeriodLocks>(sp => new TestPeriodLocks(sp.GetRequiredService<PeriodProbe>(), sp.GetRequiredService<IBizHost>()));
        })
    {
    }

    /// <summary>The last closed day of a company.</summary>
    public ConcurrentDictionary<long, DateOnly> Locks => Services.GetRequiredService<PeriodProbe>().Until;

    /// <summary>The place (from 1) of the dunning letter of a company that finds no number: the base of the data is gone for a moment.</summary>
    public ConcurrentDictionary<long, int> FailingNumbers => Services.GetRequiredService<PeriodProbe>().FailingNumbers;

    /// <summary>The way for mails, in memory.</summary>
    public TestMailTransport Transport => Services.GetRequiredService<TestMailTransport>();

    /// <summary>What the app logs, at the levels of its own settings.</summary>
    public CapturedLog Log => Services.GetRequiredService<CapturedLog>();

    /// <summary>Runs <paramref name="action"/> with the dunning as <paramref name="actor"/>.</summary>
    public Task<T> DunAsync<T>(BizActor actor, Func<DunningService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<DunningService>()));

    /// <summary>An invoice with its item that is <paramref name="days"/> days overdue today; 238.00 when no line is given.</summary>
    public async Task<DocumentDto> OverdueAsync(BizActor actor, Guid contact, int days, params DocumentLineInput[] lines)
    {
        var invoice = await InvoiceForAsync(actor, contact, d => d with { DocumentDate = Today.AddDays(-14 - days) }, lines);
        await DispatchAsync();
        return invoice;
    }

    /// <summary>Sends every mail that is due and hands out what became of it.</summary>
    public async Task SendMailAsync()
    {
        while (await Services.GetRequiredService<MailSender>().SendDueAsync() == MailSender.BatchSize)
        {
        }

        await DispatchAsync();
    }

    /// <summary>Runs <paramref name="action"/> with the bookings as <paramref name="actor"/>.</summary>
    public Task<T> PayAsync<T>(BizActor actor, Func<PaymentService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<PaymentService>()));

    /// <summary>Runs <paramref name="action"/> with the open items as <paramref name="actor"/>.</summary>
    public Task<T> ItemsAsync<T>(BizActor actor, Func<OpenItemService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<OpenItemService>()));

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => DispatchAsync(this);

    /// <summary>The same in any app (the demo is told in one without fakes).</summary>
    public static async Task DispatchAsync(BizFactory app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var events = app.Services.GetRequiredService<EventDispatcher>();
        for (var round = 0; round < 100; round++)
        {
            if (await events.DispatchOnceAsync() == 0)
            {
                return;
            }
        }

        Assert.Fail("The events do not end.");
    }

    /// <summary>An issued invoice for <paramref name="contact"/>; <paramref name="change"/> gives it a date or a cash discount.</summary>
    public async Task<DocumentDto> InvoiceForAsync(BizActor actor, Guid contact, Func<DocumentInput, DocumentInput>? change, params DocumentLineInput[] lines)
    {
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, contact, lines.Length == 0 ? [Line("Lautsprecher", 2m, 100m)] : lines);
        return await IssueAsync(actor, await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, change?.Invoke(input) ?? input)));
    }

    /// <summary>The item of a document with everything booked on it (opened when its event did not arrive yet).</summary>
    public async Task<OpenItemDetailDto> ItemOfAsync(BizActor actor, Guid document) => (await ItemsAsync(actor, i => i.ForDocumentAsync(document)))!;

    /// <summary>A payment on <paramref name="document"/>.</summary>
    public async Task<PaymentDto> PayAsync(BizActor actor, Guid document, decimal amount, decimal discount = 0m, DateOnly? day = null)
    {
        var item = (await ItemOfAsync(actor, document)).Item;
        return await PayAsync(actor, p => p.RecordAsync(new PaymentInput { Date = day ?? Today, Amount = amount, Allocations = [new AllocationInput(item.Id, amount, discount)] }));
    }

    /// <summary>Everything the module has of a company, straight from its tables: items, bookings, allocations.</summary>
    public async Task<(int Items, int Payments, int Allocations)> CountsAsync(long company)
    {
        var counts = await AsAsync(TestActors.Admin(company), async sp => await sp.GetRequiredService<KernelDbContext>().Database.SqlQuery<string>(
            $"""
            SELECT concat_ws(' ',
                (SELECT count(*) FROM payments."OpenItem" WHERE "CompanyId" = {company}),
                (SELECT count(*) FROM payments."Payment" WHERE "CompanyId" = {company}),
                (SELECT count(*) FROM payments."Allocation" WHERE "CompanyId" = {company})) AS "Value"
            """).SingleAsync());
        var parts = counts.Split(' ').Select(n => int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return (parts[0], parts[1], parts[2]);
    }

    /// <summary>
    /// Hands out the events and checks that the invoice shows exactly what the items say: open is the item plus the items of its credit notes, and paid and settled
    /// are the sums over them.
    /// </summary>
    public async Task<OpenItemDetailDto> AgreeAsync(BizActor actor, Guid invoice)
    {
        await DispatchAsync();
        var detail = await ItemOfAsync(actor, invoice);
        var balance = await BalanceAsync(actor, invoice);
        Assert.Equal(detail.Family.Sum(i => i.Open), detail.Open);
        Assert.Equal((detail.Open, detail.Family.Sum(i => i.Paid), detail.Family.Sum(i => i.Discount + i.WrittenOff + i.Offset)), (balance.Open, balance.Paid, balance.Settled));

        // an item never goes below what is owed as long as its invoice is open: a credit note is used up by its own invoice first
        Assert.True(detail.Family[0].Open <= 0m || detail.Family.Skip(1).All(n => n.Open == 0m), "a credit note is left beside an open invoice");
        Assert.False(detail.Family.Any(i => i.Open > 0m) && detail.Family.Any(i => i.Open < 0m), "an invoice and its credit notes are owed in both directions");
        return detail;
    }

    /// <summary>Stores settings of the module in <paramref name="company"/>.</summary>
    public Task SetPaymentsAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Payments, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));
}

/// <summary>The test classes that share one <see cref="PaymentsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class PaymentsCollection : ICollectionFixture<PaymentsFactory>
{
    public const string Name = "payments";
}

/// <summary>The last closed day per company, and the letter that fails.</summary>
public sealed class PeriodProbe
{
    public ConcurrentDictionary<long, DateOnly> Until { get; } = new();

    public ConcurrentDictionary<long, int> FailingNumbers { get; } = new();
}

/// <summary>The numbers of the kernel; the one a test names fails once.</summary>
internal sealed class TestNumbers(INumbers inner, PeriodProbe probe, IBizHost host) : INumbers
{
    public async Task<string> NextAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default) => (await TakeAsync(db, range, date, ct)).Number;

    public Task<TakenNumber> TakeAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default)
    {
        if (range == PaymentsModule.NoticeRange && host.Actor.CompanyId is { } company && probe.FailingNumbers.TryGetValue(company, out var left))
        {
            if (left == 1)
            {
                probe.FailingNumbers.TryRemove(company, out _);
                throw new InvalidOperationException("The database is gone.");
            }

            probe.FailingNumbers[company] = left - 1;
        }

        return inner.TakeAsync(db, range, date, ct);
    }

    public Task<string> PeekAsync(string range, DateOnly date, CancellationToken ct = default) => inner.PeekAsync(range, date, ct);
}

/// <summary>Closed months as a test says.</summary>
internal sealed class TestPeriodLocks(PeriodProbe probe, IBizHost host) : IPeriodLocks
{
    public Task<DateOnly?> LockedUntilAsync(CancellationToken ct = default) =>
        Task.FromResult<DateOnly?>(host.Actor.CompanyId is { } company && probe.Until.TryGetValue(company, out var until) ? until : null);

    public async Task<bool> IsLockedAsync(DateOnly date, CancellationToken ct = default) => date <= await LockedUntilAsync(ct);
}
