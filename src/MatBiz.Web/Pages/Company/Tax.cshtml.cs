using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>The tax data of the company (<c>/Company/Tax</c>): tax number, VAT id, register, small business.</summary>
public sealed class TaxModel(IBizHost host, ICompanyReader reader, CompanyService companies, ITaxProfiles taxes) : CompanyPageModel(host, reader)
{
    [BindProperty]
    public string? TaxNumber { get; set; }

    [BindProperty]
    public string? VatId { get; set; }

    [BindProperty]
    public string? Register { get; set; }

    [BindProperty]
    public bool SmallBusiness { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>
    /// Neither a tax number nor a VAT id where either serves (Germany): the page says that documents need one of them (V-04 decides). Where the
    /// VAT number is required (X-04: Austria, Switzerland) <see cref="NeedsVatId"/> says that instead.
    /// </summary>
    public bool NoTaxId { get; private set; }

    /// <summary>A country whose invoices name the VAT number, which the tax number does not replace (X-04: Austria, Switzerland), and none is there.</summary>
    public bool NeedsVatId { get; private set; }

    /// <summary>The country of the company has no tax profile in MatBiz yet (X-04): the German rules apply.</summary>
    public bool NoProfile { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        (TaxNumber, VatId, Register, SmallBusiness, Revision) = (Company.TaxNumber, Domain.Tax.VatId.Format(Company.VatId), Company.Register, Company.SmallBusiness, Company.Revision);
        var profile = await taxes.ForCompanyAsync(ct);
        var none = string.IsNullOrWhiteSpace(Company.TaxNumber) && string.IsNullOrWhiteSpace(Company.VatId);
        NeedsVatId = !profile.TaxNumberReplacesVatId && !Company.SmallBusiness && string.IsNullOrWhiteSpace(Company.VatId);
        NoTaxId = none && !NeedsVatId && profile.TaxNumberReplacesVatId;
        NoProfile = Domain.Tax.TaxProfiles.Find(Company.Country) is null;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            var input = Company.ToInput() with { TaxNumber = TaxNumber, VatId = VatId, Register = Register, SmallBusiness = SmallBusiness };
            await companies.SaveAsync(Company.Id, input, Revision, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("company.Saved"));
        return Redirect("/Company/Tax");
    }
}
