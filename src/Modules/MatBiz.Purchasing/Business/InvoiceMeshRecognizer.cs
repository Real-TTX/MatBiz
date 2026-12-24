using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.Logging;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// Reads invoices without the data of an e-invoice with InvoiceMesh (optional, W-04): address and key are settings of the company. The file goes to
/// <c>POST api/v1/invoices</c>, InvoiceMesh works on it in the background, then <c>…/extracted</c> has what it read in the terms of EN 16931 and
/// <c>…/report</c> what it thinks of it. <c>…/normalized</c> is not asked: it has the form the user of InvoiceMesh gave it.
/// The address is typed by an administrator: no redirect, no cookies, an answer in time and of a size, and nothing of the answer in the log.
/// </summary>
internal sealed class InvoiceMeshRecognizer(PurchasingContext context, IHttpClientFactory clients, ILogger<InvoiceMeshRecognizer> logger) : IInvoiceRecognizer
{
    public const string HttpClientName = "purchasing.invoicemesh";

    public const string UserAgent = "MatBiz";

    /// <summary>The longest time one question takes.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The most bytes of an answer that are read.</summary>
    public const int MaxAnswerBytes = 8 * 1024 * 1024;

    /// <summary>The kinds of files it is asked about.</summary>
    private static readonly HashSet<string> Types = new(StringComparer.Ordinal) { "application/pdf", "image/png", "image/jpeg", "image/tiff" };

    public int Order => 10;

    /// <summary>The longest time a person waits for all of it.</summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The time between two questions whether it is through.</summary>
    internal TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(700);

    public async Task<RecognizedInvoice?> RecognizeAsync(RecognizerFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (AddressOf(context.Settings.Get(PurchasingModule.RecognizerUrlKey)) is not { } address
            || context.Settings.Get(PurchasingModule.RecognizerKeyKey)?.Trim() is not { Length: > 0 } key
            || !Types.Contains(file.ContentType))
        {
            return null;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
            return await AskAsync(client, address, file, limit.Token);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or IOException or JsonException or FormatException or InvalidOperationException)
        {
            // never the message: it may have the address with it, and a wrong key would be a line in a log
            logger.LogWarning("InvoiceMesh did not answer ({Error}).", e is HttpRequestException { StatusCode: { } status } ? ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture) : e.GetType().Name);
            return new RecognizedInvoice { Failed = true };
        }
    }

    /// <summary>The address without a slash at its end; null for none or one that is no plain address of the web.</summary>
    internal static string? AddressOf(string? typed) =>
        typed?.Trim() is { Length: > 0 } text
        && Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0
            ? uri.AbsoluteUri.TrimEnd('/')
            : null;

    private async Task<RecognizedInvoice> AskAsync(HttpClient client, string address, RecognizerFile file, CancellationToken ct)
    {
        if (await SendAsync(client, address, file, ct) is not { } id)
        {
            // it answered and does not take such a file
            return new RecognizedInvoice();
        }

        var document = $"{address}/api/v1/invoices/{id.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        while (true)
        {
            using var state = await JsonAsync(client, document, ct) ?? throw new JsonException();
            var status = state.RootElement.TryGetProperty("summary", out var summary) ? InvoiceMeshAnswer.Text(summary, "processingStatus", 40) : null;
            if (status is "processed" or "failed")
            {
                break;
            }

            if (status is not ("queued" or "processing"))
            {
                throw new JsonException();
            }

            await Task.Delay(Pause, ct);
        }

        using var extracted = await JsonAsync(client, document + "/extracted", ct);
        var read = extracted is null ? null : InvoiceMeshAnswer.Read(extracted.RootElement);
        return await ReportAsync(client, document, ct) is { } report
            ? new RecognizedInvoice { Read = read, Report = report, ReportName = Text.In(context.Actor.Language, "purchasing.Checks.Report") + ".txt" }
            : new RecognizedInvoice { Read = read };
    }

    /// <summary>Hands the file over; the number it has there, null when InvoiceMesh does not take it.</summary>
    private static async Task<long?> SendAsync(HttpClient client, string address, RecognizerFile file, CancellationToken ct)
    {
        using var content = new ReadOnlyMemoryContent(file.Content);
        content.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
        using var form = new MultipartFormDataContent { { content, "file", file.Name } };
        using var answer = await client.PostAsync(new Uri(address + "/api/v1/invoices"), form, ct);
        if (answer.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            return null;
        }

        using var json = await JsonOfAsync(answer, ct);
        return json.RootElement.TryGetProperty("documents", out var documents) && documents.ValueKind == JsonValueKind.Array && documents.GetArrayLength() > 0
            && documents[0].TryGetProperty("id", out var id) && id.TryGetInt64(out var number)
                ? number
                : throw new JsonException();
    }

    /// <summary>The report as a text; a report that cannot be had takes nothing from what was read.</summary>
    private async Task<byte[]?> ReportAsync(HttpClient client, string document, CancellationToken ct)
    {
        try
        {
            using var report = await JsonAsync(client, document + "/report", ct);
            return report is null || InvoiceMeshAnswer.Report(report.RootElement, context.Actor.Language) is not { } text
                ? null
                : [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            logger.LogInformation("InvoiceMesh gave no report ({Error}).", e.GetType().Name);
            return null;
        }
    }

    /// <summary>The answer to a question; null when there is nothing yet (409).</summary>
    private static async Task<JsonDocument?> JsonAsync(HttpClient client, string address, CancellationToken ct)
    {
        using var answer = await client.GetAsync(new Uri(address), ct);
        return answer.StatusCode == HttpStatusCode.Conflict ? null : await JsonOfAsync(answer, ct);
    }

    private static async Task<JsonDocument> JsonOfAsync(HttpResponseMessage answer, CancellationToken ct)
    {
        // a redirect is not followed and no success either
        answer.EnsureSuccessStatusCode();
        await using var stream = await answer.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 32 }, ct);
    }
}
