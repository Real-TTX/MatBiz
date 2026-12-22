using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>The registration of the paper of the documents (V-07).</summary>
internal static class DocumentOutputServices
{
    /// <summary>
    /// The licence of the drawer, <see cref="StationeryService"/>, <see cref="IDocumentOutput"/>, the builder of the print model, the step of the issue
    /// that stores the PDF (in the kernel's manifest, so it runs for every document type) and the step of the section <c>templates</c> of an industry.
    /// </summary>
    public static void AddDocumentOutput(IServiceCollection services)
    {
        RenderingSetup.Configure();
        services.TryAddSingleton(new StationeryDefaults());
        services.TryAddScoped(sp => new StationeryService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<StationeryDefaults>()));
        services.TryAddScoped(sp => new PrintDocumentBuilder(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<KernelDbContext>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<StationeryService>(),
            sp.GetRequiredService<ILineExtensions>(),
            sp.GetRequiredService<IModules>(),
            sp));
        services.TryAddScoped<IDocumentOutput>(sp => new DocumentOutput(
            sp.GetRequiredService<IDocuments>(), sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<PrintDocumentBuilder>(), sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped(sp => new PdfIssueStep(sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PrintDocumentBuilder>()));
        services.DescribeKernel(kernel => kernel.DocumentIssueStep<PdfIssueStep>());
        services.AddEditionStep<StationeryEditionStep>();
    }
}
