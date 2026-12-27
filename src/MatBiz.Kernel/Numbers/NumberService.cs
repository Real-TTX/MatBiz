using System.Data;
using System.Data.Common;
using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Kernel.Numbers;

/// <summary>
/// <see cref="INumbers"/> (port of MatBill's <c>NumberService</c>, replacing the four copies of <c>NextNumberAsync</c> of generation 2):
/// the counter of a range lives in <c>kernel.NumberSequence</c> per company and period and moves with one
/// <c>INSERT … ON CONFLICT … DO UPDATE … RETURNING</c> in the caller's transaction, which keeps the row locked until it ends. The pattern is the
/// company's own (<see cref="NumberRange"/>) or the range's default. <see cref="NumberRangeService"/> uses the rest of it.
/// </summary>
internal sealed class NumberService : INumbers
{
    /// <summary>How many numbers in use a range skips at most.</summary>
    public const int MaxSkip = 1000;

    /// <summary>How far a range goes back at most (every number in between is checked).</summary>
    public const int MaxBack = 5000;

    private readonly IBizHost _host;
    private readonly KernelDbContext _kernel;
    private readonly IModules _modules;
    private readonly IEnumerable<INumberUsage> _usages;

    public NumberService(IBizHost host, KernelDbContext kernel, IModules modules, IEnumerable<INumberUsage> usages)
    {
        _host = host;
        _kernel = kernel;
        _modules = modules;
        _usages = usages;
    }

    public async Task<string> NextAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default) => (await TakeAsync(db, range, date, ct)).Number;

    public async Task<TakenNumber> TakeAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("A number is taken only in an open transaction of the caller's context: without one a failed save would not give it back.");
        var company = RequireCompany();
        if (db.CurrentCompanyId != company)
        {
            throw new InvalidOperationException("The context works in another company than the one who takes the number.");
        }

        var pattern = await PatternAsync(Require(range, company), ct);
        var period = NumberPattern.PeriodKey(pattern, date);
        var usage = UsageOf(range);
        for (var tries = 0; ; tries++)
        {
            var counter = await CountUpAsync(db, transaction.GetDbTransaction(), company, range, period, ct);
            var number = NumberPattern.Format(pattern, date, counter);
            if (usage is null || !await usage.AnyInUseAsync([number], ct))
            {
                return new TakenNumber(number, counter, period);
            }

            if (tries >= MaxSkip)
            {
                // the transaction of the caller fails and gives every counter back
                throw new BizException("numbers_in_use", "numbers.Error.AllInUse", range, MaxSkip);
            }
        }
    }

    public async Task<string> PeekAsync(string range, DateOnly date, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        var company = RequireCompany();
        var pattern = await PatternAsync(Require(range, company), ct);
        return await FirstFreeAsync(range, pattern, date, await NextCounterAsync(range, pattern, date, ct), ct);
    }

    // ------------------------------------------------------------------------------------------------------------- for NumberRangeService

    /// <summary>The ranges that are on in <paramref name="companyId"/>: the kernel's, then those of the modules that are on.</summary>
    internal IReadOnlyList<NumberRangeDefinition> Definitions(long companyId) => _modules.Contributions<NumberRangeDefinition>(companyId);

    /// <summary>The range <paramref name="range"/> when it is on in <paramref name="companyId"/>; null otherwise.</summary>
    internal NumberRangeDefinition? Find(string range, long companyId) =>
        Definitions(companyId).FirstOrDefault(d => string.Equals(d.Key, range, StringComparison.Ordinal));

    /// <summary>The pattern the actor's company counts <paramref name="definition"/> with: its own, else the default.</summary>
    internal async Task<string> PatternAsync(NumberRangeDefinition definition, CancellationToken ct) =>
        await _kernel.Set<NumberRange>().AsNoTracking()
            .Where(r => r.RangeKey == definition.Key)
            .Select(r => r.Pattern)
            .FirstOrDefaultAsync(ct)
        ?? definition.DefaultPattern;

    /// <summary>The counter the next number of the period of <paramref name="date"/> gets (1 while the period has none yet).</summary>
    internal async Task<long> NextCounterAsync(string range, string pattern, DateOnly date, CancellationToken ct)
    {
        var company = RequireCompany();
        var period = NumberPattern.PeriodKey(pattern, date);
        var last = await _kernel.Set<NumberSequence>().AsNoTracking()
            .Where(s => s.CompanyId == company && s.RangeKey == range && s.Period == period)
            .Select(s => (long?)s.LastValue)
            .FirstOrDefaultAsync(ct);
        return (last ?? 0) + 1;
    }

    /// <summary>The number of <paramref name="counter"/>, or of the first counter after it whose number is on no record (what <see cref="NextAsync"/> gives).</summary>
    internal async Task<string> FirstFreeAsync(string range, string pattern, DateOnly date, long counter, CancellationToken ct)
    {
        var number = NumberPattern.Format(pattern, date, counter);
        if (UsageOf(range) is not { } usage)
        {
            return number;
        }

        for (var tries = 0; tries < MaxSkip && await usage.AnyInUseAsync([number], ct); tries++)
        {
            number = NumberPattern.Format(pattern, date, ++counter);
        }

        return number;
    }

    /// <summary>
    /// Lets <paramref name="range"/> go on at <paramref name="next"/> in the period of <paramref name="date"/> with <paramref name="pattern"/>:
    /// forward always, back only over numbers no record carries (at most <see cref="MaxBack"/>), never back without <see cref="INumberUsage"/>.
    /// Locks the counter first, so nobody takes a number in between; in the kernel's open transaction, else in one of its own. Once a document of the range
    /// was issued in the period, a jump forward leaves a gap for good, which holds back the closing of its month (S-03): it needs <paramref name="skipTo"/>.
    /// </summary>
    /// <exception cref="BizException">At the field <c>Next</c>: <c>invalid</c>, <c>numbers_back</c>, <c>numbers_gap</c>.</exception>
    internal async Task SetNextAsync(string range, string pattern, DateOnly date, long next, long? skipTo, CancellationToken ct)
    {
        if (next < 1)
        {
            throw new BizException("invalid", "numbers.Error.NextTooSmall") { Field = NextField };
        }

        var company = RequireCompany();
        var period = NumberPattern.PeriodKey(pattern, date);
        var own = _kernel.Database.CurrentTransaction is null ? await _kernel.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var transaction = _kernel.Database.CurrentTransaction!.GetDbTransaction();

            // insert the counter at 0 or keep it, and lock it for the rest of the transaction
            var current = await UpsertAsync(_kernel, transaction, company, range, period, "s.\"LastValue\"", 0L, ct) + 1;
            if (next < current)
            {
                await CheckBackAsync(range, pattern, date, next, current, ct);
            }
            else if (next > current && next != skipTo
                && await _kernel.Set<Document>().AnyAsync(d => d.IssuedAt != null && d.NumberRange == range && (d.NumberPeriod == period || d.NumberPeriod == null), ct))
            {
                throw new BizException("numbers_gap", next - current == 1 ? "numbers.Error.Gap.One" : "numbers.Error.Gap", NumberPattern.Format(pattern, date, current), NumberPattern.Format(pattern, date, next - 1))
                {
                    Field = NextField,
                };
            }

            if (next != current)
            {
                await UpsertAsync(_kernel, transaction, company, range, period, "@v", next - 1, ct);
            }

            if (own is not null)
            {
                await own.CommitAsync(ct);
            }
        }
        finally
        {
            if (own is not null)
            {
                await own.DisposeAsync();
            }
        }
    }

    /// <summary>The name of the field of "go on at".</summary>
    internal const string NextField = "Next";

    /// <summary>The company of the actor; <c>no_company</c> without one.</summary>
    internal long RequireCompany() => _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private NumberRangeDefinition Require(string range, long company) =>
        Find(range, company) ?? throw new BizException("not_found", "numbers.Error.Unknown", range);

    private INumberUsage? UsageOf(string range) => _usages.FirstOrDefault(u => string.Equals(u.Range, range, StringComparison.Ordinal));

    private async Task CheckBackAsync(string range, string pattern, DateOnly date, long next, long current, CancellationToken ct)
    {
        if (UsageOf(range) is not { } usage)
        {
            throw new BizException("numbers_back", "numbers.Error.BackUnknown") { Field = NextField };
        }

        if (current - next > MaxBack)
        {
            throw new BizException("numbers_back", "numbers.Error.BackTooFar", MaxBack) { Field = NextField };
        }

        var between = Enumerable.Range(0, (int)(current - next)).Select(k => NumberPattern.Format(pattern, date, next + k)).ToList();
        if (await usage.AnyInUseAsync(between, ct))
        {
            throw new BizException("numbers_back", "numbers.Error.BackInUse") { Field = NextField };
        }
    }

    /// <summary>Counts the range up by one in the caller's transaction and returns the new counter.</summary>
    private Task<long> CountUpAsync(BizDbContext db, DbTransaction transaction, long company, string range, string period, CancellationToken ct) =>
        UpsertAsync(db, transaction, company, range, period, "s.\"LastValue\" + 1", 1L, ct);

    /// <summary>
    /// The one statement on <c>kernel.NumberSequence</c>: inserts the row of company, range and period with <paramref name="insertValue"/> or
    /// sets <c>LastValue</c> to <paramref name="update"/> (an expression; <c>@v</c> is <paramref name="insertValue"/>), and returns it. The row stays
    /// locked until the transaction ends; a second caller waits there.
    /// </summary>
    private async Task<long> UpsertAsync(BizDbContext db, DbTransaction transaction, long company, string range, string period, string update, long insertValue, CancellationToken ct)
    {
        var table = Quote(db.SchemaPrefix + BizDbContext.KernelSchema) + ".\"NumberSequence\"";
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                $"INSERT INTO {table} AS s (\"CompanyId\", \"RangeKey\", \"Period\", \"LastValue\", \"UpdateDate\") VALUES (@c, @r, @p, @v, @d) " +
                $"ON CONFLICT (\"CompanyId\", \"RangeKey\", \"Period\") DO UPDATE SET \"LastValue\" = {update}, \"UpdateDate\" = @d " +
                "RETURNING \"LastValue\"";
            Add(command, "c", company, DbType.Int64);
            Add(command, "r", range, DbType.String);
            Add(command, "p", period, DbType.String);
            Add(command, "v", insertValue, DbType.Int64);
            Add(command, "d", _host.Clock.GetUtcNow().UtcDateTime, null);
            return Convert.ToInt64(await command.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static void Add(DbCommand command, string name, object value, DbType? type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        if (type is { } dbType)
        {
            // a UTC DateTime is left to Npgsql: it writes it as timestamp with time zone
            parameter.DbType = dbType;
        }

        command.Parameters.Add(parameter);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
