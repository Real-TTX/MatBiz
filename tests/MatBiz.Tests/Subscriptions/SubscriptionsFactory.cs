using System.Text.Json;
using MatBill.Domain.Billing;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Subscriptions.Business;
using MatBiz.Subscriptions.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Mail;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Subscriptions;

/// <summary>
/// The app of the tests of subscriptions (E-04): the module with the real invoices and contacts, the mails go into memory. Its clock goes where a test says
/// (<see cref="GoTo"/>), also back; every test has a company of its own, and the scheduler runs only where a test says so (<see cref="PassAsync"/>).
/// </summary>
public sealed class SubscriptionsFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string SubscriptionsApi = "/api/apps/v1/subscriptions/subscriptions";

    public SubscriptionsFactory()
        : base(services =>
        {
            services.AddSingleton<TestMailTransport>();
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
        })
    {
    }

    /// <summary>The way for mails, in memory.</summary>
    public TestMailTransport Transport => Services.GetRequiredService<TestMailTransport>();

    /// <summary>The clock at ten in the morning (UTC) of <paramref name="day"/>.</summary>
    public void GoTo(DateOnly day) => Clock.AdjustTime(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    /// <summary>A company with the module on, on <paramref name="today"/> (15 June 2026).</summary>
    public async Task<long> SubscriptionCompanyAsync(DateOnly? today = null)
    {
        GoTo(today ?? Today);
        var company = await CompanyAsync("Abo");
        await AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Subscriptions, withRequirements: true));
        return company;
    }

    public Task<T> SubsAsync<T>(BizActor actor, Func<SubscriptionService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SubscriptionService>()));

    public Task<T> RunnerAsync<T>(BizActor actor, Func<SubscriptionRunner, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SubscriptionRunner>()));

    /// <summary>One pass of the scheduler over the invoices of <paramref name="company"/>, as the system.</summary>
    public Task<int> PassAsync(long company, CancellationToken ct = default) => RunnerAsync(TestActors.System(company), r => r.RunDueAsync(ct));

    /// <summary>A started monthly subscription over 2 x 100.00 from today; <paramref name="change"/> makes another one of it.</summary>
    public async Task<SubscriptionDto> StartedAsync(BizActor actor, Func<SubscriptionInput, SubscriptionInput>? change = null, Guid? contact = null)
    {
        var input = new SubscriptionInput
        {
            Name = "Wartung",
            ContactId = contact ?? await CustomerAsync(actor),
            Interval = RecurrenceInterval.Monthly,
            Start = true,
            AutoIssue = true,
            Title = "Wartungsvertrag",
            Lines = [Line("Wartung", 2m, 100m)],
        };
        return await SubsAsync(actor, s => s.SaveAsync(change?.Invoke(input) ?? input, null));
    }

    /// <summary>The customer of <see cref="InvoicingFactory.CustomerAsync"/> moves and gets the address <paramref name="email"/> for mails.</summary>
    public Task MoveCustomerAsync(BizActor actor, Guid contact, string street, string? email = null) => AsAsync(actor, sp => sp.GetRequiredService<ContactService>().UpdateAsync(
        contact,
        new ContactInput
        {
            Kind = ContactKind.Company, Name = "Caf\u00e9 Elbblick", IsCustomer = true, Street = street, PostalCode = "22605", City = "Hamburg", Country = "DE", PaymentTermDays = 14, Email = email,
        },
        null));

    /// <summary>A subscription as it is stored now.</summary>
    public async Task<SubscriptionDto> StoredAsync(BizActor actor, Guid id) => (await SubsAsync(actor, s => s.GetAsync(id)))!;

    /// <summary>Its runs, the last one first.</summary>
    public Task<IReadOnlyList<SubscriptionRunDto>> RunsAsync(BizActor actor, Guid id) => RunnerAsync(actor, r => r.RunsAsync(id));

    /// <summary>Every invoice of the company, whole, the oldest date first.</summary>
    public async Task<List<DocumentDto>> InvoicesAsync(BizActor actor)
    {
        var found = new List<DocumentDto>();
        foreach (var item in (await DocsAsync(actor, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100))))).Items)
        {
            found.Add(await GetAsync(actor, item.Id));
        }

        return [.. found.OrderBy(d => d.DocumentDate).ThenBy(d => d.Number, StringComparer.Ordinal)];
    }

    /// <summary>The events of the module in <paramref name="company"/>, oldest first.</summary>
    public Task<List<(string Type, JsonElement Payload)>> TellsAsync(long company) => AsAsync(TestActors.System(company), async sp =>
        (await sp.GetRequiredService<SubscriptionsDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type.StartsWith("subscriptions."))
            .OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync())
        .Select(m => (m.Type, JsonDocument.Parse(m.Payload).RootElement.Clone())).ToList());

    /// <summary>Sends every mail that is due.</summary>
    public async Task SendMailAsync()
    {
        while (await Services.GetRequiredService<MailSender>().SendDueAsync() == MailSender.BatchSize)
        {
        }
    }

    /// <summary>The mails to <paramref name="address"/> that went out.</summary>
    public int MailsTo(string address) => Transport.Sent.Count(m => m.To.ToString().Contains(address, StringComparison.Ordinal));
}

/// <summary>The test classes that share one <see cref="SubscriptionsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SubscriptionsCollection : ICollectionFixture<SubscriptionsFactory>
{
    public const string Name = "subscriptions";
}
