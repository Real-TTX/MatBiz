using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>Closing months (<c>/tax/Locks?year=2026</c>): the next one with its check, whether the closed ones are unchanged (<c>?verify=true</c>), and the closed months of a year.</summary>
[RequireRight(TaxModule.Read)]
public sealed class LocksModel(PeriodLockService locks, IntegrityService integrity, IBizHost host) : TaxPageModel(host)
{
    private readonly string _timeZone = host.Actor.TimeZone;

    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    /// <summary>Whether to work out the closed months again.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Verify { get; set; }

    /// <summary>The month to go on with when the closed months are more than one call reads (<c>2026-11</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? From { get; set; }

    /// <summary>The month whose documents the part before found changed (<c>2026-02</c>): it is worked out again and named again.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Digest { get; set; }

    /// <summary>The months with a missing or changed file the parts before found, with their number of documents (<c>2026-02:1,2026-04:3</c>): they are named again and not read again.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Files { get; set; }

    /// <summary>The month the person saw (<c>2026-11</c>).</summary>
    [BindProperty]
    public string? Month { get; set; }

    /// <summary>Whether the one who looks may check.</summary>
    public bool Checks => Has(TaxModule.Lock) || Has(TaxModule.Audit);

    /// <summary>The month that is closed next; null while nothing was issued, and for one who may not check.</summary>
    public NextPeriodDto? Next { get; private set; }

    /// <summary>The years with closed months.</summary>
    public IReadOnlyList<int> Years { get; private set; } = [];

    /// <summary>The closed months of the year.</summary>
    public IReadOnlyList<PeriodLockDto> Locks { get; private set; } = [];

    /// <summary>The last closed month of all; null for none.</summary>
    public PeriodLockDto? Last { get; private set; }

    /// <summary>What working out the closed months again found.</summary>
    public LockVerificationDto? Verification { get; private set; }

    /// <summary>Whether the one who looks may give a reason for a finding nobody can heal.</summary>
    public bool Confirms => Has(TaxModule.Lock);

    /// <summary>The month the working out began with; null for the first one.</summary>
    public PeriodLockInput? VerifyFrom { get; private set; }

    /// <summary>The last month that was worked out when there are more; null when all of them were.</summary>
    public DateOnly? VerifiedUntil => Verification is { NextYear: { } year, NextMonth: { } month } ? new DateOnly(year, month, 1).AddMonths(-1) : null;

    /// <summary>Where "Weiter prüfen" goes: the next month, and what was found until now; null when all months were read.</summary>
    public string? VerifyNext => NextOf(Verification);

    /// <summary>The address for the part after <paramref name="verification"/>; null when there is none.</summary>
    public static string? NextOf(LockVerificationDto? verification) => verification is not { NextYear: { } year, NextMonth: { } month } found ? null
        : TaxView.LocksPage + "?verify=true&from=" + Key(year, month)
            + (found is { Passed: false, Year: { } y, Month: { } m } ? "&digest=" + Key(y, m) : null)
            + (found.FilesMonths.Count > 0 ? "&files=" + string.Join(",", found.FilesMonths.Select(f => string.Create(CultureInfo.InvariantCulture, $"{Key(f.Year, f.Month)}:{f.Count}"))) : null) + "#tax-lock-verify";

    /// <summary>Whether the next month can be closed now.</summary>
    public bool CanLock => Has(TaxModule.Lock) && Next is { IsOver: true, IsOutdated: false, Check.Passed: true };

    /// <summary>A moment, at the time of the one who looks.</summary>
    public string Moment(DateTime utc) => HomeClock.Local(utc, _timeZone).ToString("g", HomeClock.CultureOf(Language));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Checks the month.</summary>
    public Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var period = MonthOf();
            await integrity.CheckAsync(period.First, period.Last, ct);
            return Redirect(TaxView.LocksPage + "#tax-lock-next");
        },
        () => ShowAsync(ct));

    /// <summary>Checks a closed month with a missing file and shows its documents, so that somebody can give the reason.</summary>
    public Task<IActionResult> OnPostFilesAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var period = MonthOf();
            var run = await integrity.CheckAsync(period.First, period.Last, ct);
            return Redirect(TaxView.ConfirmPage + "?run=" + run.Id + "&code=" + IntegrityCodes.Papers);
        },
        () => ShowAsync(ct));

    /// <summary>Closes the month.</summary>
    public Task<IActionResult> OnPostLockAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var period = MonthOf();
            await locks.LockAsync(new PeriodLockInput(period.Year, period.Number), ct);
            Flash(Text.T("tax.Flash.Locked", TaxView.Period(period)));
            return Redirect(TaxView.LocksPage);
        },
        () => ShowAsync(ct));

    private TaxPeriod MonthOf() => TaxPeriod.TryParse(Month?.Trim(), out var period) && period.Kind == TaxPeriodKind.Month ? period : throw new BizException("period_invalid", "tax.Error.PeriodUnknown");

    /// <summary>A month as it stands in an address (<c>2026-02</c>).</summary>
    public static string Key(int year, int month) => new TaxPeriod(year, TaxPeriodKind.Month, month).ToString();

    private static PeriodLockInput? InputOf(string? month) => TaxPeriod.TryParse(month?.Trim(), out var period) && period.Kind == TaxPeriodKind.Month ? new PeriodLockInput(period.Year, period.Number) : null;

    private static LockFilesDto? FilesOf(string part) => part.Split(':') is [var month, var count] && InputOf(month) is { } input && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        ? new LockFilesDto(input.Year, input.Month, number)
        : null;

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Next = Checks ? await locks.NextAsync(ct) : null;
        Years = await locks.YearsAsync(ct);
        if (Years.Count > 0)
        {
            var newest = await locks.ListAsync(Years[0], ct);
            Last = newest[0];
            Year = Years.Contains(Year ?? 0) ? Year : Years[0];
            Locks = Year == Years[0] ? newest : await locks.ListAsync(Year!.Value, ct);
            VerifyFrom = InputOf(From);
            Verification = Verify && Checks ? await locks.VerifyAsync(VerifyFrom, InputOf(Digest), [.. (Files ?? string.Empty).Split(',').Select(FilesOf).OfType<LockFilesDto>()], ct) : null;
        }

        return Page();
    }
}
