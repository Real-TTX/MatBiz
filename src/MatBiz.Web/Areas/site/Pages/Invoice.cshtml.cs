using MatBiz.Contracts;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>The next invoice of a site before it is made (<c>/site/Invoice?id=&amp;kind=Progress|Final</c>): what it bills, the invoices before, what the customer keeps back; the button makes the draft.</summary>
[RequireRight(SiteModule.Bill)]
public sealed class InvoiceModel(SiteService sites, SiteBillingService billing, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public SiteInvoiceKind Kind { get; set; }

    [BindProperty(SupportsGet = true)]
    public BillingBasis? Basis { get; set; }

    /// <summary>How far the site is, as it was typed.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Percent { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Day { get; set; }

    /// <summary>Whether the person said yes to an invoice although another one names the site.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Again { get; set; }

    public SiteDto Site { get; private set; } = null!;

    /// <summary>What the invoice would have; null when it cannot be made.</summary>
    public SiteBillingPreviewDto? Preview { get; private set; }

    /// <summary>Why it cannot be made.</summary>
    public string? Problem { get; private set; }

    /// <summary>The code of <see cref="Problem"/>.</summary>
    public string? ProblemCode { get; private set; }

    /// <summary>What an invoice can go by.</summary>
    public IReadOnlyList<Choice> Bases { get; } = [.. Enum.GetValues<BillingBasis>().Select(b => new Choice(b.ToString(), Text.T("site.Basis." + b)))];

    /// <summary>The same page for whoever wants the invoice all the same.</summary>
    public string AgainHref => SiteView.Bill(Id, Kind) + "&basis=" + Basis + "&percent=" + Uri.EscapeDataString(Percent ?? string.Empty) + "&day=" + DocumentFormat.Iso(Day) + "&again=true";

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(SiteView.Details(Id, SiteView.InvoicesTab)));

    /// <summary>Makes the draft and opens it.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var made = await billing.DraftAsync(Id, Input(), ct);
            Flash(Text.T(made.Existing ? "site.Flash.DraftThere" : "site.Flash.Drafted", SiteView.Name(made.Invoice)));
            return Redirect(SiteView.Invoice(made.Invoice.DocumentId));
        },
        _ => ShowAsync(ct));

    private SiteBillingInput Input() => new()
    {
        Kind = Kind,
        Basis = Basis,
        Percent = Basis == BillingBasis.Percent && DocumentFormat.TryRead(Percent, BizLanguages.Current, out var percent) ? percent : null,
        Day = Day,
        Again = Again,
    };

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await sites.FindAsync(Id, ct) is not { } site)
        {
            return NotFound();
        }

        if (!billing.MayBill)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        Site = site;
        Basis ??= await billing.BasisAsync(Id, ct);
        if (Kind == SiteInvoiceKind.Progress && Basis == BillingBasis.Percent)
        {
            Day ??= await sites.TodayAsync(ct);
            if (string.IsNullOrWhiteSpace(Percent))
            {
                // nothing was asked yet
                return Page();
            }
        }

        try
        {
            Preview = await billing.PreviewAsync(Id, Input(), ct);
        }
        catch (BizException ex) when (ex.Code is not ("not_found" or BizActor.ForbiddenCode or "no_company"))
        {
            (Problem, ProblemCode) = (Said(ex), ex.Code);
        }

        return Page();
    }
}
