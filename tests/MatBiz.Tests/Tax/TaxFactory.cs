using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Invoicing.Data;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Payments.Business;
using MatBiz.Payments.Data;
using MatBiz.Purchasing.Business;
using MatBiz.Purchasing.Data;
using MatBiz.Tax.Business;
using MatBiz.Tax.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Reports;
using MatBiz.Tests.Support;
using MatBiz.Used.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Tax;

/// <summary>The app of the tests of the taxes (S-01): the module with the real invoices, supplier invoices, payments and reports. Today is 15 June 2026, so May is the last month that is over.</summary>
public sealed class TaxFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string TaxApi = "/api/apps/v1/tax/";

    /// <summary>The month that is over.</summary>
    public static readonly TaxPeriod May = new(2026, TaxPeriodKind.Month, 5);

    /// <summary>The month that runs.</summary>
    public static readonly TaxPeriod June = new(2026, TaxPeriodKind.Month, 6);

    public TaxFactory()
        : this(new QueryCount())
    {
    }

    private TaxFactory(QueryCount queries)
        : base(services =>
        {
            services.ConfigureDbContext<TaxDbContext>(o => o.AddInterceptors(queries));
            services.ConfigureDbContext<KernelDbContext>(o => o.AddInterceptors(queries));
            services.ConfigureDbContext<InvoicingDbContext>(o => o.AddInterceptors(queries));
            services.ConfigureDbContext<PaymentsDbContext>(o => o.AddInterceptors(queries));
            services.ConfigureDbContext<PurchasingDbContext>(o => o.AddInterceptors(queries));
            services.ConfigureDbContext<UsedDbContext>(o => o.AddInterceptors(queries));
        })
    {
        Queries = queries;
    }

    /// <summary>The queries on every table the return is made of.</summary>
    internal QueryCount Queries { get; }

    /// <summary>A day in May.</summary>
    public static DateOnly InMay(int day) => new(2026, 5, day);

    public Task<T> ReturnsAsync<T>(BizActor actor, Func<VatReturnService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<VatReturnService>()));

    public Task<T> StatementsAsync<T>(BizActor actor, Func<TaxReportService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<TaxReportService>()));

    public Task<T> SettingsAsync<T>(BizActor actor, Func<TaxSettingsService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<TaxSettingsService>()));

    /// <summary>The return of <paramref name="period"/>.</summary>
    public Task<VatReturnDto> ReturnAsync(BizActor actor, TaxPeriod period) => ReturnsAsync(actor, r => r.ComputeAsync(period));

    /// <summary>Base and tax of a field.</summary>
    public static (decimal Base, decimal Tax) Of(VatReturnDto dto, string field)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var found = dto.Fields.Single(f => f.Key == field);
        return (found.Base, found.Tax);
    }

    /// <summary>An issued invoice whose supply was on <paramref name="supply"/>; its own date is the same day, or <paramref name="dated"/>.</summary>
    public async Task<DocumentDto> InvoiceOnAsync(
        BizActor actor, Guid contact, DateOnly supply, decimal net, DateOnly? dated = null, Func<DocumentInput, DocumentInput>? change = null, string rate = "standard") =>
        await IssueAsync(actor, await DraftOnAsync(actor, contact, supply, net, dated, change, rate));

    /// <summary>A draft of the same.</summary>
    public async Task<DocumentDto> DraftOnAsync(
        BizActor actor, Guid contact, DateOnly supply, decimal net, DateOnly? dated = null, Func<DocumentInput, DocumentInput>? change = null, string rate = "standard")
    {
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, contact, Line("Lautsprecher", 1m, net, rate: rate)) with { DocumentDate = dated ?? supply, SupplyDate = supply, SupplyDateTo = null };
        return await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, change?.Invoke(input) ?? input));
    }

    /// <summary>A payment on an invoice.</summary>
    public Task<PaymentDto> PayAsync(BizActor actor, Guid invoice, decimal amount, decimal discount, DateOnly day) => AsAsync(actor, async sp =>
    {
        var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
        return await sp.GetRequiredService<PaymentService>().RecordAsync(new PaymentInput { Date = day, Amount = amount, Allocations = [new AllocationInput(item.Id, amount, discount)] });
    });

    /// <summary>An approved invoice of a supplier: it arrives today.</summary>
    internal async Task<DocumentDto> ApprovedAsync(BizActor actor, SupplierPaper paper, string? reason = null)
    {
        var bytes = paper.Xml();
        var draft = (await AsAsync(actor, sp => sp.GetRequiredService<IncomingInvoiceService>().ImportAsync(new FileUpload("rechnung.xml", bytes.Length, new MemoryStream(bytes))))).Document;
        return await AsAsync(actor, sp => sp.GetRequiredService<IncomingInvoiceService>().ApproveAsync(draft.Id, reason));
    }

    /// <summary>Two suppliers the papers know: one at home, one in France.</summary>
    public Task VendorsAsync(BizActor actor) => AsAsync(actor, async sp =>
    {
        var contacts = sp.GetRequiredService<ContactService>();
        await contacts.CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = "HiFi-Versand", IsSupplier = true, Street = "Landsberger Str. 101", PostalCode = "80339", City = "Muenchen", Country = "DE", VatId = "DE136695976", Iban = "DE89370400440532013000",
        });
        await contacts.CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = "Son et Lumiere", IsSupplier = true, Street = "Rue de Rivoli 1", PostalCode = "75001", City = "Paris", Country = "FR", VatId = "FR40303265045", Iban = "DE89370400440532013000",
        });
    });

    /// <summary>A document with another tax case for the whole of it; not as an e-invoice, whose rules are not what is tested here.</summary>
    public static Func<DocumentInput, DocumentInput> Case(string taxCase, string? reason = null) => d => d with { TaxCase = taxCase, ExemptionReason = reason, EInvoiceFormat = EInvoiceFormat.None };

    /// <summary>A business customer in France with a VAT id.</summary>
    public Task<Guid> FrenchAsync(BizActor actor, string name = "Caf\u00e9 Lumi\u00e8re", string? vatId = "FR40303265045") =>
        CustomerAsync(actor, c => c with { Name = name, Street = "Rue de Rivoli 1", PostalCode = "75001", City = "Paris", Country = "FR", VatId = vatId });

    /// <summary>Changes the master data of the company.</summary>
    public Task MasterAsync(long company, Func<CompanyInput, CompanyInput> change) => AsAsync(TestActors.Admin(company), async sp =>
    {
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, change(master.ToInput()), master.Revision);
    });

    /// <summary>Stores settings of the module.</summary>
    public Task SetTaxAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Tax, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));
}

/// <summary>The test classes that share one <see cref="TaxFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class TaxCollection : ICollectionFixture<TaxFactory>
{
    public const string Name = "tax";
}
