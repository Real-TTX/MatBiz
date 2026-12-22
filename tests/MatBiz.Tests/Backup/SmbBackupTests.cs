using System.Globalization;
using System.Security.Cryptography;
using MatBiz.Host.Backup;

namespace MatBiz.Tests.Backup;

/// <summary>
/// A test against a Samba server named by <c>MATBIZ_TEST_SMB</c> (<c>host;share=…;user=…;password=…</c>, optionally <c>;folder=…</c>); without the
/// variable it is skipped. Never a real NAS: a throwaway container (SMBLibrary speaks only to port 445).
/// </summary>
public sealed class SmbFactAttribute : FactAttribute
{
    public const string Variable = "MATBIZ_TEST_SMB";

    public SmbFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"{Variable} is not set: no Samba server to back up to.";
        }
    }

    /// <summary>The share of <see cref="Variable"/>, in a folder of its own for this run.</summary>
    public static SmbOptions Options(string? password = null)
    {
        var parts = Environment.GetEnvironmentVariable(Variable)!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var values = parts.Skip(1).Select(p => p.Split('=', 2)).ToDictionary(p => p[0].ToLowerInvariant(), p => p.Length > 1 ? p[1] : string.Empty, StringComparer.Ordinal);
        var folder = (values.GetValueOrDefault("folder") ?? string.Empty) + "/mbz-" + Guid.NewGuid().ToString("N")[..8];
        return new SmbOptions(parts[0], values.GetValueOrDefault("share") ?? string.Empty, folder.TrimStart('/'), values.GetValueOrDefault("domain"), values.GetValueOrDefault("user"), password ?? values.GetValueOrDefault("password"));
    }
}

/// <summary>The store on a share of a NAS (port of MatBill's <c>SmbBackupTests</c>).</summary>
public sealed class SmbBackupTests
{
    [SmbFact]
    public async Task A_backup_is_written_listed_read_and_deleted_on_the_share()
    {
        var store = new SmbBackupStore(new SmbShare(SmbFactAttribute.Options()));
        var check = await store.CheckAsync();
        Assert.True(check.Ok, check.Message);

        var name = BackupNames.Make("smb", new DateTime(2026, 6, 15, 8, 0, 0, DateTimeKind.Utc), encrypted: true);
        var bytes = RandomNumberGenerator.GetBytes((3 * 1024 * 1024) + 17);
        await store.WriteAsync(name, new MemoryStream(bytes));

        var listed = Assert.Single(await store.ListAsync());
        Assert.Equal(name, listed.Name);
        Assert.Equal(bytes.Length, listed.Size);

        await using (var read = await store.OpenReadAsync(name))
        {
            using var memory = new MemoryStream();
            await read.CopyToAsync(memory);
            Assert.Equal(bytes, memory.ToArray());
        }

        await store.DeleteAsync(name);
        Assert.Empty(await store.ListAsync());

        // a name that is no backup never reaches the share
        await Assert.ThrowsAsync<BackupStoreException>(() => store.WriteAsync("../escape.txt", new MemoryStream([1])));
    }

    [SmbFact]
    public async Task A_wrong_password_is_reported_in_words()
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        try
        {
            var check = await new SmbBackupStore(new SmbShare(SmbFactAttribute.Options("falsch-" + Guid.NewGuid().ToString("N")[..6]))).CheckAsync();
            Assert.False(check.Ok);
            Assert.Contains("Kennwort stimmt nicht", check.Message, StringComparison.Ordinal);

            var options = SmbFactAttribute.Options();
            var missing = await new SmbBackupStore(new SmbShare(options with { Share = "gibt-es-nicht" })).CheckAsync();
            Assert.False(missing.Ok);
            Assert.Contains("nicht gefunden", missing.Message, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }
}
