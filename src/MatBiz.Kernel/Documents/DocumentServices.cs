using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Documents;

/// <summary>The registration of the document core (V-04).</summary>
internal static class DocumentServices
{
    /// <summary>
    /// <see cref="IDocuments"/>, <see cref="IPaymentTerms"/>, <see cref="ITaxProfiles"/>, the register <see cref="IDocumentTypes"/>,
    /// <see cref="IContactUsage"/> over every document type, and the event <c>kernel.document.deleted</c> in the kernel's manifest.
    /// </summary>
    public static void AddDocuments(IServiceCollection services)
    {
        services.DescribeKernel(kernel => kernel
            .Event<DocumentDeletedEvent>(DocumentEvents.Deleted, DocumentEvents.Version, "events.Event.DocumentDeleted")
            .RecordTabs<DocumentAttachmentsTab>()
            .Setting(new SettingDefinition(DocumentEditor.PriceRuleSetting, "doc.Setting.PriceRule", SettingType.Select)
            {
                HintKey = "doc.Setting.PriceRule.Hint",
                Default = DocumentEditor.PriceRuleSpecific,
                Options =
                [
                    new SettingOption(DocumentEditor.PriceRuleSpecific, "doc.Setting.PriceRule.Specific"),
                    new SettingOption(DocumentEditor.PriceRuleLowest, "doc.Setting.PriceRule.Lowest"),
                ],
                Group = "doc.Setting.Group",
                Scope = SettingScope.Company,
            }));
        services.AddSettingsEntry(new SettingsEntry(
            "paymentTerms", "doc.Settings.PaymentTerms", "doc.Settings.PaymentTerms.Text", "currency", "/Settings/PaymentTerms", KernelRights.CompanyManage, SettingsGroup.Company, 40));
        services.TryAddSingleton<IDocumentTypes>(sp => new DocumentTypes(sp.GetRequiredService<IModules>()));
        services.TryAddScoped<ITaxProfiles>(sp => new CompanyTaxProfiles(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<IModules>(), sp));
        services.TryAddScoped<IDocuments>(sp => new DocumentService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<Data.KernelDbContext>(),
            sp.GetRequiredService<IDocumentTypes>(),
            sp.GetRequiredService<ITaxProfiles>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<INumbers>(),
            sp.GetRequiredService<ILineExtensions>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IAuditLog>(),
            sp));
        services.TryAddScoped<Archive.IDocumentArchive>(sp => new Archive.DocumentArchive(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<Data.KernelDbContext>(),
            (DocumentService)sp.GetRequiredService<IDocuments>(),
            sp.GetRequiredService<IDocumentTypes>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<Contracts.People.IPeopleReader>(),
            sp.GetRequiredService<Audit.AuditFields>()));
        services.TryAddScoped<IDocumentOrigins>(sp => (DocumentService)sp.GetRequiredService<IDocuments>());
        services.TryAddScoped(sp => new SalesPrices(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<IContactReader>(),
            sp.GetRequiredService<IItemReader>(),
            sp.GetRequiredService<ITaxProfiles>(),
            sp.GetRequiredService<IKernelSettings>(),
            sp.GetRequiredService<IModules>(),
            sp));
        services.TryAddScoped<ISalesPrices>(sp => sp.GetRequiredService<SalesPrices>());
        services.TryAddScoped<IDocumentEditor>(sp => new DocumentEditor(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<IDocuments>(),
            sp.GetRequiredService<IDocumentOrigins>(),
            sp.GetRequiredService<IDocumentTypes>(),
            sp.GetRequiredService<IContactReader>(),
            sp.GetRequiredService<IItemReader>(),
            sp.GetRequiredService<IPaymentTerms>(),
            sp.GetRequiredService<ITaxProfiles>(),
            sp.GetRequiredService<IKernelSettings>(),
            sp.GetRequiredService<ILineExtensions>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<ICompanyClock>(),
            sp.GetRequiredService<Contracts.Purchasing.IPurchaseReader>(),
            sp.GetRequiredService<SalesPrices>(),
            sp));
        services.TryAddScoped<IPaymentTerms>(sp => new PaymentTermService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<Data.KernelDbContext>(), sp.GetRequiredService<ICompanyReader>()));
        services.TryAddScoped(sp => new DocumentAttachmentsTab(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<Data.KernelDbContext>(), sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<Files.IAttachments>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IContactUsage, DocumentContactUsage>(sp => new DocumentContactUsage(sp.GetRequiredService<Data.KernelDbContext>())));

        // W-04: the invoices of others; one for the whole application, it counts how many files are read at once. The host says how a PDF is
        // read in a process of its own (InvoiceReaderProgram)
        services.TryAddSingleton<Reading.IInvoiceFileReader>(sp => new Reading.InvoiceFileReader(sp.GetRequiredService<ILogger<Reading.InvoiceFileReader>>(), sp.GetService<Reading.InvoiceReaderProgram>()));

        // V-07: the paper (PDF, page images, stationery, the PDF stored at the issue)
        Output.DocumentOutputServices.AddDocumentOutput(services);

        // V-11: sending by mail and sharing by link
        Dispatch.DispatchServices.AddDocumentDispatch(services);
    }
}

/// <summary>
/// <see cref="IContactUsage"/> of the document core: the date of the newest document of a contact that was issued, also when it was cancelled later,
/// of any type. One given up as a draft (V-06) is cancelled too, but was never issued: it keeps no contact.
/// </summary>
internal sealed class DocumentContactUsage(Data.KernelDbContext db) : IContactUsage
{
    public async Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default) =>
        await db.Set<Document>().AsNoTracking()
            .Where(d => d.ContactAppId == contactAppId && d.IssuedAt != null)
            .MaxAsync(d => (DateOnly?)d.DocumentDate, ct);
}
