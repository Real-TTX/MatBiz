namespace MatBiz.Host.Connections;

/// <summary>
/// Every answer of a MatCloud passes here before MatPlatform's <c>MatCloudConnection</c> reads it (C-04). The address was typed by a person and may
/// lead anywhere, so an answer of the sign-in or the account is read completely within the time limit and up to <see cref="MaxBytes"/>, and the
/// words of a refusal are thrown away: only its status counts, they can reach no page, no log line and no exception. Whoever listens
/// (<see cref="CloudAnswer"/>) learns that status, or that nobody answered. Uploads and downloads of backups are left alone (they are streamed), and
/// so are the refusals of the other routes (C-05 decides about them).
/// </summary>
internal sealed class CloudAnswers : DelegatingHandler
{
    /// <summary>The largest answer that is read: the ones of the sign-in and the account are a few hundred bytes, a list of backups some kilobytes.</summary>
    public const int MaxBytes = 1024 * 1024;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var listener = CloudAnswer.Current;
        listener?.Ask(withKey: !string.IsNullOrEmpty(request.Headers.Authorization?.Parameter));
        var response = await ReadAsync(request, cancellationToken);
        listener?.Note(response.StatusCode);
        return response;
    }

    private async Task<HttpResponseMessage> ReadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        if (path.Contains("/api/v1/backups/", StringComparison.Ordinal))
        {
            return response;
        }

        if (!response.IsSuccessStatusCode && (path.Contains("/api/v1/devices/", StringComparison.Ordinal) || path.EndsWith("/api/v1/account", StringComparison.Ordinal)))
        {
            response.Content.Dispose();
            response.Content = new ByteArrayContent([]);
            return response;
        }

        try
        {
            await response.Content.LoadIntoBufferAsync(MaxBytes, cancellationToken);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}
