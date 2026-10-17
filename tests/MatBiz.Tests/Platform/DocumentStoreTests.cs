using System.Security.Cryptography;
using MatBiz.Modules.Documents.Services;

namespace MatBiz.Tests.Platform;

public sealed class DocumentStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mb-docs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_file_is_stored_under_a_made_up_key_with_its_hash()
    {
        var store = new DocumentStore(_root, TimeProvider.System);
        var bytes = "Hallo MatBiz"u8.ToArray();
        var stored = await store.SaveAsync(7, new MemoryStream(bytes), 1024, CancellationToken.None);

        Assert.NotNull(stored);
        Assert.Matches("^7/[0-9]{4}/[0-9a-f]{32}$", stored.Key);
        Assert.Equal(bytes.Length, stored.Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), stored.Sha256);
        await using var read = store.Open(stored.Key)!;
        using var copy = new MemoryStream();
        await read.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
    }

    [Fact]
    public async Task A_file_beyond_the_limit_leaves_nothing_behind()
    {
        var store = new DocumentStore(_root, TimeProvider.System);
        Assert.Null(await store.SaveAsync(1, new MemoryStream(new byte[2048]), 1024, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("1/2026/../../../x")]
    [InlineData("1/2026/ABCDEF")]
    [InlineData("")]
    public void A_key_that_is_not_one_of_the_store_is_refused(string key)
        => Assert.Throws<ArgumentException>(() => new DocumentStore(_root, TimeProvider.System).Open(key));

    [Theory]
    [InlineData(@"C:\Users\x\Angebot 2026.pdf", "Angebot 2026.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("a<b>\"c.txt", "abc.txt")]
    [InlineData("", "datei")]
    public void File_names_lose_their_folders_and_bad_characters(string name, string expected) => Assert.Equal(expected, DocumentService.CleanName(name));

    [Fact]
    public void Content_types_come_from_the_ending_not_from_the_browser()
    {
        Assert.Equal("application/pdf", DocumentService.ContentTypeOf("a.pdf"));
        Assert.Equal("application/octet-stream", DocumentService.ContentTypeOf("a.unbekannt"));
    }
}
