using System.Security.Cryptography;
using System.Text;
using MatUi.Razor;

namespace MatBiz.Host.Shell;

/// <summary>
/// MatUi's icon sprite (<see cref="UiAssets.Sprite"/>, a file of the package in the web root), read once: the layout carries it inline once per page so that
/// <c>&lt;use href="#mat-i-…"&gt;</c> finds its symbols. Pages draw icons only with <c>UiHtml.Icon("name")</c>.
/// </summary>
public sealed class Assets
{
    public Assets(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var file = environment.WebRootFileProvider.GetFileInfo(UiAssets.Sprite);
        if (!file.Exists)
        {
            throw new InvalidOperationException($"MatUi's sprite {UiAssets.Sprite} is missing in the web root (is the package MatUi referenced?).");
        }

        using var reader = new StreamReader(file.CreateReadStream(), Encoding.UTF8);
        Sprite = reader.ReadToEnd();
        Hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sprite)))[..10];
    }

    /// <summary>The whole sprite as markup (<c>&lt;svg&gt;</c> with one <c>&lt;symbol id="mat-i-…"&gt;</c> per icon).</summary>
    public string Sprite { get; }

    /// <summary>A short hash of the sprite: it changes with the version of MatUi (part of the service worker's version, K-23).</summary>
    public string Hash { get; }
}
