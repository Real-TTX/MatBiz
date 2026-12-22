using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
            .Event<DocumentDeletedEvent>(DocumentEvents.Deleted, DocumentEvents.Version, "events.Event.DocumentDeleted"));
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
        services.TryAddScoped<IPaymentTerms>(sp => new PaymentTermService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<Data.KernelDbContext>(), sp.GetRequiredService<ICompanyReader>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IContactUsage, DocumentContactUsage>(sp => new DocumentContactUsage(sp.GetRequiredService<Data.KernelDbContext>())));

        // V-07: the paper (PDF, page images, stationery, the PDF stored at the issue)
        Output.DocumentOutputServices.AddDocumentOutput(services);
    }
}

/// <summary><see cref="IContactUsage"/> of the document core: the date of the newest issued or cancelled document of a contact, of any type.</summary>
internal sealed class DocumentContactUsage(Data.KernelDbContext db) : IContactUsage
{
    public async Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default) =>
        await db.Set<Document>().AsNoTracking()
            .Where(d => d.ContactAppId == contactAppId && d.Phase != DocumentPhase.Draft)
            .MaxAsync(d => (DateOnly?)d.DocumentDate, ct);
}
