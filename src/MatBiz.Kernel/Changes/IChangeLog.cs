using MatBiz.Contracts.Changes;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Npgsql;

namespace MatBiz.Kernel.Changes;

/// <summary>Reads the change log of one company, the stream clients sync from (<c>GET changes</c>, K-16).</summary>
public interface IChangeLog
{
    /// <summary>The most changes there are on one page.</summary>
    const int MaxLimit = 2000;

    /// <summary>
    /// The changes of <paramref name="companyId"/> after the cursor <paramref name="since"/> (0: from the start), at most
    /// <paramref name="limit"/> (1 to <see cref="MaxLimit"/>). Only finished transactions are read, so a change that commits late is never
    /// skipped: it shows at most as much later as the longest open transaction lasts.
    /// </summary>
    Task<ChangePage> ReadAsync(long companyId, long since, int limit, CancellationToken ct = default);

    /// <summary>
    /// A short stamp of the line <paramref name="seq"/> of <paramref name="companyId"/>, by which a reader that kept it sees that the line is still the
    /// one it read; null when the line is not there. After a restore the numbers are given out again, for other changes.
    /// </summary>
    Task<string?> StampAsync(long companyId, long seq, CancellationToken ct = default);
}

/// <summary>
/// The reader of <c>kernel.ChangeLog</c>. <c>Seq</c> is given out when a line is inserted, but the line shows only when its transaction ends,
/// so a reader that only asked "<c>Seq</c> after my cursor" could miss a line for good. Every line therefore carries its transaction
/// (<c>Txid</c>), and the reader reads only lines of transactions older than the oldest one still running
/// (<c>pg_snapshot_xmin(pg_current_snapshot())</c>), in the order of the transactions: every line that can still appear has a larger
/// transaction than any line read so far. The cursor stays the <c>Seq</c> of the last line read; its transaction is looked up.
/// </summary>
internal sealed class ChangeLogReader(IBizHost host, BizDataOptions data) : IChangeLog
{
    public async Task<ChangePage> ReadAsync(long companyId, long since, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(since);
        var take = Math.Clamp(limit, 1, IChangeLog.MaxLimit);
        var table = Table;

        await using var connection = new NpgsqlConnection(host.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT "Seq", "RecordType", "AppId", "Revision", "Kind", "ChangedAt"
            FROM {table}
            WHERE "CompanyId" = @company
              AND ("Txid", "Seq") > (COALESCE((SELECT c."Txid" FROM {table} c WHERE c."Seq" = @since), '0'::xid8), @since)
              AND "Txid" < pg_snapshot_xmin(pg_current_snapshot())
            ORDER BY "Txid", "Seq"
            LIMIT @take
            """,
            connection);
        command.Parameters.AddWithValue("company", companyId);
        command.Parameters.AddWithValue("since", since);
        command.Parameters.AddWithValue("take", take + 1);

        var items = new List<ChangeDto>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                items.Add(new ChangeDto(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetGuid(2),
                    reader.GetInt64(3),
                    reader.GetString(4),
                    new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc))));
            }
        }

        var hasMore = items.Count > take;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new ChangePage(items, items.Count > 0 ? items[^1].Seq : since, hasMore);
    }

    public async Task<string?> StampAsync(long companyId, long seq, CancellationToken ct = default)
    {
        await using var connection = new NpgsqlConnection(host.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT left(md5(concat_ws('|', "Txid"::text, "RecordType", "AppId"::text, "Revision"::text, extract(epoch FROM "ChangedAt")::text)), 12)
            FROM {Table}
            WHERE "Seq" = @seq AND "CompanyId" = @company
            """,
            connection);
        command.Parameters.AddWithValue("seq", seq);
        command.Parameters.AddWithValue("company", companyId);
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private string Table => "\"" + (data.SchemaPrefix + BizDbContext.KernelSchema).Replace("\"", "\"\"", StringComparison.Ordinal) + "\".\"ChangeLog\"";
}
