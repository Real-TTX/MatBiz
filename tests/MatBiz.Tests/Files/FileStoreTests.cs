using System.Security.Cryptography;
using MatBiz.Domain.Files;
using MatBiz.Kernel.Files;
using Microsoft.Extensions.Time.Testing;

namespace MatBiz.Tests.Files;

/// <summary>The store in the data folder (port of <c>DocumentStoreTests</c> of generation 2).</summary>
public sealed class FileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mbz-files-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 15, 8, 0, 0, TimeSpan.Zero));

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
        var store = new LocalFileStore(_root, _clock);
        var bytes = "Hallo MatBiz"u8.ToArray();
        var stored = await store.SaveAsync(7, new MemoryStream(bytes), 1024);

        Assert.NotNull(stored);
        Assert.Matches("^local:7/2026/[0-9a-f]{32}$", stored.Key);
        Assert.Equal(bytes.Length, stored.Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), stored.Sha256);
        Assert.True(await store.ExistsAsync(stored.Key));
        await using (var read = await store.OpenAsync(stored.Key))
        {
            using var copy = new MemoryStream();
            await read!.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }

        // the file lies below the root, under the path of its key and nothing else
        var file = Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(_root, stored.Key["local:".Length..].Replace('/', Path.DirectorySeparatorChar)), file);

        await store.DeleteAsync(stored.Key);
        Assert.False(await store.ExistsAsync(stored.Key));
        Assert.Null(await store.OpenAsync(stored.Key));
    }

    [Fact]
    public async Task A_file_beyond_the_limit_leaves_nothing_behind()
    {
        var store = new LocalFileStore(_root, _clock);
        Assert.Null(await store.SaveAsync(1, new MemoryStream(new byte[2048]), 1024));
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_broken_upload_leaves_nothing_behind()
    {
        var store = new LocalFileStore(_root, _clock);
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(1, new BrokenStream(), 1024 * 1024));
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("local:1/2026/../../../x")]
    [InlineData("local:../../1/2026/0123456789abcdef0123456789abcdef")]
    [InlineData("local:1/2026/ABCDEF")]
    [InlineData("local:1/2026/0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("1/2026/0123456789abcdef0123456789abcdef")]
    [InlineData("smb:1/2026/0123456789abcdef0123456789abcdef")]
    [InlineData("")]
    public async Task A_key_that_is_not_one_of_the_store_is_refused(string key)
    {
        var store = new LocalFileStore(_root, _clock);
        await Assert.ThrowsAsync<ArgumentException>(() => store.OpenAsync(key));
        await Assert.ThrowsAsync<ArgumentException>(() => store.DeleteAsync(key));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ExistsAsync(key));
    }

    [Theory]
    [InlineData(@"C:\Users\x\Angebot 2026.pdf", "Angebot 2026.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("a<b>\"c.txt", "abc.txt")]
    [InlineData("a:b*c?d|e.txt", "abcde.txt")]
    [InlineData("", "datei")]
    public void File_names_lose_their_folders_and_bad_characters(string name, string expected) => Assert.Equal(expected, FileNames.Clean(name));

    [Fact]
    public async Task The_head_that_was_read_comes_first_then_the_rest()
    {
        var bytes = Enumerable.Range(0, 10_000).Select(i => (byte)i).ToArray();
        var rest = new MemoryStream(bytes);
        var head = new byte[FileTypes.HeadLength];
        var length = await rest.ReadAsync(head.AsMemory(0, 100));
        var store = new LocalFileStore(_root, _clock);

        var stored = await store.SaveAsync(3, new HeadStream(head, length, rest), 1024 * 1024);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), stored!.Sha256);
    }

    private sealed class BrokenStream : Stream
    {
        private int _reads;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            ++_reads > 2 ? throw new IOException("The connection broke.") : count;

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
