using System.Data;
using System.Data.Common;
using System.Globalization;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Stock.Data;

/// <summary>The row of an item in <c>StockSetting</c>, held by the running transaction.</summary>
internal sealed record ItemRow(long Id, Guid AppId, decimal? ReorderLevel, decimal? AverageCost, bool IsLow);

/// <summary>
/// The statements the change tracker cannot do (W-01): the atomic booking, the locks and the key that makes a booking happen once. Every one needs
/// the running transaction, raises <see cref="BizEntity.Revision"/> of what it changes and writes the change log. They are taken in this order,
/// always: first what a booking stands for (order, stocktake, key), then locations by id, then items by their id, then the levels of an
/// item. Whoever keeps to it never waits for someone who waits for them.
/// </summary>
internal sealed class StockSql(StockDbContext db, IBizHost host)
{
    /// <summary>Lets the running transaction alone work on the reservations and the issue of an order.</summary>
    public async Task LockOrderAsync(Guid order, CancellationToken ct)
    {
        await using var command = Command("SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))");
        Add(command, "k", $"{db.DatabaseSchema}.order:{Company.ToString(CultureInfo.InvariantCulture)}:{order:N}", DbType.String);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Claims the key of a booking: true for the first, false for every other one. A second worker with the same key waits here until the first is
    /// done, and claims it when the first gave up.
    /// </summary>
    public async Task<bool> ClaimAsync(Guid key, CancellationToken ct)
    {
        await using var command = Command(
            $"INSERT INTO {Table(nameof(StockBooking))} (\"AppId\", \"Revision\", \"CreateDate\", \"CreateUserId\", \"UpdateDate\", \"UpdateUserId\", \"CompanyId\", \"Key\") "
            + "VALUES (@a, 1, @d, @u, @d, @u, @c, @k) ON CONFLICT (\"CompanyId\", \"Key\") DO NOTHING RETURNING \"Id\"");
        Stamp(command);
        Add(command, "k", key, DbType.Guid);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    /// <summary>
    /// Holds locations against being taken out of use while something is booked there (other bookings go on).
    /// </summary>
    /// <returns>The ids of those that can be booked at.</returns>
    public async Task<IReadOnlySet<long>> ShareLocationsAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        await using var command = Command(
            $"SELECT \"Id\", \"IsActive\" FROM {Table(nameof(Location))} WHERE \"CompanyId\" = @c AND \"Id\" = ANY(@i) AND \"UpdateState\" <> 0 ORDER BY \"Id\" FOR SHARE");
        Add(command, "c", Company, DbType.Int64);
        Add(command, "i", ids.Distinct().ToArray(), null);
        var active = new HashSet<long>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (reader.GetBoolean(1))
            {
                active.Add(reader.GetInt64(0));
            }
        }

        return active;
    }

    /// <summary>Holds every location of the company against bookings: whoever changes one of them waits for those that run and lets no new one begin.</summary>
    public async Task HoldLocationsAsync(CancellationToken ct)
    {
        await using var command = Command($"SELECT \"Id\" FROM {Table(nameof(Location))} WHERE \"CompanyId\" = @c ORDER BY \"Id\" FOR NO KEY UPDATE");
        Add(command, "c", Company, DbType.Int64);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Holds an item against every other change of its stock, its reservations and its levels until the transaction ends, and reads its row; an
    /// item without one gets it. Several items: in the order of their ids.
    /// </summary>
    public async Task<ItemRow> LockItemAsync(Guid item, CancellationToken ct)
    {
        if (await HeldAsync(item, ct) is { } known)
        {
            return known;
        }

        Guid? created = null;
        await using (var insert = Command(
            $"INSERT INTO {Table(nameof(StockSetting))} (\"AppId\", \"Revision\", \"CreateDate\", \"CreateUserId\", \"UpdateDate\", \"UpdateUserId\", \"CompanyId\", \"UpdateState\", "
            + "\"ItemId\", \"IsLow\", \"ReorderRevision\") VALUES (@a, 1, @d, @u, @d, @u, @c, @s, @i, false, 0) ON CONFLICT (\"CompanyId\", \"ItemId\") DO NOTHING RETURNING \"AppId\""))
        {
            Stamp(insert);
            Add(insert, "s", (short)UpdateState.Created, DbType.Int16);
            Add(insert, "i", item, DbType.Guid);
            created = await insert.ExecuteScalarAsync(ct) as Guid?;
        }

        if (created is { } id)
        {
            await db.LogChangeAsync<StockSetting>(id, 1, ChangeKind.Created, ct);
        }

        // null here: another transaction made the row a moment ago; the insert waited for it, and now it can be read
        return await HeldAsync(item, ct) ?? throw new InvalidOperationException($"The stock of the item {item} has no row.");
    }

    /// <summary>
    /// Adds <paramref name="quantity"/> (0 for a reservation that changed) to the stock of an item at a location in one statement: two at once
    /// lose nothing. The row is made when it is missing.
    /// </summary>
    /// <returns>What is there now.</returns>
    public async Task<decimal> AddAsync(Guid item, long location, decimal quantity, CancellationToken ct)
    {
        Guid app;
        long revision;
        decimal balance;
        await using (var command = Command(
            $"INSERT INTO {Table(nameof(StockLevel))} AS s (\"AppId\", \"Revision\", \"CreateDate\", \"CreateUserId\", \"UpdateDate\", \"UpdateUserId\", \"CompanyId\", \"UpdateState\", "
            + "\"ItemId\", \"LocationId\", \"Quantity\") VALUES (@a, 1, @d, @u, @d, @u, @c, @s, @i, @l, @q) "
            + "ON CONFLICT (\"CompanyId\", \"ItemId\", \"LocationId\") DO UPDATE SET \"Quantity\" = s.\"Quantity\" + EXCLUDED.\"Quantity\", \"Revision\" = s.\"Revision\" + 1, "
            + "\"UpdateDate\" = EXCLUDED.\"UpdateDate\", \"UpdateUserId\" = EXCLUDED.\"UpdateUserId\", \"UpdateState\" = @t RETURNING \"AppId\", \"Revision\", \"Quantity\""))
        {
            Stamp(command);
            Add(command, "s", (short)UpdateState.Created, DbType.Int16);
            Add(command, "t", (short)UpdateState.Updated, DbType.Int16);
            Add(command, "i", item, DbType.Guid);
            Add(command, "l", location, DbType.Int64);
            Add(command, "q", quantity, DbType.Decimal);
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            (app, revision, balance) = (reader.GetGuid(0), reader.GetInt64(1), reader.GetDecimal(2));
        }

        await db.LogChangeAsync<StockLevel>(app, revision, revision == 1 ? ChangeKind.Created : ChangeKind.Updated, ct);
        return balance;
    }

    /// <summary>Writes the moving average and whether the item is low into its row (held by <see cref="LockItemAsync"/>).</summary>
    public async Task SetItemAsync(ItemRow row, decimal? average, bool low, CancellationToken ct)
    {
        long revision;
        await using (var command = Command(
            $"UPDATE {Table(nameof(StockSetting))} SET \"AverageCost\" = @v, \"IsLow\" = @w, \"Revision\" = \"Revision\" + 1, \"UpdateDate\" = @d, \"UpdateUserId\" = @u, \"UpdateState\" = @t "
            + "WHERE \"Id\" = @i AND \"CompanyId\" = @c RETURNING \"Revision\""))
        {
            Stamp(command, id: false);
            Add(command, "v", average, DbType.Decimal);
            Add(command, "w", low, DbType.Boolean);
            Add(command, "t", (short)UpdateState.Updated, DbType.Int16);
            Add(command, "i", row.Id, DbType.Int64);
            revision = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        await db.LogChangeAsync<StockSetting>(row.AppId, revision, ChangeKind.Updated, ct);
    }

    private async Task<ItemRow?> HeldAsync(Guid item, CancellationToken ct)
    {
        await using var command = Command(
            $"SELECT \"Id\", \"AppId\", \"ReorderLevel\", \"AverageCost\", \"IsLow\" FROM {Table(nameof(StockSetting))} WHERE \"CompanyId\" = @c AND \"ItemId\" = @i FOR NO KEY UPDATE");
        Add(command, "c", Company, DbType.Int64);
        Add(command, "i", item, DbType.Guid);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new ItemRow(
                reader.GetInt64(0),
                reader.GetGuid(1),
                await reader.IsDBNullAsync(2, ct) ? null : reader.GetDecimal(2),
                await reader.IsDBNullAsync(3, ct) ? null : reader.GetDecimal(3),
                reader.GetBoolean(4))
            : null;
    }

    private long Company => host.Actor.CompanyId ?? throw new InvalidOperationException("The stock belongs to a company.");

    private string Table(string name) => $"\"{db.DatabaseSchema.Replace("\"", "\"\"", StringComparison.Ordinal)}\".\"{name}\"";

    private DbCommand Command(string text)
    {
        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException("A booking needs a transaction.");
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = text;
        return command;
    }

    /// <summary>The columns every row has: a new id (<c>@a</c>), the company, now and who.</summary>
    private void Stamp(DbCommand command, bool id = true)
    {
        if (id)
        {
            Add(command, "a", Guid.CreateVersion7(), DbType.Guid);
        }

        Add(command, "c", Company, DbType.Int64);
        Add(command, "d", host.Clock.GetUtcNow().UtcDateTime, null);
        Add(command, "u", host.Actor.PersonId, DbType.Int64);
    }

    private static void Add(DbCommand command, string name, object? value, DbType? type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        if (type is { } known)
        {
            // a UTC DateTime and an array are left to Npgsql
            parameter.DbType = known;
        }

        command.Parameters.Add(parameter);
    }
}
