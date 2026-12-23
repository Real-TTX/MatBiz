using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBiz.Web.Pages.Share;

/// <summary>
/// The page behind a link (<c>/s/{token}</c>, V-11) for a reader without an account: this one document of this one company in the language of the document, its pages as
/// pictures, the PDF and the XML of an e-invoice. A token nobody has, a document or a share that is gone and a module that is off answer the same 404; a link that ended
/// says so in one sentence (410). With a password nothing of the document shows before it, and a protected ticket in a cookie of this address keeps it for four hours.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimit)]
public sealed class IndexModel(DocumentShareService shares) : PageModel
{
    /// <summary>The limiter of these pages; the host registers it.</summary>
    public const string RateLimit = "shared-documents";

    /// <summary>How many requests an address has per minute: a document with many pages loads, trying tokens does not get far.</summary>
    public const int PerMinute = 120;

    private const string Cookie = "matbiz-share";

    /// <summary>The token as the address writes it; anything that is no token is a link nobody has.</summary>
    [FromRoute]
    public string? Token { get; set; }

    /// <summary>The password a reader entered.</summary>
    [BindProperty]
    public string? Password { get; set; }

    /// <summary>What the link shows.</summary>
    public SharedDocumentDto Shared { get; private set; } = SharedDocumentDto.Unknown;

    /// <summary>What was wrong with the password.</summary>
    public string? Problem { get; private set; }

    /// <summary>The address of the page.</summary>
    public string Href => DocumentShareService.Path + Key.ToString("D");

    private Guid Key => Guid.TryParseExact(Token, "D", out var token) ? token : Guid.Empty;

    private string? Ticket => Request.Cookies[Cookie];

    /// <summary>A text of the page in the language of the document.</summary>
    public string T(string key, params object[] args) => Text.In(Shared.Language, key, args);

    /// <summary>Nothing of these pages is kept, found by a search engine or told to another site.</summary>
    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await ReadAsync(ct);
        if (Shared.Document is not null)
        {
            await shares.CountViewAsync(Key, ct);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await ReadAsync(ct);
        if (!Shared.NeedsPassword)
        {
            return Shared.Document is null ? Page() : Redirect(Href);
        }

        var gate = await shares.CheckPasswordAsync(Key, Password, ct);
        if (gate is { Passed: true, Ticket: { } ticket })
        {
            Response.Cookies.Append(Cookie, ticket, new CookieOptions
            {
                Path = Href,
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                MaxAge = gate.ValidFor,
            });
            return Redirect(Href);
        }

        Shared = Shared with { LockedMinutes = gate.LockedMinutes };
        Problem = gate.LockedMinutes is null ? T("doc.Shared.Password.Wrong") : null;
        return Page();
    }

    // from the query only: "page" is also a route value of every Razor page
    public async Task<IActionResult> OnGetPageAsync([FromQuery(Name = "page")] int? page, CancellationToken ct) =>
        await shares.PageAsync(Key, Ticket, page ?? 1, ct) is { } picture ? File(picture.Content, "image/png") : NotFound();

    public Task<IActionResult> OnGetPdfAsync(CancellationToken ct) => FileAsync(xml: false, ct);

    public Task<IActionResult> OnGetXmlAsync(CancellationToken ct) => FileAsync(xml: true, ct);

    /// <summary>The logo of the company; the page shows it also before the password.</summary>
    public async Task<IActionResult> OnGetLogoAsync(CancellationToken ct)
    {
        if (await shares.LogoAsync(Key, ct) is not { } logo)
        {
            return NotFound();
        }

        // an SVG of the company is an image only: nothing in it may run, even when it is opened on its own
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return File(logo.Content, logo.ContentType);
    }

    /// <summary>A file, or back to the page, which says what is missing.</summary>
    private async Task<IActionResult> FileAsync(bool xml, CancellationToken ct) =>
        await shares.FileAsync(Key, Ticket, xml, ct) is { } file ? File(file.Content, file.ContentType, file.FileName) : Redirect(Href);

    private async Task ReadAsync(CancellationToken ct)
    {
        Shared = await shares.ResolveAsync(Key, Ticket, ct);
        if (Shared.State == ShareState.Unknown)
        {
            Shared = Shared with { Language = BizLanguages.Current };
        }

        Response.StatusCode = Shared.State switch
        {
            ShareState.Active => StatusCodes.Status200OK,
            ShareState.Unknown => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status410Gone,
        };
    }
}
