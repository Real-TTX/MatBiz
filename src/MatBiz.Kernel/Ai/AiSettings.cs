using MatBiz.Contracts.Settings;

namespace MatBiz.Kernel.Ai;

/// <summary>
/// The connection with a language model as an administrator enters it (C-06): settings of the kernel for the installation, shown on the page
/// <c>/Settings/Connections/MatAi</c> alone (<see cref="SettingDefinition.IsState"/>: no other form, no client and no other save takes them, for only
/// <see cref="AiConnectionService"/> keeps a key from going to another server). The key is a secret: kept encrypted, never given back. Values of the environment go first.
/// </summary>
public static class AiSettings
{
    /// <summary>The address of the API.</summary>
    public const string Address = "ai.address";

    /// <summary>Its key (a secret).</summary>
    public const string Key = "ai.key";

    /// <summary>The model; empty for <see cref="AiRequest.DefaultModel"/>.</summary>
    public const string Model = "ai.model";

    /// <summary>The settings.</summary>
    public static IReadOnlyList<SettingDefinition> All { get; } =
    [
        new(Address, "connections.MatAi.Address", SettingType.Text) { Max = MaxAddress, Scope = SettingScope.Global, IsState = true },
        new(Key, "connections.MatAi.Key", SettingType.Secret) { Max = 500, Scope = SettingScope.Global, IsState = true },
        new(Model, "connections.MatAi.Model", SettingType.Text) { Max = 100, Scope = SettingScope.Global, IsState = true },
    ];

    /// <summary>The longest address.</summary>
    public const int MaxAddress = 200;

    /// <summary>
    /// An address MatBiz sends a key to, without a slash at its end: absolute with http or https, no user or password in it, no query, no fragment. Null for
    /// anything else.
    /// </summary>
    public static string? AddressOf(string? typed)
    {
        var text = typed?.Trim();
        return !string.IsNullOrEmpty(text)
            && text.Length <= MaxAddress
            && !text.Contains('@', StringComparison.Ordinal)
            && !text.Contains('\\', StringComparison.Ordinal)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri is { UserInfo: "", Query: "", Fragment: "", Host.Length: > 0 }
                ? uri.AbsoluteUri.TrimEnd('/')
                : null;
    }
}
