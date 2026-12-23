using System.Net;

namespace MatBiz.Host.Connections;

/// <summary>
/// Every answer of a MatCloud passes here before MatPlatform's <c>MatCloudConnection</c> reads it (C-04). The address was typed by a person and may
/// lead anywhere, so an answer is read completely within the time limit and up to <see cref="MaxBytes"/>; only the bytes of a downloaded backup are left
/// alone (they are streamed). The words of a refused sign-in are thrown away: only its status counts, they can reach no page, no log line and no
/// exception. The words of a refused mail or backup stay for <see cref="MatCloudAccount"/>, which quotes them (C-05). Whoever listens
/// (<see cref="CloudAnswer"/>) learns the status, that nobody answered, and whether a mail had begun to go out.
/// <para>
/// The time limit is here because MatPlatform has one for every question: a question somebody waits for on a page is given up after
/// <paramref name="limit"/>, handing over a mail (<c>MatCloudOptions.RequestTimeout</c>) or a backup (<c>BackupTimeout</c>) may take longer.
/// </para>
/// </summary>
/// <param name="limit">The longest time of every question but those two.</param>
internal sealed class CloudAnswers(TimeSpan limit) : DelegatingHandler
{
    /// <summary>The largest answer that is read: the ones of the sign-in and the account are a few hundred bytes, a list of backups some kilobytes.</summary>
    public const int MaxBytes = 1024 * 1024;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        var isMail = path.EndsWith("/api/v1/mail/send", StringComparison.Ordinal);
        var isBackup = path.Contains("/api/v1/backups/", StringComparison.Ordinal) && request.Method != HttpMethod.Delete;
        var listener = CloudAnswer.Current;
        listener?.Ask(request.Headers.Authorization?.Parameter is { Length: > 0 } key ? key : null);
        if (isMail && listener is not null && request.Content is { } content)
        {
            request.Content = new Watched(content, listener);
        }

        if (isBackup && request.Method == HttpMethod.Put)
        {
            // MatCloud refuses a backup (507, 401, 403) before it reads it and then hangs up: without this the answer is lost while the bytes go out
            request.Headers.ExpectContinue = true;
        }

        using var time = isMail || isBackup ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        time?.CancelAfter(limit);
        var ct = time?.Token ?? cancellationToken;
        var response = await base.SendAsync(request, ct);
        try
        {
            if (!response.IsSuccessStatusCode && (path.Contains("/api/v1/devices/", StringComparison.Ordinal) || path.EndsWith("/api/v1/account", StringComparison.Ordinal)))
            {
                response.Content.Dispose();
                response.Content = new ByteArrayContent([]);
            }
            else if (!(isBackup && request.Method == HttpMethod.Get && response.IsSuccessStatusCode))
            {
                await response.Content.LoadIntoBufferAsync(MaxBytes, ct);
            }
        }
        catch
        {
            response.Dispose();
            throw;
        }

        listener?.Note(response.StatusCode, response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true);
        return response;
    }

    /// <summary>The content of a question that tells when it begins to go out.</summary>
    private sealed class Watched : HttpContent
    {
        private readonly HttpContent _content;
        private readonly CloudAnswer _listener;

        public Watched(HttpContent content, CloudAnswer listener)
        {
            _content = content;
            _listener = listener;
            foreach (var (name, values) in content.Headers)
            {
                Headers.TryAddWithoutValidation(name, values);
            }
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            _listener.HandOver();
            return _content.CopyToAsync(stream, context, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _content.Headers.ContentLength ?? 0;
            return _content.Headers.ContentLength is not null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _content.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
