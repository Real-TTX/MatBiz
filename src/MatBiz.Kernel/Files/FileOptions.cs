using MatBiz.Domain.Files;
using MatBiz.Kernel.Settings;

namespace MatBiz.Kernel.Files;

/// <summary>
/// The limits of uploads: the settings of the kernel <c>files.maxSizeMb</c> and <c>files.extensions</c> (<see cref="KernelSettings"/>), read per
/// request through <see cref="IKernelSettings"/> (<see cref="From"/>); a test may register an instance of its own.
/// </summary>
public sealed class FileOptions
{
    /// <summary>The size limit when nobody says otherwise, in MB.</summary>
    public const int DefaultMaxSizeMb = 20;

    /// <summary>The smallest limit that can be set, in MB.</summary>
    public const int LeastMaxSizeMb = 1;

    /// <summary>The largest limit that can be set, in MB: the limit of the web server for a request lies just above it.</summary>
    public const int GreatestMaxSizeMb = 95;

    /// <summary>The limit of a request that carries an upload: the greatest file and room for the rest of the form.</summary>
    public const long RequestLimitBytes = (GreatestMaxSizeMb + 5) * 1024L * 1024L;

    /// <summary>The limit in MB (clamped to 1 … 95 where it is used).</summary>
    public int MaxSizeMb { get; init; } = DefaultMaxSizeMb;

    /// <summary>The endings that are allowed (lower case, without dot); <see cref="FileTypes.Forbidden"/> ones never count.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = Parse(FileTypes.DefaultExtensions);

    /// <summary>The limit in bytes.</summary>
    public long MaxBytes => MaxSizeMbClamped * 1024L * 1024L;

    /// <summary>The limit in MB as it holds.</summary>
    public int MaxSizeMbClamped => Math.Clamp(MaxSizeMb, LeastMaxSizeMb, GreatestMaxSizeMb);

    /// <summary>The endings that hold: <see cref="Extensions"/> without forbidden ones and without doubles.</summary>
    public IReadOnlyList<string> Allowed => Parse(string.Join(',', Extensions));

    /// <summary>The value of the <c>accept</c> attribute of a file field: <c>.pdf,.docx,…</c>.</summary>
    public string Accept => string.Join(',', Allowed.Select(e => "." + e));

    /// <summary>The limits as the settings of the installation say (<see cref="KernelSettings.FilesMaxSizeMb"/>, <see cref="KernelSettings.FilesExtensions"/>).</summary>
    public static FileOptions From(IKernelSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new FileOptions
        {
            MaxSizeMb = settings.GetInt(KernelSettings.FilesMaxSizeMb, DefaultMaxSizeMb),
            Extensions = Parse(settings.Get(KernelSettings.FilesExtensions) ?? FileTypes.DefaultExtensions),
        };
    }

    /// <summary>A list of endings as a setting writes it (<c>"pdf, .DOCX, txt"</c>): lower case, without dots, forbidden ones and doubles left out.</summary>
    public static IReadOnlyList<string> Parse(string? value) =>
        [.. (value ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant())
            .Where(e => e.Length > 0 && !FileTypes.IsForbidden(e))
            .Distinct(StringComparer.Ordinal)];
}
