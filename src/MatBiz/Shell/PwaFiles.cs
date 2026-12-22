using Microsoft.AspNetCore.StaticFiles;

namespace MatBiz.Host.Shell;

/// <summary>
/// The static files of the installable app (K-23): <c>manifest.webmanifest</c> as <c>application/manifest+json</c>, and the worker
/// <c>sw.js</c> and the manifest with <c>Cache-Control: no-cache</c> (the browser asks again every time, so a new build reaches it at once).
/// </summary>
public static class PwaFiles
{
    /// <summary>The worker.</summary>
    public const string Worker = "sw.js";

    /// <summary>The manifest.</summary>
    public const string Manifest = "manifest.webmanifest";

    /// <summary>Its type.</summary>
    public const string ManifestType = "application/manifest+json";

    /// <summary>The options of <c>UseStaticFiles</c>.</summary>
    public static StaticFileOptions Options()
    {
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".webmanifest"] = ManifestType;
        return new StaticFileOptions
        {
            ContentTypeProvider = types,
            OnPrepareResponse = context =>
            {
                if (context.File.Name is Worker or Manifest)
                {
                    context.Context.Response.Headers.CacheControl = "no-cache";
                }
            },
        };
    }
}
