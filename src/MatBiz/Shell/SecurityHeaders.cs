namespace MatBiz.Host.Shell;

/// <summary>
/// The security headers of every answer (after MatDo): scripts, styles, fonts, pictures and calls only from MatBiz itself, so no inline script and no inline
/// style (the attribute <c>style</c> neither), no frames, no plug-ins, forms only to MatBiz. MatPlatform's <c>MatFrameAncestors</c> (registered by
/// <c>AddMatPlatform</c>) opens <c>frame-ancestors</c> to the origins of <c>MAT_FRAME_ANCESTORS</c> and then drops <c>X-Frame-Options</c>.
/// </summary>
public sealed class SecurityHeaders(RequestDelegate next)
{
    /// <summary>The content security policy.</summary>
    public const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; " +
        "frame-src 'none'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>What the page may not use of the browser.</summary>
    public const string Permissions = "camera=(), microphone=(), geolocation=()";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = Permissions;
        return next(context);
    }
}
