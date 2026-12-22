using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.PaymentTerms;

/// <summary>
/// One payment term of the company (<c>/Settings/PaymentTerms/Edit?id=…</c>, without id a new one): name, days until due, cash discount in percent
/// and days, default. Over <see cref="IPaymentTerms"/>; without a company 404, without the right to manage the company 403.
/// </summary>
[RequireRight(KernelRights.CompanyManage)]
public sealed class EditModel(IBizHost host, IPaymentTerms terms) : SettingsPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>The days until due as typed (a text, so that an empty or wrong field is told, never taken as 14 or 0).</summary>
    [BindProperty]
    public string? NetDays { get; set; } = "14";

    [BindProperty]
    public string? CashDiscountPercent { get; set; }

    [BindProperty]
    public string? CashDiscountDays { get; set; } = "0";

    [BindProperty]
    public bool IsDefault { get; set; }

    /// <summary>The name the term had when the form was drawn.</summary>
    public string? Shown { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.CompanyManage) is { } refused)
        {
            return refused;
        }

        if (Id is { } id)
        {
            if ((await terms.ListAsync(ct)).FirstOrDefault(t => t.Id == id) is not { } term)
            {
                return NotFound();
            }

            (Revision, Name, Shown, NetDays, CashDiscountDays, IsDefault) = (term.Revision, term.Name, term.Name, Whole(term.NetDays), Whole(term.CashDiscountDays), term.IsDefault);
            CashDiscountPercent = DocumentFormat.Percent(term.CashDiscountPercent, BizLanguages.Current, blankZero: true);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.CompanyManage) is { } refused)
        {
            return refused;
        }

        // numbers in the language of the person; the days must be there, the percent may be empty (none)
        var language = BizLanguages.Current;
        var percent = 0m;
        if (!string.IsNullOrWhiteSpace(CashDiscountPercent) && !DocumentFormat.TryRead(CashDiscountPercent, language, out percent))
        {
            AddError(nameof(CashDiscountPercent), Text.T("doc.Error.Number"));
        }

        var netDays = Days(NetDays, nameof(NetDays), required: true);
        var cashDays = Days(CashDiscountDays, nameof(CashDiscountDays), required: false);
        if (!ModelState.IsValid || netDays is null || cashDays is null)
        {
            return Page();
        }

        try
        {
            var saved = await terms.SaveAsync(new PaymentTermInput(Id, Name, netDays.Value, percent, cashDays.Value, IsDefault, null, Revision), Revision, ct);
            Flash(Text.T("doc.Terms.Saved", saved.Name));
        }
        catch (BizConflictException ex)
        {
            AddError(null, Text.T(ex.TextKey));
            return Page();
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        return Redirect("/Settings/PaymentTerms");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.CompanyManage) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await terms.DeleteAsync(id, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("doc.Terms.Deleted"));
        return Redirect("/Settings/PaymentTerms");
    }

    /// <summary>The number of a field as the form shows it.</summary>
    public static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A number of days typed in <paramref name="name"/>: whole, 0 to 3650; empty is 0 unless <paramref name="required"/>. Null with an error at the field.</summary>
    private int? Days(string? text, string name, bool required)
    {
        if (string.IsNullOrWhiteSpace(text) && !required)
        {
            return 0;
        }

        if (DocumentFormat.TryRead(text, BizLanguages.Current, out var value) && value >= 0m && value <= 3650m && value == decimal.Truncate(value))
        {
            return (int)value;
        }

        AddError(name, Text.T("doc.Error.Days"));
        return null;
    }
}
