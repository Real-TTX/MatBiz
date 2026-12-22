using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Transfer;

/// <summary>The registration of import and export (K-21).</summary>
internal static class TransferServices
{
    /// <summary>
    /// The rights <c>kernel.transfer.import</c> and <c>kernel.transfer.export</c>, the event <c>kernel.import.completed</c> and the job that removes old
    /// files in the kernel's manifest; the limits of the configuration; <see cref="ITransfers"/>; the entry "Import &amp; Export" of <c>/Settings</c>.
    /// </summary>
    internal static void AddTransfer(IServiceCollection services, IConfiguration configuration)
    {
        services.AddKernelRight(KernelRights.TransferImport, "transfer.Right.Import", RightLevel.Staff, "transfer.Right.Import.Hint");
        services.AddKernelRight(KernelRights.TransferExport, "transfer.Right.Export", RightLevel.Staff, "transfer.Right.Export.Hint");
        services.DescribeKernel(kernel => kernel
            .Event<ImportCompletedEvent>(TransferEvents.ImportCompleted, TransferEvents.Version, "transfer.Event.ImportCompleted")
            .Job<TransferCleanup>(TransferCleanup.Every));
        services.AddSettingsEntry(new SettingsEntry("transfer", "transfer.Entry", "transfer.Entry.Text", "upload", "/transfer", KernelRights.TransferImport, SettingsGroup.Data, 15));

        services.TryAddSingleton(TransferOptions.From(configuration));
        services.TryAddScoped(sp => new TransferCleanup(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped<ITransfers>(sp => new TransferService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<KernelDbContext>(),
            sp.GetRequiredService<IModules>(),
            sp,
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ListCatalog>(),
            sp.GetRequiredService<TransferOptions>(),
            sp.GetRequiredService<ILogger<TransferService>>()));
    }
}
