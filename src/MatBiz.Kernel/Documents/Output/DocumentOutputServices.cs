using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>The registration of the paper of the documents (V-07).</summary>
internal static class DocumentOutputServices
{
    /// <summary>
    /// The licence of the drawer, <see cref="StationeryService"/>, <see cref="IDocumentOutput"/>, the builder of the print model, <see cref="ILetterOutput"/> for the letters of the modules (V-10), the step of the issue
    /// that stores the PDF (in the kernel's manifest, so it runs for every document type), before it the step that stores the XML of an e-invoice
    /// (V-08) with the setting <c>doc.einvoice.defaultFormat</c>, and the step of the section <c>templates</c> of an industry.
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
            sp,
            sp.GetRequiredService<ITaxProfiles>(),
            sp.GetRequiredService<IDocumentTypes>()));
        services.TryAddScoped(sp => new DocumentOutput(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IDocuments>(), sp.GetRequiredService<IDocumentOrigins>(), sp.GetRequiredService<IDocumentTypes>(),
            sp.GetRequiredService<PrintDocumentBuilder>(), sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped<IDocumentOutput>(sp => sp.GetRequiredService<DocumentOutput>());
        services.TryAddScoped<ILetterOutput>(sp => new LetterOutput(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<StationeryService>(), sp.GetRequiredService<ITaxProfiles>()));
        services.TryAddScoped(sp => new PdfIssueStep(sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PrintDocumentBuilder>()));
        services.TryAddScoped(sp => new EInvoiceDataBuilder(sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ITaxProfiles>(), sp.GetRequiredService<ILineExtensions>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<IDocumentTypes>()));
        services.TryAddScoped(sp => new EInvoiceIssueStep(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<EInvoiceDataBuilder>()));

        // the XML first (V-08): the PDF of a ZUGFeRD e-invoice carries it
        services.DescribeKernel(kernel => kernel.DocumentIssueStep<EInvoiceIssueStep>().DocumentIssueStep<PdfIssueStep>());
        services.AddKernelSetting(new SettingDefinition(EInvoiceFormats.DefaultFormatSetting, "settings.Kernel.EInvoiceFormat", SettingType.Select)
        {
            HintKey = "settings.Kernel.EInvoiceFormat.Hint",
            Default = nameof(EInvoiceFormat.Zugferd),
            Options = [.. Enum.GetNames<EInvoiceFormat>().Select(n => new SettingOption(n, "settings.Kernel.EInvoiceFormat." + n))],
            Group = "settings.Kernel.Group.Documents",
            Scope = SettingScope.Company,
        });
        services.AddEditionStep<StationeryEditionStep>();
    }
}
