using System.Security.Cryptography;
using System.Text;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Platform;

/// <summary>
/// The copy of MatPlatform in the host (<c>src/MatBiz/MatPlatform</c>, written by MatDesign's <c>tools/matplatform-copy.js</c>) is never changed here: every
/// file has the SHA-256 that <c>matplatform.version</c> recorded when it was copied (of the text with LF line ends), and nothing is added or missing.
/// </summary>
public sealed class MatPlatformCopyTests
{
    private const string Version = "2.7.0";

    [Fact]
    public void The_copy_of_MatPlatform_is_untouched()
    {
        var folder = Path.Combine(SourceTree.Src, "MatBiz", "MatPlatform");
        var lines = File.ReadAllLines(Path.Combine(folder, "matplatform.version")).Where(l => l.Length > 0).ToList();
        Assert.StartsWith($"MatPlatform {Version} ", lines[0], StringComparison.Ordinal);
        Assert.Equal(Version, global::MatPlatform.MatPlatformInfo.Version);

        var recorded = lines.Skip(1)
            .Select(l => l.Split("  ", 2))
            .ToDictionary(p => p[1], p => p[0], StringComparer.Ordinal);
        var files = Directory.EnumerateFiles(folder, "*.cs").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(recorded.Keys.Order(StringComparer.Ordinal), files);

        Assert.All(files, file =>
        {
            var text = File.ReadAllText(Path.Combine(folder, file!)).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.StartsWith($"// MatPlatform {Version} ", text, StringComparison.Ordinal);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            Assert.True(recorded[file!] == hash, $"{file} was changed after the copy: copy MatPlatform again (tools/matplatform-copy.js), never edit it here");
        });
    }
}
