using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace MatBiz.Tests.Invoicing;

/// <summary>
/// The app of the tests of invoices and credit notes (V-09): the module with the real contacts, items and orders. The test module <c>hold</c> adds a step
/// to every issue that waits or fails where a test says so (<see cref="InvoicingProbe"/>).
/// </summary>
public class InvoicingFactory : BizFactory
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/invoicing/";

    /// <summary>The day of the tests (<see cref="BizFactory.Clock"/>).</summary>
    public static readonly DateOnly Today = new(2026, 6, 15);

    public InvoicingFactory()
        : this(null)
    {
    }

    /// <param name="more">What a module that builds on invoices changes too (payments, V-10).</param>
    protected InvoicingFactory(Action<IServiceCollection>? more)
        : base(services =>
        {
            services.AddSingleton<InvoicingProbe>();
            services.AddBizModule(new HoldModule());
            more?.Invoke(services);
        })
    {
    }

    /// <summary>What the step of the issue is told.</summary>
    public InvoicingProbe Probe => Services.GetRequiredService<InvoicingProbe>();

    /// <summary>A company of its own with every core module on and what an e-invoice needs in its master data.</summary>
    public async Task<long> CompanyAsync(string name = "Rechnung", string country = "DE", bool complete = true)
    {
        var company = (await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6])).Id;
        if (!complete)
        {
            return company;
        }

        await AsAsync(TestActors.Admin(company), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await companies.SaveAsync(master.Id, master.ToInput() with
            {
                Street = "Speicherstrasse 12",
                PostalCode = country == "CH" ? "8001" : "20457",
                City = country == "CH" ? "Zuerich" : "Hamburg",
                Country = country,
                Currency = country == "CH" ? "CHF" : "EUR",
                ContactName = "Mara Klang",
                ContactPhone = "+49 40 5550142",
                ContactEmail = "rechnung@klang.example",
                VatId = country == "CH" ? "CHE-123.456.789 MWST" : "DE123456789",
                TaxNumber = country == "CH" ? null : "37/123/45678",
            }, master.Revision);
            await companies.SaveBankAccountAsync(
                new BankAccountInput(null, "Hausbank", "Bank", country == "CH" ? "CH44 3199 9123 0008 8901 2" : "DE89 3704 0044 0532 0130 00", null, null, true), null);
        });
        return company;
    }

    /// <summary>Runs <paramref name="action"/> with the documents as <paramref name="actor"/>.</summary>
    public Task<T> DocsAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>Runs <paramref name="action"/> with the module's service as <paramref name="actor"/>.</summary>
    public Task<T> InvoicesAsync<T>(BizActor actor, Func<InvoiceService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<InvoiceService>()));

    /// <summary>A document as it is stored now.</summary>
    public async Task<DocumentDto> GetAsync(BizActor actor, Guid id) => (await DocsAsync(actor, d => d.GetAsync(id)))!;

    /// <summary>What is open of an invoice now.</summary>
    public async Task<InvoiceBalanceDto> BalanceAsync(BizActor actor, Guid id) => (await InvoicesAsync(actor, i => i.BalanceAsync(id)))!;

    /// <summary>A business customer with 14 days to pay; <paramref name="change"/> makes another one of it.</summary>
    public async Task<Guid> CustomerAsync(BizActor actor, Func<ContactInput, ContactInput>? change = null)
    {
        var input = new ContactInput
        {
            Kind = ContactKind.Company, Name = "Caf\u00e9 Elbblick", IsCustomer = true, Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Country = "DE", PaymentTermDays = 14,
        };
        return await AsAsync(actor, async sp => (await sp.GetRequiredService<ContactService>().CreateAsync(change?.Invoke(input) ?? input)).Id);
    }

    /// <summary>A new document of <paramref name="typeId"/> for <paramref name="contact"/>, as the editor starts it.</summary>
    public Task<DocumentInput> InputAsync(BizActor actor, string typeId, Guid contact, params DocumentLineInput[] lines) => AsAsync(actor, async sp =>
        await sp.GetRequiredService<IDocumentEditor>().PrepareAsync(typeId, new PrepareInput(contact), sp.GetRequiredService<InvoicingDefaults>().Invoice) with { Lines = lines });

    /// <summary>A draft of an invoice for a new customer; 2 x 100.00 when no line is given.</summary>
    public async Task<DocumentDto> DraftAsync(BizActor actor, params DocumentLineInput[] lines)
    {
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, await CustomerAsync(actor), lines.Length == 0 ? [Line("Lautsprecher", 2m, 100m)] : lines);
        return await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
    }

    /// <summary>An issued invoice for a new customer.</summary>
    public async Task<DocumentDto> InvoiceAsync(BizActor actor, params DocumentLineInput[] lines) => await ActAsync(actor, await DraftAsync(actor, lines), InvoiceActions.Issue);

    /// <summary>A confirmed order; <paramref name="change"/> gives it a discount.</summary>
    public async Task<DocumentDto> OrderAsync(BizActor actor, Func<DocumentInput, DocumentInput>? change, params DocumentLineInput[] lines)
    {
        var input = await InputAsync(actor, SalesDocuments.Order, await CustomerAsync(actor), lines);
        var order = await DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Order, change?.Invoke(input) ?? input));
        return await ActAsync(actor, order, OrderActions.Confirm);
    }

    /// <summary>A draft over <paramref name="quantities"/> of the item lines of <paramref name="order"/> (zero leaves a line out); without any, over everything open.</summary>
    public Task<DocumentDto> PartAsync(BizActor actor, DocumentDto order, params decimal[] quantities)
    {
        ArgumentNullException.ThrowIfNull(order);
        var items = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var lines = quantities.Select((q, i) => new SuccessorLineInput(items[i].Id, q)).Where(l => l.Quantity != 0m).ToList();
        return DocsAsync(actor, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [order.Id], lines.Count == 0 ? null : lines)));
    }

    /// <summary>A draft of a credit note over <paramref name="quantities"/> of the item lines of <paramref name="invoice"/> (zero leaves a line out).</summary>
    public Task<DocumentDto> CreditAsync(BizActor actor, DocumentDto invoice, params decimal[] quantities)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var items = invoice.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        return DocsAsync(actor, d => d.CreateCounterAsync(
            invoice.Id, new CounterInput([.. quantities.Select((q, i) => new CounterLineInput(items[i].Id, q)).Where(l => l.Quantity != 0m)])));
    }

    /// <summary>Takes <paramref name="action"/> with the revision of <paramref name="document"/>.</summary>
    public Task<DocumentDto> ActAsync(BizActor actor, DocumentDto document, string action, string? reason = null) =>
        DocsAsync(actor, d => d.TransitionAsync(document.Id, action, document.Revision, reason));

    /// <summary>Issues <paramref name="document"/>.</summary>
    public Task<DocumentDto> IssueAsync(BizActor actor, DocumentDto document) => ActAsync(actor, document, InvoiceActions.Issue);

    /// <summary>Cancels an invoice as it is stored now.</summary>
    public async Task<DocumentDto> CancelAsync(BizActor actor, Guid invoice, string reason = "Falsch") => await ActAsync(actor, await GetAsync(actor, invoice), InvoiceActions.Cancel, reason);

    /// <summary>The credit notes of an invoice, the oldest first, whole.</summary>
    public async Task<List<DocumentDto>> CreditNotesAsync(BizActor actor, Guid invoice)
    {
        var found = new List<DocumentDto>();
        foreach (var counter in (await DocsAsync(actor, d => d.ChainAsync(invoice))).Counters)
        {
            found.Add(await GetAsync(actor, counter.Id));
        }

        return [.. found.OrderBy(c => c.Number, StringComparer.Ordinal)];
    }

    /// <summary>The text of the PDF of a document.</summary>
    public Task<string> PaperAsync(BizActor actor, Guid id) => AsAsync(actor, async sp =>
    {
        using var pdf = PdfDocument.Open((await sp.GetRequiredService<IDocumentOutput>().PdfAsync(id)).Content);
        return string.Join('\n', pdf.GetPages().Select(p => p.Text));
    });

    /// <summary>A line written by hand.</summary>
    public static DocumentLineInput Line(string name, decimal quantity, decimal price, decimal discount = 0m, string rate = "standard") =>
        new() { Name = name, Quantity = quantity, UnitPrice = price, DiscountPercent = discount, Unit = "Stk", RateClass = rate };

    /// <summary>The events of the module in the outbox for <paramref name="company"/>, oldest first.</summary>
    public Task<List<(string Type, InvoiceEvent Event)>> EventsAsync(long company) => AsAsync(TestActors.Admin(company), async sp =>
        (await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company && m.Type.StartsWith("invoicing."))
            .OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync())
        .Select(m => (m.Type, JsonSerializer.Deserialize<InvoiceEvent>(m.Payload, PageKit.Json)!)).ToList());

    /// <summary>Stores settings of the module in <paramref name="company"/>.</summary>
    public Task SetAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Invoicing, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));

    /// <summary>Switches <paramref name="module"/> in <paramref name="company"/> off (invoices: the taxes and the payments before them, which need them), runs <paramref name="action"/>, and on again.</summary>
    public async Task WhileOffAsync(long company, string module, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var admin = TestActors.Admin(company);
        string[] modules = module == ModuleIds.Invoicing ? [ModuleIds.Tax, ModuleIds.Payments, module] : [module];
        foreach (var id in modules)
        {
            await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(id));
        }

        try
        {
            await action();
        }
        finally
        {
            foreach (var id in modules.Reverse())
            {
                await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(id, false));
            }
        }
    }

    /// <summary>The code of what <paramref name="call"/> is refused with; null when it is not.</summary>
    public static async Task<string?> CodeAsync(Func<Task> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call();
            return null;
        }
        catch (BizException ex)
        {
            return ex.Code;
        }
    }
}

/// <summary>The test classes that share one <see cref="InvoicingFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class InvoicingCollection : ICollectionFixture<InvoicingFactory>
{
    public const string Name = "invoicing";
}

/// <summary>What the step of the issue is told, per company.</summary>
public sealed class InvoicingProbe
{
    /// <summary>The issue of a document of this type fails in these companies.</summary>
    public ConcurrentDictionary<long, string> FailingIssue { get; } = new();

    /// <summary>Every issue waits this long in these companies, holding what it holds.</summary>
    public ConcurrentDictionary<long, TimeSpan> IssueDelay { get; } = new();
}

/// <summary>The test module <c>hold</c>: nothing but a step of every issue.</summary>
public sealed class HoldModule : BizModule
{
    public override string Id => "hold";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 95;

    public override void Describe(ModuleBuilder module) => module.DocumentIssueStep<HoldStep>();
}

/// <summary>A step of every issue, steered by <see cref="InvoicingProbe"/>.</summary>
public sealed class HoldStep(InvoicingProbe probe, IBizHost host) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (host.Actor.CompanyId is not { } company)
        {
            return;
        }

        if (probe.IssueDelay.TryGetValue(company, out var delay))
        {
            await Task.Delay(delay, ct);
        }

        if (probe.FailingIssue.TryGetValue(company, out var type) && type == context.Type.Id)
        {
            throw new InvalidOperationException("The paper could not be made.");
        }
    }
}
