using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Home;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tax.Business;

/// <summary>
/// The check of what was issued (S-03): are the numbers without a gap and in order, is every document what it was at its issue, are its papers there and unchanged. It changes nothing; every run is kept.
/// </summary>
public sealed class IntegrityService
{
    /// <summary>The longest period one check goes over: a year and a day, so a year fits wherever it begins.</summary>
    private const int MostDays = 367;

    private readonly TaxScope _scope;

    internal IntegrityService(TaxScope scope) => _scope = scope;

    /// <summary>Checks the documents of a period and keeps the result.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>range_invalid</c>.</exception>
    public async Task<IntegrityDto> CheckAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        DemandCheck();
        RequireRange(from, to);
        var pass = new PeriodPass(_scope);
        await pass.CheckAsync(from, to, null, ct);
        return await DtoAsync(await KeepAsync(pass, from, to, ct), ct);
    }

    /// <summary>The runs, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<IntegrityDto>> RunsAsync(PageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        DemandCheck();
        var page = query.Normalized();
        var total = await _scope.Db.IntegrityRun.CountAsync(ct);
        var rows = await _scope.Db.IntegrityRun.AsNoTracking().OrderByDescending(r => r.RanAt).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var items = new List<IntegrityDto>();
        foreach (var row in rows)
        {
            items.Add(await DtoAsync(row, ct));
        }

        return new PageResult<IntegrityDto>(items, total, total, page.Page, page.PageSize);
    }

    /// <summary>The newest run of exactly this period; null for none.</summary>
    internal async Task<IntegrityDto?> LastAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await _scope.Db.IntegrityRun.AsNoTracking().Where(r => r.From == from && r.To == to).OrderByDescending(r => r.RanAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) is { } row
            ? await DtoAsync(row, ct)
            : null;

    /// <summary>Keeps what <paramref name="pass"/> found.</summary>
    internal async Task<IntegrityRun> KeepAsync(PeriodPass pass, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var row = RowOf(pass, from, to);
        _scope.Db.Add(row);
        await _scope.Db.SaveChangesAsync(ct);
        return row;
    }

    internal IntegrityRun RowOf(PeriodPass pass, DateOnly from, DateOnly to) => new()
    {
        AppId = Guid.CreateVersion7(), From = from, To = to, RanAt = _scope.Now, RanBy = _scope.Actor.PersonId, RanByName = _scope.Actor.PersonId is null ? null : _scope.Actor.DisplayName,
        Documents = pass.Documents, Passed = pass.Passed, Findings = JsonSerializer.Serialize(pass.Findings, BizJson.Options),
    };

    internal async Task<IntegrityDto> DtoAsync(IntegrityRun row, CancellationToken ct)
    {
        var points = new List<IntegrityFindingDto>();
        foreach (var finding in JsonSerializer.Deserialize<List<IntegrityFinding>>(row.Findings, BizJson.Options) ?? [])
        {
            points.Add(await PointAsync(finding, ct));
        }

        return new IntegrityDto
        {
            Id = row.AppId, From = row.From, To = row.To, RanAt = DateTime.SpecifyKind(row.RanAt, DateTimeKind.Utc), RanBy = row.RanByName, Documents = row.Documents, Passed = row.Passed, Points = points,
        };
    }

    private async Task<IntegrityFindingDto> PointAsync(IntegrityFinding finding, CancellationToken ct)
    {
        var culture = HomeClock.CultureOf(_scope.Language);
        var part = "tax.Integrity." + finding.Code + ".";
        var title = finding.Count switch { 0 => _scope.T(part + "ok"), 1 => _scope.T(part + "one"), _ => _scope.T(part + "many", finding.Count.ToString("N0", culture)) };
        var items = new List<TaxCheckItemDto>();
        foreach (var item in finding.Items)
        {
            var href = item.DocumentId is { } id ? await _scope.HrefAsync(item.TypeId, id, ct) : null;
            var text = item.Number ?? (item.Day is { } day
                ? item.Partner is { } partner ? _scope.T("tax.Check.DraftOf", partner, day.ToString("d", culture)) : _scope.T("tax.Check.Draft", day.ToString("d", culture))
                : _scope.T("tax.Integrity.NoNumber"));
            items.Add(new TaxCheckItemDto(item.Detail is null or "gap" ? text : text + " \u00b7 " + _scope.T("tax.Integrity.Detail." + item.Detail), href));
        }

        return new IntegrityFindingDto(finding.Code, finding.Count == 0, PeriodPass.Blocks(finding.Code), title, finding.Count, items);
    }

    /// <summary>Who closes months and who audits them may check them; both see the documents a finding names.</summary>
    internal void DemandCheck()
    {
        _scope.Demand(TaxModule.Read);
        if (!_scope.Actor.Has(TaxModule.Audit))
        {
            _scope.Demand(TaxModule.Lock);
        }
    }

    internal static void RequireRange(DateOnly from, DateOnly to)
    {
        if (from.Year is < 2000 or > 2999 || to < from || to.DayNumber - from.DayNumber >= MostDays)
        {
            throw new BizException("range_invalid", "tax.Integrity.Error.Range") { Field = nameof(AuditExportInput.To) };
        }
    }
}
