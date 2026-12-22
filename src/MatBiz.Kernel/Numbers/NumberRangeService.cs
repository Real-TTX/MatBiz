using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Numbers;

/// <summary>
/// The number ranges of the actor's company (<c>/Settings/Numbers</c>, <c>/api/apps/v1/numbers</c>): every range of the kernel and of the
/// modules that are on, with the pattern the company counts with and the number that comes next. Every member reads them; choosing a pattern,
/// going back to the default and letting a range go on elsewhere need <see cref="KernelRights.NumbersManage"/>. A pattern is checked with
/// <c>NumberPattern.Problem</c> of MatBill.Domain; its four problems have keys of their own (<see cref="ProblemKeys"/>).
/// </summary>
public sealed class NumberRangeService
{
    /// <summary>The name of the field of the pattern.</summary>
    public const string PatternField = "Pattern";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly NumberService _numbers;
    private readonly IModules _modules;

    // the context and the number service are internal, so the constructor is too: NumberServices registers a factory
    internal NumberRangeService(IBizHost host, KernelDbContext db, NumberService numbers, IModules modules)
    {
        _host = host;
        _db = db;
        _numbers = numbers;
        _modules = modules;
    }

    /// <summary>
    /// The keys of <c>NumberPattern.Problem</c> (<c>NumberPattern.Empty</c> …) and those of the catalogue that say the same (a key has to begin
    /// with the name of its file); the wording is the one of <c>NumberPattern.Texts</c>, which a test keeps equal.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ProblemKeys { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["NumberPattern.Empty"] = "numbers.pattern.empty",
        ["NumberPattern.Counter"] = "numbers.pattern.counter",
        ["NumberPattern.TooLong"] = "numbers.pattern.tooLong",
        ["NumberPattern.Unknown"] = "numbers.pattern.unknown",
    };

    /// <summary>What is wrong with <paramref name="pattern"/> as the key of a text of the catalogue; null when it can be used.</summary>
    public static string? ProblemOf(string? pattern) =>
        NumberPattern.Problem(pattern) is { } problem ? ProblemKeys.GetValueOrDefault(problem, "numbers.pattern.unknown") : null;

    /// <summary>Every range that is on in the actor's company: the kernel's first, then those of the modules in their order.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<IReadOnlyList<NumberRangeDto>> ListAsync(CancellationToken ct = default)
    {
        var company = _numbers.RequireCompany();
        var own = await OwnPatternsAsync(ct);
        var today = Today();
        var list = new List<NumberRangeDto>();
        foreach (var definition in _numbers.Definitions(company))
        {
            list.Add(await DtoAsync(definition, own.GetValueOrDefault(definition.Key), today, ct));
        }

        return list;
    }

    /// <summary>One range of the actor's company; null when no such range is on there.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<NumberRangeDto?> GetAsync(string key, CancellationToken ct = default)
    {
        var company = _numbers.RequireCompany();
        if (key is null || _numbers.Find(key, company) is not { } definition)
        {
            return null;
        }

        var row = await _db.Set<NumberRange>().AsNoTracking().FirstOrDefaultAsync(r => r.RangeKey == key, ct);
        return await DtoAsync(definition, row, Today(), ct);
    }

    /// <summary>
    /// Sets the company's pattern of <paramref name="key"/> (the default pattern again needs <see cref="ResetPatternAsync"/>) and, with
    /// <see cref="NumberRangeInput.Next"/>, the counter the range goes on at in the period of today, both in one transaction. A pattern with
    /// another period (from <c>2026</c> to none) starts that period's counter at 1 unless "go on at" says otherwise.
    /// </summary>
    /// <param name="key">The range.</param>
    /// <param name="input">The pattern and the counter.</param>
    /// <param name="revision">The revision of the company's pattern the caller saw; null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>; at the field <c>Pattern</c>
    /// <c>invalid</c>; at the field <c>Next</c> <c>invalid</c> or <c>numbers_back</c>.</exception>
    public async Task<NumberRangeDto> SaveAsync(string key, NumberRangeInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var definition = RequireManage(key);
        var row = await _db.Set<NumberRange>().FirstOrDefaultAsync(r => r.RangeKey == definition.Key, ct);
        if (row is not null)
        {
            _db.ExpectRevision(row, revision);
        }
        else if (revision is { } seen && seen != 0)
        {
            // the caller saw a pattern of its own that is gone now
            throw new BizConflictException(null);
        }

        var pattern = input.Pattern is null ? row?.Pattern ?? definition.DefaultPattern : input.Pattern.Trim();
        if (ProblemOf(pattern) is { } problem)
        {
            throw new BizException("invalid", problem) { Field = PatternField };
        }

        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            if (row is not null)
            {
                row.Pattern = pattern;
            }
            else if (!string.Equals(pattern, definition.DefaultPattern, StringComparison.Ordinal))
            {
                _db.Add(new NumberRange { RangeKey = definition.Key, Pattern = pattern });
            }

            await _db.SaveChangesAsync(ct);
            if (input.Next is { } next)
            {
                await _numbers.SetNextAsync(definition.Key, pattern, Today(), next, ct);
            }

            await tx.CommitAsync(ct);
        }

        return (await GetAsync(definition.Key, ct))!;
    }

    /// <summary>The range counts with its default pattern again: the company's own is deleted (the audit log keeps it).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<NumberRangeDto> ResetPatternAsync(string key, long? revision = null, CancellationToken ct = default)
    {
        var definition = RequireManage(key);
        if (await _db.Set<NumberRange>().FirstOrDefaultAsync(r => r.RangeKey == definition.Key, ct) is { } row)
        {
            _db.ExpectRevision(row, revision);
            _db.Remove(row);
            await _db.SaveChangesAsync(ct);
        }

        return (await GetAsync(definition.Key, ct))!;
    }

    /// <summary>Lets the range go on at <paramref name="next"/> in the period of today, with the pattern the company counts with.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>; at the field <c>Next</c> <c>invalid</c> or <c>numbers_back</c>.</exception>
    public async Task<NumberRangeDto> SetNextAsync(string key, long next, CancellationToken ct = default)
    {
        var definition = RequireManage(key);
        await _numbers.SetNextAsync(definition.Key, await _numbers.PatternAsync(definition, ct), Today(), next, ct);
        return (await GetAsync(definition.Key, ct))!;
    }

    /// <summary>
    /// What <paramref name="pattern"/> would give for the range today (the example while the pattern is typed): the next free number of its
    /// period, or of <paramref name="next"/> when the caller wants the range to go on there; the problem in the reader's language otherwise.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<NumberExampleDto> ExampleAsync(string key, string? pattern, long? next = null, CancellationToken ct = default)
    {
        var company = _numbers.RequireCompany();
        var definition = (key is null ? null : _numbers.Find(key, company)) ?? throw new BizException("not_found", "numbers.Error.Unknown", key ?? string.Empty);
        var text = pattern?.Trim();
        if (ProblemOf(text) is { } problem)
        {
            return new NumberExampleDto(null, Text.In(_host.Actor.Language, problem), false);
        }

        var today = Today();
        var current = await _numbers.PatternAsync(definition, ct);
        var newPeriod = NumberPattern.PeriodKey(text!, today) != NumberPattern.PeriodKey(current, today);
        var example = next is { } counter and > 0
            ? NumberPattern.Format(text!, today, counter)
            : await _numbers.FirstFreeAsync(definition.Key, text!, today, await _numbers.NextCounterAsync(definition.Key, text!, today, ct), ct);
        return new NumberExampleDto(example, null, newPeriod);
    }

    /// <summary>Today in the actor's time zone: the date the next number of a page is shown and continued for.</summary>
    internal DateOnly Today()
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(_host.Actor.TimeZone, out var found)
            ? found
            : TimeZoneInfo.FindSystemTimeZoneById(BizActor.DefaultTimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_host.Clock.GetUtcNow(), zone).DateTime);
    }

    private NumberRangeDefinition RequireManage(string key)
    {
        var company = _numbers.RequireCompany();
        if (!_host.Actor.Has(KernelRights.NumbersManage))
        {
            throw new BizException("forbidden", "numbers.Error.Forbidden");
        }

        return (key is null ? null : _numbers.Find(key, company)) ?? throw new BizException("not_found", "numbers.Error.Unknown", key ?? string.Empty);
    }

    private async Task<Dictionary<string, NumberRange>> OwnPatternsAsync(CancellationToken ct)
    {
        var rows = await _db.Set<NumberRange>().AsNoTracking().ToListAsync(ct);
        return rows.GroupBy(r => r.RangeKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    private async Task<NumberRangeDto> DtoAsync(NumberRangeDefinition definition, NumberRange? row, DateOnly today, CancellationToken ct)
    {
        var language = _host.Actor.Language;
        var pattern = row?.Pattern ?? definition.DefaultPattern;
        var counter = await _numbers.NextCounterAsync(definition.Key, pattern, today, ct);
        var next = await _numbers.FirstFreeAsync(definition.Key, pattern, today, counter, ct);
        var moduleName = _modules.Find(definition.ModuleId) is { } module
            ? Text.In(language, module.Module.NameKey)
            : Text.In(language, _modules.Kernel.Module.NameKey);
        return new NumberRangeDto(
            definition.Key,
            Text.In(language, definition.LabelKey),
            definition.ModuleId,
            moduleName,
            pattern,
            definition.DefaultPattern,
            row is null,
            next,
            counter,
            row?.Revision);
    }
}
