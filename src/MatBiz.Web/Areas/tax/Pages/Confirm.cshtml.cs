using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>Gives a reason for findings of a check nobody can heal any more (<c>/tax/Confirm?run=&amp;code=numbers</c>). It confirms exactly what the run named, and checks the period again.</summary>
[RequireRight(TaxModule.Lock)]
public sealed class ConfirmModel(IntegrityService integrity, PeriodLockService locks, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The run whose findings are meant: it never changes, so what the person saw is what is confirmed.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Run { get; set; }

    /// <summary>The point.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Code { get; set; }

    /// <summary>The places of the chosen findings in the point.</summary>
    [BindProperty]
    public List<int> Chosen { get; set; } = [];

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>What can be confirmed, each with its place.</summary>
    public IReadOnlyList<(int Index, IntegrityItemDto Item)> Findings { get; private set; } = [];

    /// <summary>What was found and cannot be confirmed: a changed file comes back from a backup, or not at all.</summary>
    public IReadOnlyList<IntegrityItemDto> Others { get; private set; } = [];

    /// <summary>Whether the month of the run is closed already.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>Where the person came from: the check of the next month, or the one of the closed ones.</summary>
    public string Origin => IsClosed ? TaxView.LocksPage + "?verify=true#tax-lock-verify" : TaxView.LocksPage + "#tax-lock-next";

    private IntegrityDto _run = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () => await LoadAsync(ct) ? Page() : NotFound());

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!await LoadAsync(ct))
            {
                return NotFound();
            }

            await integrity.ConfirmAsync(new IntegrityConfirmInput([.. Findings.Where(f => Chosen.Contains(f.Index)).Select(f => f.Item.Confirm!)], Reason), ct);
            await integrity.CheckAsync(_run.From, _run.To, ct);
            Flash(Text.T("tax.Integrity.Confirm.Done"));
            return Redirect(Origin);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await integrity.RunAsync(Run, ct) is not { } run || run.Points.FirstOrDefault(p => p.Code == Code) is not { } point)
        {
            return false;
        }

        _run = run;
        Findings = [.. point.Items.Select((item, index) => (index, item)).Where(f => f.item.Confirm is not null)];
        Others = [.. point.Items.Where(i => i is { Confirm: null, Reason: null })];
        IsClosed = (await locks.ListAsync(run.From.Year, ct)).Any(l => l.Month == run.From.Month);
        return true;
    }
}
