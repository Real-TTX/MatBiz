using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Host.Platform;

/// <summary>
/// Every form carries the company it was drawn for (D-04): as additional data inside its antiforgery token, which every POST form of a page has
/// anyway (the form tag helper, <c>Html.AntiForgeryToken()</c>, <c>asp-antiforgery</c>) and which a script sends along with <c>new FormData(form)</c>.
/// No page writes anything for it. Reading a token only notes the company (<see cref="FormCompanyFeature"/>); <see cref="FormCompanyGuard"/> decides.
/// </summary>
public sealed class FormCompanyStamp : IAntiforgeryAdditionalDataProvider
{
    // in front of the id, so that "drawn without a company" and "drawn before MatBiz wrote the company" (an empty string) are not the same
    private const string Prefix = "company:";

    public string GetAdditionalData(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // the page of a refusal sends the form on to the company it belongs to
        var company = context.Features.Get<FormCompanyRefusal>()?.Target?.Id ?? context.RequestServices.GetRequiredService<RequestCompany>().AppId;
        return Prefix + company?.ToString("N");
    }

    public bool ValidateAdditionalData(HttpContext context, string additionalData)
    {
        ArgumentNullException.ThrowIfNull(context);
        var known = additionalData?.StartsWith(Prefix, StringComparison.Ordinal) == true;
        context.Features.Set(new FormCompanyFeature(known && Guid.TryParseExact(additionalData![Prefix.Length..], "N", out var id) ? id : null));
        return true;
    }
}

/// <summary>The company the form of this request was drawn for.</summary>
/// <param name="Company">Its id; null when the form says none: drawn without a company, or before MatBiz wrote it.</param>
public sealed record FormCompanyFeature(Guid? Company);

/// <summary>Why a form was refused, for the page <c>/OtherCompany</c> that says so.</summary>
/// <param name="Form">The company of the form; null when it is not known, or not open to the person (any more).</param>
/// <param name="IsKnown">Whether the form says its company.</param>
/// <param name="Target">Where the form can be sent: its own company, the one of the request when its own is not known; null for nowhere.</param>
/// <param name="Address">The address the form was sent to (path and query).</param>
public sealed record FormCompanyRefusal(CompanyChoiceDto? Form, bool IsKnown, CompanyChoiceDto? Target, string Address)
{
    /// <summary>The one sentence.</summary>
    public string Message => (IsKnown, Form) switch
    {
        (false, _) => Text.T("host.OtherCompany.Unknown"),
        (true, null) => Text.T("host.OtherCompany.Closed"),
        (true, { } company) => Text.T("host.OtherCompany.Text", company.Name),
    };
}

/// <summary>
/// Refuses the POST of a page whose form was drawn for another company than the one the request works in (D-04): the browser has one company, but
/// its tabs may be older than the last switch, and a click in the desktop client switches too. Before the locks of the modules and the rights, so
/// that they never answer for the wrong company, and before the page: nothing is saved. A browser gets the page <c>/OtherCompany</c> (409) with
/// what was typed as hidden fields and a button that switches back and sends the form on (<c>/Company/Resume</c>); a script gets a problem (409).
/// </summary>
/// <remarks>
/// <para>Not asked: whoever is not signed in, the API (it has no forms), and the pages of <see cref="WithoutCompany"/>, which do the same in every company.</para>
/// <para>A form that says no company (a tab from before this was built) is refused only for a person who can work in several companies: with one it can mean
/// no other, and with several the page asks before anything is saved and keeps what was typed.</para>
/// </remarks>
public sealed class FormCompanyGuard(RequestDelegate next)
{
    /// <summary>The page that says it.</summary>
    public const string Page = "/OtherCompany";

    /// <summary>The code of the answer a script gets.</summary>
    public const string Code = "other_company";

    /// <summary>
    /// The pages that belong to no company (a folder ends with a slash): the account and the sign-in, the switch, the pages behind a link, and
    /// what an administrator sets for the whole installation.
    /// </summary>
    public static IReadOnlyList<string> WithoutCompany { get; } =
    [
        "/Account/", "/Company/Switch", "/Company/Resume", "/Share/", "/Settings/Backup/", "/Settings/Companies/",
        "/Settings/Connections/", "/Settings/Users/", "/Settings/Security",
    ];

    /// <summary>The pages below a folder of <see cref="WithoutCompany"/> that belong to a company all the same: every company has its own MatPaper (C-07) and MatDo (C-08).</summary>
    public static IReadOnlyList<string> WithCompany { get; } = ["/Settings/Connections/MatPaper", "/Settings/Connections/MatPaper/", "/Settings/Connections/MatDo"];

    private Endpoint? _page;

    public async Task InvokeAsync(HttpContext http, IBizHost host, RequestCompany company, CompanyMemberService members, IAntiforgery antiforgery)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!HttpMethods.IsPost(http.Request.Method)
            || http.GetEndpoint()?.Metadata is not { } metadata
            || metadata.GetMetadata<PageActionDescriptor>() is not { } page
            || !Checks(page, metadata)
            || host.Actor is not { PersonId: { } personId } actor
            || await FormAsync(http, metadata, antiforgery) is not { } form
            || form.Company == company.AppId)
        {
            await next(http);
            return;
        }

        var choices = await members.ChoicesAsync(personId, actor.IsAdmin, http.RequestAborted);
        if (form.Company is null && choices.Count <= 1)
        {
            await next(http);
            return;
        }

        var own = choices.FirstOrDefault(c => c.Id == form.Company);
        var target = form.Company is null ? choices.FirstOrDefault(c => c.Id == company.AppId) : own;
        await RefuseAsync(http, new FormCompanyRefusal(own, form.Company is not null, target, http.Request.PathBase + http.Request.Path + http.Request.QueryString));
    }

    /// <summary>Whether the guard looks at the forms of <paramref name="page"/>.</summary>
    public static bool Checks(PageActionDescriptor page, EndpointMetadataCollection metadata)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(metadata);
        return metadata.GetMetadata<IgnoreAntiforgeryTokenAttribute>() is null
            && (!string.IsNullOrEmpty(page.AreaName)
                || IsIn(WithCompany, page.ViewEnginePath)
                || !IsIn(WithoutCompany, page.ViewEnginePath));
    }

    private static bool IsIn(IReadOnlyList<string> pages, string path) => pages.Any(p => p.EndsWith('/')
        ? path.StartsWith(p, StringComparison.OrdinalIgnoreCase)
        : path.Equals(p, StringComparison.OrdinalIgnoreCase));

    // null: no valid token; the page answers that itself
    private static async Task<FormCompanyFeature?> FormAsync(HttpContext http, EndpointMetadataCollection metadata, IAntiforgery antiforgery)
    {
        UseLimitsOfPage(http, metadata);
        try
        {
            return await antiforgery.IsRequestValidAsync(http) ? http.Features.Get<FormCompanyFeature>() : null;
        }
        catch (AntiforgeryValidationException)
        {
            // a form that cannot be read (too large, cut off): the page says so as before
            return null;
        }
    }

    // the form is read here, before the page's own filter could set its limits: what [RequestFormLimits] says holds here too
    private static void UseLimitsOfPage(HttpContext http, EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<RequestFormLimitsAttribute>() is not { } limits || !http.Request.HasFormContentType || http.Features.Get<IFormFeature>()?.Form is not null)
        {
            return;
        }

        http.Features.Set<IFormFeature>(new FormFeature(http.Request, new FormOptions
        {
            BufferBody = limits.BufferBody,
            BufferBodyLengthLimit = limits.BufferBodyLengthLimit,
            KeyLengthLimit = limits.KeyLengthLimit,
            MemoryBufferThreshold = limits.MemoryBufferThreshold,
            MultipartBodyLengthLimit = limits.MultipartBodyLengthLimit,
            MultipartBoundaryLengthLimit = limits.MultipartBoundaryLengthLimit,
            MultipartHeadersCountLimit = limits.MultipartHeadersCountLimit,
            MultipartHeadersLengthLimit = limits.MultipartHeadersLengthLimit,
            ValueCountLimit = limits.ValueCountLimit,
            ValueLengthLimit = limits.ValueLengthLimit,
        }));
    }

    private async Task RefuseAsync(HttpContext http, FormCompanyRefusal refusal)
    {
        if (http.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            http.Response.Headers.CacheControl = "no-store";
            await Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: Code,
                detail: refusal.Message,
                extensions: new Dictionary<string, object?> { ["code"] = Code }).ExecuteAsync(http);
            return;
        }

        // the page in place of the one the form was sent to, as RightGuard draws "no access"
        _page ??= http.RequestServices.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .First(e => string.Equals("/" + e.RoutePattern.RawText, Page, StringComparison.OrdinalIgnoreCase));
        http.Features.Set(refusal);
        http.SetEndpoint(_page);
        http.Request.RouteValues.Clear();
        http.Request.RouteValues["page"] = Page;
        await _page.RequestDelegate!(http);
    }
}

/// <summary>Registering the company of the forms.</summary>
public static class FormCompanyRegistration
{
    /// <summary>The company in the token of every form (<see cref="FormCompanyStamp"/>).</summary>
    public static IServiceCollection AddFormCompany(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton<IAntiforgeryAdditionalDataProvider, FormCompanyStamp>();
    }
}
