using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>
/// The VAT return of a period (<c>/tax?period=2026-11</c>): every field of the form in its order with the way to its documents, what is to pay, what the figures leave out; beside it the tax cases of the
/// period, the e-invoices and the check. <c>?check=true</c> runs the check, which changes nothing; the button below it keeps the return.
/// </summary>
[RequireRight(TaxModule.Read)]
public sealed class IndexModel(VatReturnService returns, TaxReportService reports, ICompanyClock clock, PeriodLockService locks, IModules modules, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The filters of the table, in their order.</summary>
    public static IReadOnlyList<string> Filters { get; } = ["all", "values", "output", "input"];

    private readonly IBizHost _host = host;

    /// <summary>Which fields the table shows (<see cref="Filters"/>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Show { get; set; }

    /// <summary>Whether the check runs.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Check { get; set; }

    /// <summary>The figures the person saw when they finalized.</summary>
    [BindProperty]
    public string? Stamp { get; set; }

    /// <summary>Whether the person finalizes although the check found something.</summary>
    [BindProperty]
    public bool AcceptOpen { get; set; }

    /// <summary>The period.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    /// <summary>The return.</summary>
    public VatReturnDto Return { get; private set; } = null!;

    /// <summary>The check; null while nobody asked for it.</summary>
    public TaxCheckDto? Points { get; private set; }

    /// <summary>Whether every month of the period is closed for good (S-03).</summary>
    public bool IsLocked { get; private set; }

    /// <summary>The tax cases of the sales.</summary>
    public IReadOnlyList<TaxCaseCountDto> Cases { get; private set; } = [];

    /// <summary>The e-invoices.</summary>
    public EInvoiceShareDto EInvoices { get; private set; } = null!;

    /// <summary>The limits of the small business.</summary>
    public SmallBusinessDto SmallBusiness { get; private set; } = null!;

    /// <summary>The returns kept in the year of the period.</summary>
    public IReadOnlyList<VatReturnListDto> Kept { get; private set; } = [];

    /// <summary>Whether the period is over.</summary>
    public bool IsOver { get; private set; }

    /// <summary>Whether the person may open the invoices of suppliers.</summary>
    public bool SeesIncoming => EInvoices.Incoming is not null && modules.IsOn(ModuleIds.Purchasing, _host.Actor.CompanyId) && Has(PurchasingRights.Read);

    /// <summary>Whether there is a return to keep: a first one, or a corrected one after documents changed the figures.</summary>
    public bool CanFinalize => Return.IsOfficial && IsOver && Has(TaxModule.Returns) && (Return.State == VatReturnState.Draft || Return.Difference is not null);

    /// <summary>Whether there is a return to hand in: a small business has none for a period in which it owes no tax itself.</summary>
    public bool HasToFile => !SmallBusiness.Applies || Return.OutputTax != 0m || Return.Payable != 0m;

    /// <summary>The filter in effect.</summary>
    public string Filter => Filters.Contains(Show, StringComparer.Ordinal) ? Show! : Filters[0];

    /// <summary>The groups of the form with the fields the filter leaves.</summary>
    public IReadOnlyList<(VatGroupDto Group, IReadOnlyList<VatFieldDto> Fields)> Groups =>
    [
        .. Return.Groups
            .Where(g => Filter switch { "output" => g.Side == VatFieldSide.Output, "input" => g.Side == VatFieldSide.Input, _ => true })
            .Select(g => (g, (IReadOnlyList<VatFieldDto>)[.. Return.Fields.Where(f => f.Group == g.Key && (Filter != "values" || f.Documents > 0))]))
            .Where(g => g.Item2.Count > 0),
    ];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Keeps the return.</summary>
    public Task<IActionResult> OnPostFinalizeAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var period = await PeriodAsync(ct);
            var kept = await returns.FinalizeAsync(period, new VatFinalizeInput(Stamp, AcceptOpen), ct);
            Flash(Text.T(kept.Sequence > 0 ? "tax.Flash.Corrected" : "tax.Flash.Final", TaxView.Period(period)));
            return Redirect(TaxView.Return(period));
        },
        () =>
        {
            Check = true;
            return ShowAsync(ct);
        });

    /// <summary>The figures as a CSV file.</summary>
    public Task<IActionResult> OnGetCsvAsync(CancellationToken ct) => RunAsync(async () => Download(await returns.CsvAsync(await PeriodAsync(ct), ct), "text/csv; charset=utf-8"));

    /// <summary>The figures as a PDF on the paper of the company.</summary>
    public Task<IActionResult> OnGetPdfAsync(CancellationToken ct) => RunAsync(async () => Download(await returns.PdfAsync(await PeriodAsync(ct), ct), "application/pdf"));

    /// <summary>The period of the address, else the oldest one a return is to do for.</summary>
    private async Task<TaxPeriod> PeriodAsync(CancellationToken ct) => TaxPeriod.TryParse(PeriodText?.Trim(), out var period) ? period : await returns.DuePeriodAsync(ct);

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Period = await PeriodAsync(ct);
        Return = await returns.ComputeAsync(Period, ct);
        IsOver = await clock.TodayAsync(ct) > Period.Last;
        Cases = [.. (await reports.CaseCountsAsync(Period, ct)).Where(c => c.Direction == TaxDirection.Output)];
        EInvoices = await reports.EInvoiceShareAsync(Period, ct);
        SmallBusiness = await reports.SmallBusinessAsync(ct);
        Kept = await returns.ListAsync(Period.Year, ct);
        var closed = (await locks.ListAsync(Period.Year, ct)).Select(l => l.Month).ToHashSet();
        IsLocked = Enumerable.Range(Period.First.Month, Period.Last.Month - Period.First.Month + 1).All(closed.Contains);
        Points = Check && Has(TaxModule.Returns) ? await returns.CheckAsync(Period, ct) : null;
        return Page();
    }
}
