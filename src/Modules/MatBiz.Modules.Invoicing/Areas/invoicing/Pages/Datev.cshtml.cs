using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Invoicing.Pages;

/// <summary>The invoices of a period as a DATEV booking batch for the tax adviser (instead of keeping the books in MatBiz).</summary>
[RequirePermission(InvoicingModule.Permissions.Export)]
public sealed class DatevModel(DatevExport datev, IPlatformContext platform, TimeProvider clock) : PageModelBase
{
    public sealed class RangeModel
    {
        [Display(Name = "Von")]
        public DateOnly? From { get; set; }

        [Display(Name = "Bis")]
        public DateOnly? To { get; set; }
    }

    [BindProperty]
    public RangeModel Range { get; set; } = new();

    public string? Missing => datev.Missing;

    public DatevAccounts Accounts => datev.Accounts;

    public void OnGet()
    {
        // Suggested: the month before.
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        Range = new RangeModel { From = first, To = first.AddMonths(1).AddDays(-1) };
        Head("DATEV-Export", platform.TenantName, ("Finanzen", null), ("Rechnungen", "/invoicing"), ("DATEV-Export", null));
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Head("DATEV-Export", platform.TenantName, ("Finanzen", null), ("Rechnungen", "/invoicing"), ("DATEV-Export", null));
        if (Range.From is not { } from || Range.To is not { } to)
        {
            ModelState.AddModelError(Range.From is null ? "Range.From" : "Range.To", "Bitte ein Datum angeben.");
            return Page();
        }

        if (to < from || to.DayNumber - from.DayNumber > 366)
        {
            ModelState.AddModelError("Range.To", "Der Zeitraum geht vom Von- bis zum Bis-Datum und umfasst höchstens ein Jahr.");
            return Page();
        }

        if (datev.Missing is { } missing)
        {
            ModelState.AddModelError(string.Empty, missing);
            return Page();
        }

        var (content, _) = await datev.BuildAsync(from, to, HttpContext.RequestAborted);
        return File(content, "text/csv; charset=windows-1252", $"EXTF_Buchungsstapel_{from:yyyyMMdd}_{to:yyyyMMdd}.csv");
    }
}
