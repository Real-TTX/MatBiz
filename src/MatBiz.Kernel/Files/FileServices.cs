using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Files;

/// <summary>The registration of files and attachments (K-15).</summary>
public static class FileServices
{
    /// <summary>
    /// Registers <typeparamref name="T"/> as the owner of the attachments of one kind of record (<see cref="IAttachmentAccess"/>, scoped);
    /// the module that owns the kind calls it.
    /// </summary>
    public static IServiceCollection AddAttachmentAccess<T>(this IServiceCollection services)
        where T : class, IAttachmentAccess
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAttachmentAccess, T>());
        return services;
    }

    /// <summary>The store in the data folder (<c>{data}/files</c>), <see cref="FileOptions"/> from the settings, <see cref="IFiles"/> and <see cref="IAttachments"/>.</summary>
    internal static void AddFiles(IServiceCollection services)
    {
        // the limits per request from the settings of the installation (K-09); a test may register an instance of its own
        services.TryAddScoped(sp => FileOptions.From(sp.GetRequiredService<Settings.IKernelSettings>()));
        services.AddScoped<IFileStore>(sp =>
        {
            var host = sp.GetRequiredService<IBizHost>();
            return new LocalFileStore(Path.Combine(host.DataDirectory, LocalFileStore.FolderName), host.Clock);
        });
        services.TryAddScoped(sp => new FileService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetServices<IFileStore>(), sp.GetRequiredService<FileOptions>()));
        services.TryAddScoped<IFiles>(sp => sp.GetRequiredService<FileService>());
        services.TryAddScoped<IAttachments>(sp => new AttachmentService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<FileService>(), sp.GetServices<IAttachmentAccess>()));
    }
}
