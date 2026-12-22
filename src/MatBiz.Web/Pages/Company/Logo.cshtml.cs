using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>The logo of the company (<c>/Company/Logo</c>): show, upload (PNG, JPEG or SVG up to 1 MB, recognised by its bytes), remove.</summary>
public sealed class LogoModel(IBizHost host, ICompanyReader reader, CompanyService companies) : CompanyPageModel(host, reader)
{
    /// <summary>The uploaded file.</summary>
    [BindProperty]
    public IFormFile? Logo { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ?? Page();

    /// <summary>The logo itself, for the image on the page (only for whoever may see the page).</summary>
    public async Task<IActionResult> OnGetImageAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (await companies.LogoAsync(ct) is not { } logo)
        {
            return NotFound();
        }

        // an SVG of the company is shown as an image only: nothing in it may run, even when it is opened on its own
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = "\"" + logo.Sha256 + "\"";
        return File(logo.Content, logo.ContentType);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            byte[] content = [];
            if (Logo is { Length: > 0 } file)
            {
                // read one byte more than allowed: the service says "too large", and nobody reads an endless upload
                await using var stream = file.OpenReadStream();
                using var buffer = new MemoryStream();
                await CopyAtMostAsync(stream, buffer, Domain.Companies.LogoImage.MaxBytes + 1, ct);
                content = buffer.ToArray();
            }

            await companies.SetLogoAsync(content, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("company.Logo.Saved"));
        return Redirect("/Company/Logo");
    }

    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await companies.RemoveLogoAsync(ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("company.Logo.Removed"));
        return Redirect("/Company/Logo");
    }

    private static async Task CopyAtMostAsync(Stream from, Stream to, int max, CancellationToken ct)
    {
        var chunk = new byte[81920];
        var left = max;
        int read;
        while (left > 0 && (read = await from.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, left)), ct)) > 0)
        {
            await to.WriteAsync(chunk.AsMemory(0, read), ct);
            left -= read;
        }
    }
}
