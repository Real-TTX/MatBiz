using System.Globalization;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Files;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// The kernel's own settings (id <c>kernel</c>, the page "General" <c>/Settings/General</c>), read through <see cref="IKernelSettings"/>. Another
/// package of the kernel adds its own with <see cref="AddKernelSetting"/> instead of changing this file.
/// </summary>
public static class KernelSettings
{
    /// <summary>The IANA time zone "today" is computed in, per company.</summary>
    public const string TimeZone = "timeZone";

    /// <summary>The address MatBiz is reached under from outside (links in mails, the platform); <see cref="PublicUrlVariable"/> wins.</summary>
    public const string PublicUrl = "publicUrl";

    /// <summary>The variable of the container that wins over <see cref="PublicUrl"/> when it is set.</summary>
    public const string PublicUrlVariable = "MAT_PUBLIC_URL";

    /// <summary>The largest upload in MB (1 to 95), for the installation.</summary>
    public const string FilesMaxSizeMb = "files.maxSizeMb";

    /// <summary>The endings of files that may be uploaded, for the installation.</summary>
    public const string FilesExtensions = "files.extensions";

    /// <summary>The kernel's settings in their order.</summary>
    public static IReadOnlyList<SettingDefinition> Definitions { get; } =
    [
        new(TimeZone, "settings.Kernel.TimeZone", SettingType.Text)
        {
            HintKey = "settings.Kernel.TimeZone.Hint",
            Default = "Europe/Berlin",
            Max = 64,
            Pattern = "^[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+)*$",
            Group = "settings.Kernel.Group.Region",
            Scope = SettingScope.Company,
        },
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

    /// <summary>A setting of the kernel (id <c>kernel</c>): it appears on the page "General" and is read through <see cref="IKernelSettings"/>.</summary>
    public static IServiceCollection AddKernelSetting(this IServiceCollection services, SettingDefinition setting)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(setting);
        return services.DescribeKernel(b => b.Setting(setting));
    }
}
