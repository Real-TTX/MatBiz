using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MatBiz.Contracts.Archive;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// <see cref="IPaperArchive"/> over the API of MatPaper (<c>/api/v1</c>, its docs/API.md). The key goes into the header and nowhere else: the client follows no redirect and
/// logs nothing itself (<see cref="ArchiveServices"/>), and the log gets only the kind of trouble.
/// </summary>
internal sealed class PaperClient(IHttpClientFactory clients, TimeProvider clock, ILogger<PaperClient> logger) : IPaperArchive
{
    /// <summary>The name of the HTTP client.</summary>
    public const string HttpClientName = "MatBiz.Paper";

    /// <summary>The most bytes of an answer that is no file.</summary>
    public const int MaxAnswerBytes = 16 * 1024 * 1024;

    /// <summary>The most documents MatPaper gives at once.</summary>
    public const int PageSize = 500;

    /// <summary>More pages than that are no list of receipts.</summary>
    private const int MaxPages = 200;

    /// <summary>The most names or locations that are remembered.</summary>
    private const int MaxNames = 200;

    /// <summary>How long a page waits for a short question.</summary>
    private static readonly TimeSpan ShortTime = TimeSpan.FromSeconds(10);

    /// <summary>How long a page of the list may take.</summary>
    private static readonly TimeSpan ListTime = TimeSpan.FromSeconds(60);

    /// <summary>How long a file may take; well below <see cref="ArchiveService.Lease"/>, so nobody else sends the same one meanwhile.</summary>
    internal static readonly TimeSpan FileTime = TimeSpan.FromMinutes(3);

    public Task<PaperMe> MeAsync(PaperTarget target, CancellationToken ct = default) => JsonAsync(target, HttpMethod.Get, "me", null, ShortTime, root =>
    {
        var person = Text(root, "displayName", 100, target) ?? Text(root, "username", 100, target);

        // without the two values nobody knows what the key may: that is no MatPaper
        return root.TryGetProperty("canWrite", out var write) && write.ValueKind is JsonValueKind.True or JsonValueKind.False && person is not null
            ? new PaperMe(person, Text(root, "keyName", 100, target), root.GetProperty("canWrite").GetBoolean(), Flag(root, "isAdmin"))
            : throw new JsonException();
    }, ct);

    public Task<IReadOnlyList<PaperLocationDto>> LocationsAsync(PaperTarget target, CancellationToken ct = default) =>
        JsonAsync<IReadOnlyList<PaperLocationDto>>(target, HttpMethod.Get, "storage-locations", null, ShortTime, root =>
            [.. root.EnumerateArray().Where(l => Text(l, "name", 100, target) is not null).Take(MaxNames).Select(l => new PaperLocationDto(l.GetProperty("id").GetInt64(), Text(l, "name", 100, target)!))], ct);

    public Task<IReadOnlyList<string>> TypesAsync(PaperTarget target, CancellationToken ct = default) =>
        JsonAsync<IReadOnlyList<string>>(target, HttpMethod.Get, "document-types", null, ShortTime, root =>
            [.. root.EnumerateArray().Select(t => Text(t, "name", PaperSettings.NameLength, target)).OfType<string>().Take(MaxNames)], ct);

    public async Task<PaperUploadResult> UploadAsync(PaperTarget target, PaperUpload upload, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(upload.Content);
        file.Headers.ContentType = new MediaTypeHeaderValue(upload.ContentType);
        form.Add(file, "file", upload.FileName);
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                form.Add(new StringContent(value), name);
            }
        }

        Add("title", upload.Title);
        Add("correspondent", upload.Correspondent);
        Add("type", upload.Type);
        Add("tag", upload.Tag);
        Add("storageLocation", upload.StorageLocation?.ToString(CultureInfo.InvariantCulture));
        Add("isCommon", upload.Common ? "true" : "false");
        Add("createNames", "true");
        return await JsonAsync(target, HttpMethod.Post, "documents", form, FileTime, root => Uploaded(root, target), ct);
    }

    public async Task<IReadOnlyList<PaperDocument>> DocumentsAsync(PaperTarget target, string tag, string? type, CancellationToken ct = default)
    {
        // oldest first: a new document comes near the end and moves few pages; a list that moved is read again
        var query = $"documents?tagMatch=all&review=reviewed&sort=oldest&pageSize={PageSize}&tag={Uri.EscapeDataString(tag)}"
            + (string.IsNullOrWhiteSpace(type) ? string.Empty : "&type=" + Uri.EscapeDataString(type));
        var start = clock.GetTimestamp();
        for (var round = 1; ; round++)
        {
            if (await ListAsync(target, query, start, ct) is { } list)
            {
                return list;
            }

            if (round == 2)
            {
                throw Problem(PaperProblem.Moved, "the list changed");
            }
        }
    }

    public async Task<PaperFile> FileAsync(PaperTarget target, long id, bool xml, long maxBytes, CancellationToken ct = default)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"documents/{id}/{(xml ? "xml" : "file")}");
        return await SendAsync(target, HttpMethod.Get, path, null, FileTime, async (answer, limit) =>
        {
            if (answer.Content.Headers.ContentLength > maxBytes)
            {
                throw Problem(PaperProblem.TooLarge, "the file");
            }

            await using var stream = await answer.Content.ReadAsStreamAsync(limit);
            using var content = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit)) > 0)
            {
                if (content.Length + read > maxBytes)
                {
                    throw Problem(PaperProblem.TooLarge, "the file");
                }

                content.Write(buffer, 0, read);
            }

            if (answer.Content.Headers.ContentLength is { } wanted && wanted != content.Length)
            {
                throw Problem(PaperProblem.Unreachable, "half a file");
            }

            var disposition = answer.Content.Headers.ContentDisposition;
            return new PaperFile((disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"') ?? string.Empty, content.ToArray());
        }, ct);
    }

    /// <summary>All pages; null when what came together is not the whole list.</summary>
    private async Task<IReadOnlyList<PaperDocument>?> ListAsync(PaperTarget target, string query, long start, CancellationToken ct)
    {
        var found = new Dictionary<long, PaperDocument>();
        int? total = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            if (clock.GetElapsedTime(start) >= PaperPatience.Budget)
            {
                // every page has its own time, but there may be many: whoever answers that slowly holds up the others
                throw Problem(PaperProblem.Unreachable, "the list takes too long");
            }

            var (items, count) = await JsonAsync(target, HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"{query}&page={page}"), null, ListTime,
                root => Page(root, target), ct);
            if (total is { } before && before != count)
            {
                return null;
            }

            total = count;
            foreach (var item in items)
            {
                found[item.Id] = item;
            }

            if (items.Count == 0 || found.Count >= count)
            {
                break;
            }
        }

        return found.Count == total ? [.. found.Values.OrderBy(d => d.Id)] : null;
    }

    /// <summary>One page. More documents than were asked for, or more than there can be, come from no MatPaper: they are refused before anything of them is kept.</summary>
    private static (List<PaperDocument> Items, int Total) Page(JsonElement root, PaperTarget target)
    {
        var items = root.GetProperty("items");
        var total = root.GetProperty("total").GetInt32();
        return items.GetArrayLength() <= PageSize && total is >= 0 and <= MaxPages * PageSize
            ? ([.. items.EnumerateArray().Select(i => Document(i, target))], total)
            : throw new JsonException();
    }

    private static PaperUploadResult Uploaded(JsonElement root, PaperTarget target)
    {
        if (root.GetProperty("documents").EnumerateArray().Select(d => (JsonElement?)d).FirstOrDefault() is { } first)
        {
            long? id = first.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt64() : null;
            var status = first.GetProperty("status").GetString();
            return status switch
            {
                PaperUploadResult.Created or PaperUploadResult.Duplicate => new PaperUploadResult(status, id ?? throw new JsonException()),
                PaperUploadResult.Blocked or PaperUploadResult.NoStorage => new PaperUploadResult(status, null),
                _ => throw new JsonException(),
            };
        }

        return root.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.Array && failed.GetArrayLength() > 0
            ? new PaperUploadResult(PaperUploadResult.Failed, null, PaperWords.Clean(failed[0].GetString(), PaperWords.MaxSentence, target.Key))
            : throw new JsonException();
    }

    private static PaperDocument Document(JsonElement item, PaperTarget target)
    {
        var id = item.GetProperty("id").GetInt64();
        var fileName = Text(item, "fileName", 200, target);
        var date = Day(item, "date");
        var correspondent = item.TryGetProperty("correspondent", out var from) && from.ValueKind == JsonValueKind.Object ? Text(from, "name", PaperReceipt.NameLength, target) : null;
        var facts = new ReceiptFactsDto { Date = date, Correspondent = correspondent };
        var hasXml = false;
        if (item.TryGetProperty("invoice", out var invoice) && invoice.ValueKind == JsonValueKind.Object)
        {
            hasXml = Flag(invoice, "hasXml");
            facts = facts with
            {
                Number = Text(invoice, "number", PaperReceipt.NameLength, target),
                DueDate = Day(invoice, "dueDate"),
                Net = Amount(invoice, "net"),
                Tax = Amount(invoice, "tax"),
                Gross = Amount(invoice, "gross"),
                Currency = Text(invoice, "currency", 3, target),
                SellerVatId = Text(invoice, "sellerVatId", 40, target),
                SellerIban = Text(invoice, "sellerIban", 40, target),
                IsEInvoice = Flag(invoice, "fromEInvoice"),
            };
        }

        var hash = Text(item, "contentHash", 64, target)?.ToLowerInvariant();
        return new PaperDocument(id, Text(item, "title", PaperReceipt.TitleLength, target) ?? fileName ?? id.ToString(CultureInfo.InvariantCulture), Moment(item.GetProperty("modified")))
        {
            FileName = fileName,
            ContentHash = hash,
            HasXml = hasXml,

            // only without a hash: a known document that is read once more is as good as before; and nobody knows whether a "deferred" one is ever read
            IsUnread = hash is null && Text(item, "processing", 20, target) is "queued" or "running",
            Facts = facts,
        };
    }

    private static string? Text(JsonElement item, string name, int length, PaperTarget target) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? PaperWords.Clean(value.GetString(), length, target.Key) : null;

    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static decimal? Amount(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var amount) && Math.Abs(amount) < 1_000_000_000_000m
            ? Math.Round(amount, 2, MidpointRounding.AwayFromZero) : null;

    private static DateOnly? Day(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: >= 10 } text
        && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>A moment as the database keeps it (microseconds): a finer one would look newer on every run.</summary>
    private static DateTime Moment(JsonElement value)
    {
        var moment = DateTime.Parse(value.GetString() ?? throw new JsonException(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        return moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    // ------------------------------------------------------------------------------------------------------------- the way there

    private Task<T> JsonAsync<T>(PaperTarget target, HttpMethod method, string path, HttpContent? content, TimeSpan time, Func<JsonElement, T> read, CancellationToken ct) =>
        SendAsync(target, method, path, content, time, async (answer, limit) =>
        {
            await answer.Content.LoadIntoBufferAsync(MaxAnswerBytes, limit);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(limit), new JsonDocumentOptions { MaxDepth = 32 });
            return read(json.RootElement);
        }, ct);

    private async Task<T> SendAsync<T>(
        PaperTarget target, HttpMethod method, string path, HttpContent? content, TimeSpan time, Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(time);
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var message = new HttpRequestMessage(method, new Uri(target.Address + "/api/v1/" + path)) { Content = content };
            message.Headers.UserAgent.ParseAdd("MatBiz");
            message.Headers.Accept.ParseAdd("*/*");
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", target.Key);
            using var answer = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            return answer.IsSuccessStatusCode ? await read(answer, limit.Token) : throw await RefusalAsync(answer, target, limit.Token);
        }
        catch (HttpRequestException ex)
        {
            throw Problem(ex.HttpRequestError switch
            {
                HttpRequestError.SecureConnectionError => PaperProblem.Certificate,

                // an answer that does not end, or none of HTTP: something else listens there
                HttpRequestError.ConfigurationLimitExceeded or HttpRequestError.InvalidResponse => PaperProblem.NoPaper,
                _ => PaperProblem.Unreachable,
            }, ex.HttpRequestError.ToString());
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw Problem(PaperProblem.Unreachable, ex.GetType().Name);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException or OverflowException)
        {
            throw Problem(PaperProblem.NoPaper, ex.GetType().Name);
        }
    }

    private async Task<PaperException> RefusalAsync(HttpResponseMessage answer, PaperTarget target, CancellationToken ct)
    {
        var problem = answer.StatusCode switch
        {
            HttpStatusCode.Unauthorized => PaperProblem.KeyRefused,
            HttpStatusCode.Forbidden => PaperProblem.NotAllowed,
            HttpStatusCode.NotFound => PaperProblem.NotThere,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => PaperProblem.Unreachable,
            HttpStatusCode.RequestEntityTooLarge => PaperProblem.TooLarge,
            HttpStatusCode.TooManyRequests => PaperProblem.TooMany,
            >= HttpStatusCode.InternalServerError => PaperProblem.Busy,
            HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity => PaperProblem.Invalid,
            _ => PaperProblem.NoPaper,
        };
        var (field, words) = await WordsAsync(answer, target, ct);
        if (problem == PaperProblem.NotThere && field == "xml")
        {
            // the document is there: a sentence of ours says what is missing, better than theirs
            return Problem(PaperProblem.XmlMissing, "404");
        }

        if (words is null && problem is PaperProblem.NotAllowed or PaperProblem.Invalid)
        {
            // a refusal MatPaper does not explain comes from something else on the way (a proxy): it may pass
            problem = PaperProblem.NoPaper;
        }

        return Problem(problem, ((int)answer.StatusCode).ToString(CultureInfo.InvariantCulture), words, field);
    }

    /// <summary>MatPaper's own sentence: <c>{"errors": {"tag": "There is no tag …"}}</c>.</summary>
    private static async Task<(string? Field, string? Words)> WordsAsync(HttpResponseMessage answer, PaperTarget target, CancellationToken ct)
    {
        try
        {
            await answer.Content.LoadIntoBufferAsync(64 * 1024, ct);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(ct), new JsonDocumentOptions { MaxDepth = 8 });
            foreach (var error in json.RootElement.GetProperty("errors").EnumerateObject())
            {
                var text = error.Value.ValueKind == JsonValueKind.Array && error.Value.GetArrayLength() > 0 ? error.Value[0] : error.Value;
                if (text.ValueKind == JsonValueKind.String && PaperWords.Clean(text.GetString(), PaperWords.MaxSentence, target.Key) is { } words)
                {
                    return (error.Name.Length is > 0 and <= 40 ? error.Name : null, words);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or HttpRequestException)
        {
            // no error of MatPaper: only the status counts
        }

        return (null, null);
    }

    /// <summary>Never the message of an exception: it may have words of the other side in it.</summary>
    private PaperException Problem(PaperProblem problem, string why, string? words = null, string? field = null)
    {
        logger.LogWarning("MatPaper gave no answer to use: {Problem} ({Why}).", problem, why);
        return new PaperException(problem, words, field);
    }
}
