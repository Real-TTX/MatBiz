using System.Globalization;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Files;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// The kernel's own settings (id <c>kernel</c>, the page "General" <c>/Settings/General</c>), read through <see cref="IKernelSettings"/>. Another
/// package of the kernel adds its own with <see cref="AddKernelSetting"/> instead of changing this file. The time zone is no setting: it belongs
/// to the master data of the company (<c>/Company</c>, <see cref="Companies.ICompanyClock"/>).
/// </summary>
public static class KernelSettings
{
    /// <summary>The address MatBiz is reached under from outside (links in mails, the platform); <see cref="PublicUrlVariable"/> wins.</summary>
    public const string PublicUrl = "publicUrl";

    /// <summary>
    /// <see cref="PublicUrl"/> without a slash at its end, for a link in a mail or on a page: only ever this address, never the one of a request. Null when there is
    /// none (or none a browser can open).
    /// </summary>
    public static string? PublicUrlOf(ISettingValues settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var value = settings.Get(PublicUrl)?.Trim().TrimEnd('/');
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? value : null;
    }

    /// <summary>The variable of the container that wins over <see cref="PublicUrl"/> when it is set.</summary>
    public const string PublicUrlVariable = "MAT_PUBLIC_URL";

    /// <summary>The largest upload in MB (1 to 95), for the installation.</summary>
    public const string FilesMaxSizeMb = "files.maxSizeMb";

    /// <summary>The endings of files that may be uploaded, for the installation.</summary>
    public const string FilesExtensions = "files.extensions";

    /// <summary>The kernel's settings in their order.</summary>
    public static IReadOnlyList<SettingDefinition> Definitions { get; } =
    [
        new(PublicUrl, "settings.Kernel.PublicUrl", SettingType.Url)
        {
            HintKey = "settings.Kernel.PublicUrl.Hint",
            Max = 200,
            Group = "settings.Kernel.Group.Address",
            Scope = SettingScope.Global,
        },
        new(FilesMaxSizeMb, "settings.Kernel.FilesMaxSizeMb", SettingType.Number)
        {
            HintKey = "settings.Kernel.FilesMaxSizeMb.Hint",
            Default = KernelFileOptions.DefaultMaxSizeMb.ToString(CultureInfo.InvariantCulture),
            Min = KernelFileOptions.LeastMaxSizeMb,
            Max = KernelFileOptions.GreatestMaxSizeMb,
            Required = true,
            Group = "settings.Kernel.Group.Files",
            Scope = SettingScope.Global,
        },
        new(FilesExtensions, "settings.Kernel.FilesExtensions", SettingType.Textarea)
        {
            HintKey = "settings.Kernel.FilesExtensions.Hint",
            Default = FileTypes.DefaultExtensions,
            Max = 2000,
            Group = "settings.Kernel.Group.Files",
            Scope = SettingScope.Global,
        },
    ];

    /// <summary>Whether the page "General" draws <paramref name="setting"/>: the settings of the mail (<c>mail.*</c>, K-20) have a page of their own.</summary>
    public static bool IsGeneral(SettingDefinition setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return !setting.Key.StartsWith(MailSettings.Prefix, StringComparison.Ordinal);
    }

    /// <summary>A setting of the kernel (id <c>kernel</c>): it appears on the page "General" and is read through <see cref="IKernelSettings"/>.</summary>
    public static IServiceCollection AddKernelSetting(this IServiceCollection services, SettingDefinition setting)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(setting);
        return services.DescribeKernel(b => b.Setting(setting));
    }
}
