using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>The general master data of the company (<c>/Company</c>, tab "General"): name, address, contact for e-invoices, currency, language, time zone.</summary>
public sealed class IndexModel(IBizHost host, ICompanyReader reader, CompanyService companies) : CompanyPageModel(host, reader)
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameLine2 { get; set; }

    [BindProperty]
    public string? Manager { get; set; }

    [BindProperty]
    public string? Street { get; set; }

    [BindProperty]
    public string? PostalCode { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public string? Country { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Phone { get; set; }

    [BindProperty]
    public string? Website { get; set; }

    [BindProperty]
    public string? ContactName { get; set; }

    [BindProperty]
    public string? ContactPhone { get; set; }

    [BindProperty]
    public string? ContactEmail { get; set; }

    [BindProperty]
    public string? Currency { get; set; }

    [BindProperty]
    public string? Language { get; set; }

    [BindProperty]
    public string? TimeZone { get; set; }

    /// <summary>The revision the form shows: saved with it, a newer one in the meantime is a conflict.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        var c = Company;
        (Name, NameLine2, Manager, Street, PostalCode, City, Country) = (c.Name, c.NameLine2, c.Manager, c.Street, c.PostalCode, c.City, c.Country);
        (Email, Phone, Website, ContactName, ContactPhone, ContactEmail) = (c.Email, c.Phone, c.Website, c.ContactName, c.ContactPhone, c.ContactEmail);
        (Currency, Language, TimeZone, Revision) = (c.Currency, c.Language, c.TimeZone, c.Revision);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        var input = Company.ToInput() with
        {
            Name = Name,
            NameLine2 = NameLine2,
            Manager = Manager,
            Street = Street,
            PostalCode = PostalCode,
            City = City,
            Country = Country,
            Email = Email,
            Phone = Phone,
            Website = Website,
            ContactName = ContactName,
            ContactPhone = ContactPhone,
            ContactEmail = ContactEmail,
            Currency = Currency,
            Language = Language,
            TimeZone = TimeZone,
        };

        CompanyDto saved;
        try
        {
            saved = await companies.SaveAsync(Company.Id, input, Revision, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        // a new country may bring its currency (X-04): say so, prices of items carry no currency
        Flash(saved.Currency != Company.Currency ? Text.T("company.SavedCurrency", saved.Currency) : Text.T("company.Saved"));
        return Redirect("/Company");
    }
}
