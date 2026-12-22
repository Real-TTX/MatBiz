using MatBiz.Contracts.Files;
using MatBiz.Domain.Files;
using Microsoft.Net.Http.Headers;

namespace MatBiz.Web.Files;

/// <summary>
/// How a stored file leaves MatBiz, on a page and in the API alike: always as an attachment (<c>Content-Disposition: attachment</c> with the
/// cleaned name), with <c>X-Content-Type-Options: nosniff</c>, in a sandbox and not cached by others. A browser never shows a file as a page.
/// </summary>
public static class FileDownload
{
    /// <summary>The policy of a download: nothing in it may run, even when it is opened on its own.</summary>
    public const string Policy = "default-src 'none'; sandbox";

    /// <summary>Sets the headers of a download of <paramref name="file"/> on <paramref name="response"/>.</summary>
    public static void Prepare(HttpResponse response, FileContent file)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(file);
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(FileNames.Clean(file.FileName));
        response.Headers.ContentDisposition = disposition.ToString();
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = Policy;
        response.Headers.CacheControl = "private, no-store";
    }

    /// <summary>The answer of the API: the content with the headers of <see cref="Prepare"/>.</summary>
    public static IResult Result(HttpContext context, FileContent file)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(file);
        Prepare(context.Response, file);
        return Results.Stream(file.Content, file.ContentType);
    }
}
