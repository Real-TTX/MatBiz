using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Tasks;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// <see cref="ITaskBoard"/> over HTTP. The key goes into the header and nowhere else: the client follows no redirect and logs nothing itself (<see cref="TaskServices"/>), and
/// the log gets only the kind of trouble. A 401 or 404 counts only with MatDo's own body: a proxy in front of a MatDo that is down answers the same numbers, and nobody
/// must connect again or lose a task because of it.
/// </summary>
internal sealed class MatDoClient(IHttpClientFactory clients, ILogger<MatDoClient> logger) : ITaskBoard
{
    /// <summary>The name of the HTTP client.</summary>
    public const string HttpClientName = "MatBiz.Do";

    /// <summary>The kind of app MatDo notes for the device.</summary>
    public const string ClientName = "matbiz";

    /// <summary>The most bytes of an answer; the list of the projects comes with every open task.</summary>
    public const int MaxAnswerBytes = 32 * 1024 * 1024;

    /// <summary>The longest wait MatDo can ask for.</summary>
    internal static readonly TimeSpan LongestPause = TimeSpan.FromHours(1);

    private const int MaxProjects = 500;

    private static readonly TimeSpan ShortTime = TimeSpan.FromSeconds(15);

    /// <summary>For the list when somebody chose from it; a page that is only drawn waits no longer than for any other call.</summary>
    private static readonly TimeSpan ListTime = TimeSpan.FromSeconds(60);

    public Task<TaskSignIn> StartSignInAsync(string address, string deviceName, CancellationToken ct = default) =>
        SendAsync(address, null, HttpMethod.Post, "device/start", new JsonObject { ["client"] = ClientName, ["deviceName"] = deviceName }, ShortTime, (_, root) =>
        {
            var url = root.GetProperty("verificationUrl").GetString();
            var code = TaskWords.Clean(root.GetProperty("userCode").GetString(), 20);
            var device = root.GetProperty("deviceCode").GetString();

            // the address goes into a link of the page
            return code is not null && device is { Length: > 0 and <= 500 } && url is { Length: <= 1000 }
                && Uri.TryCreate(url, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp)
                ? new TaskSignIn(device, code, page.AbsoluteUri, Seconds(root, "interval", 3, 2, 60), Seconds(root, "expiresIn", 600, 30, 3600))
                : throw new JsonException();
        }, ct);

    public async Task<TaskSignInAnswer> PollAsync(string address, string deviceCode, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync(address, deviceCode, HttpMethod.Post, "device/poll", new JsonObject { ["deviceCode"] = deviceCode }, ShortTime, (_, root) =>
                root.GetProperty("token").GetString() is { Length: > 0 and <= 500 } token && token.All(c => c is >= '!' and <= '~')
                    ? new TaskSignInAnswer(TaskSignInResult.Granted, token) : throw new JsonException(), ct, bearer: false);
        }
        catch (TaskBoardException ex) when (ex.Wrong is "authorization_pending" or "access_denied" or "expired_token")
        {
            return new TaskSignInAnswer(ex.Wrong switch { "access_denied" => TaskSignInResult.Denied, "expired_token" => TaskSignInResult.Expired, _ => TaskSignInResult.Pending });
        }
    }

    public Task<TaskAccount> MeAsync(TaskTarget target, CancellationToken ct = default) => SendAsync(target, HttpMethod.Get, "me", null, ShortTime, (_, root) =>
        new TaskAccount(IdOf(root), Text(root, "name", 100, target) ?? Text(root, "email", 200, target) ?? throw new JsonException()), ct);

    public async Task<string?> EnsureProjectAsync(TaskTarget target, string name, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync(target, HttpMethod.Post, "projects", new JsonObject { ["name"] = name }, ShortTime, (_, root) => IdOf(root), ct);
        }
        catch (TaskBoardException ex) when (ex is { Problem: TaskBoardProblem.Refused, Wrong: "name" })
        {
            return null;
        }
    }

    public Task<IReadOnlyList<TaskBoardProjectDto>> ProjectsAsync(TaskTarget target, bool isDrawing = false, CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TaskBoardProjectDto>>(target, HttpMethod.Get, "changes", null, isDrawing ? ShortTime : ListTime, (_, root) =>
        [
            .. root.GetProperty("projects").EnumerateArray()
                .Where(p => !Flag(p, "isInbox") && !Flag(p, "isArchived") && Text(p, "name", TaskSettings.NameLength, target) is not null)
                .Select(p => new TaskBoardProjectDto(IdOf(p), Text(p, "name", TaskSettings.NameLength, target)!, Text(p, "teamName", TaskSettings.NameLength, target)))
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Take(MaxProjects),
        ], ct);

    public async Task<bool> HasProjectAsync(TaskTarget target, string projectId, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync(target, HttpMethod.Get, $"projects/{Uri.EscapeDataString(projectId)}/members", null, ShortTime, (_, root) => root.ValueKind == JsonValueKind.Array, ct);
        }
        catch (TaskBoardException ex) when (ex.Problem == TaskBoardProblem.NotThere)
        {
            return false;
        }
    }

    public Task<TaskAnswer> CreateTaskAsync(TaskTarget target, Guid clientId, TaskPush task, CancellationToken ct = default)
    {
        var body = Body(TaskChange.All(task));
        body["clientId"] = clientId.ToString("D");
        return SendAsync(target, HttpMethod.Post, "tasks", body, ShortTime, Answer, ct);
    }

    public Task<TaskAnswer> ReadTaskAsync(TaskTarget target, string id, CancellationToken ct = default) =>
        SendAsync(target, HttpMethod.Patch, Task(id), [], ShortTime, Answer, ct);

    public Task<TaskAnswer> UpdateTaskAsync(TaskTarget target, string id, TaskChange change, CancellationToken ct = default) =>
        SendAsync(target, HttpMethod.Patch, Task(id), Body(change), ShortTime, Answer, ct);

    public Task CompleteTaskAsync(TaskTarget target, string id, CancellationToken ct = default) =>
        SendAsync(target, HttpMethod.Post, Task(id) + "/complete", null, ShortTime, Answer, ct);

    public Task ReopenTaskAsync(TaskTarget target, string id, CancellationToken ct = default) =>
        SendAsync(target, HttpMethod.Post, Task(id) + "/reopen", null, ShortTime, Answer, ct);

    public async Task DeleteTaskAsync(TaskTarget target, string id, CancellationToken ct = default)
    {
        try
        {
            await SendAsync(target, HttpMethod.Delete, Task(id), null, ShortTime, (_, _) => true, ct);
        }
        catch (TaskBoardException ex) when (ex.Problem == TaskBoardProblem.NotThere)
        {
            // deleted there already
        }
    }

    private static string Task(string id) => "tasks/" + Uri.EscapeDataString(id);

    private static JsonObject Body(TaskChange change)
    {
        var (task, body) = (change.Task, new JsonObject());
        if (change.Title)
        {
            body["content"] = task.Title;
        }

        if (change.Link)
        {
            body["description"] = change.Description;
        }

        if (change.DueDate)
        {
            body["dueDate"] = task.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (change.Priority)
        {
            body["priority"] = task.Priority;
        }

        if (change.Project)
        {
            body["projectId"] = task.ProjectId;
        }

        return body;
    }

    private static TaskAnswer Answer(HttpStatusCode status, JsonElement root) => new(IdOf(root), status == HttpStatusCode.Created, Flag(root, "isCompleted"))
    {
        // a text of people goes back as it came: not cleaned, not cut
        Description = root.TryGetProperty("description", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null,
        LastTick = root.TryGetProperty("completions", out var ticks) && ticks.ValueKind == JsonValueKind.Array
            ? ticks.EnumerateArray().Select(t => t.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.String && at.TryGetDateTimeOffset(out var moment) ? moment : (DateTimeOffset?)null).Max()
            : null,
    };

    /// <summary>An id of MatDo: a number as a text.</summary>
    private static string IdOf(JsonElement item)
    {
        var value = item.GetProperty("id");
        var id = value.ValueKind == JsonValueKind.Number ? value.GetRawText() : value.GetString();
        return id is { Length: > 0 and <= TaskLink.RemoteIdLength } && id.All(char.IsAsciiLetterOrDigit) ? id : throw new JsonException();
    }

    private static string? Text(JsonElement item, string name, int length, TaskTarget target) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? TaskWords.Clean(value.GetString(), length, target.Key) : null;

    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static TimeSpan Seconds(JsonElement item, string name, int usual, int least, int most) =>
        TimeSpan.FromSeconds(Math.Clamp(item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : usual, least, most));

    // ------------------------------------------------------------------------------------------------------------- the way there

    private Task<T> SendAsync<T>(TaskTarget target, HttpMethod method, string path, JsonObject? body, TimeSpan time, Func<HttpStatusCode, JsonElement, T> read, CancellationToken ct) =>
        SendAsync(target.Address, target.Key, method, path, body, time, read, ct);

    /// <summary>One call. <paramref name="secret"/> is what no word of the other side may carry back (the key, the device code); it is the bearer only with <paramref name="bearer"/>.</summary>
    private async Task<T> SendAsync<T>(
        string address, string? secret, HttpMethod method, string path, JsonObject? body, TimeSpan time, Func<HttpStatusCode, JsonElement, T> read, CancellationToken ct, bool bearer = true)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(time);
        var arrived = false;
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var message = new HttpRequestMessage(method, new Uri(address + "/api/apps/v1/" + path));
            if (body is not null)
            {
                message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }

            message.Headers.UserAgent.ParseAdd("MatBiz");
            message.Headers.Accept.ParseAdd("application/json");
            if (bearer && secret is not null)
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            }

            using var answer = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!answer.IsSuccessStatusCode)
            {
                throw await RefusalAsync(answer, secret, limit.Token);
            }

            arrived = true;
            if (answer.StatusCode == HttpStatusCode.NoContent)
            {
                return read(answer.StatusCode, default);
            }

            await answer.Content.LoadIntoBufferAsync(MaxAnswerBytes, limit.Token);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(limit.Token), new JsonDocumentOptions { MaxDepth = 32 });
            return read(answer.StatusCode, json.RootElement);
        }
        catch (HttpRequestException ex)
        {
            throw Problem(ex.HttpRequestError switch
            {
                HttpRequestError.SecureConnectionError => TaskBoardProblem.Certificate,

                // an answer that does not end, or none of HTTP: something else listens there
                HttpRequestError.ConfigurationLimitExceeded or HttpRequestError.InvalidResponse => TaskBoardProblem.NoMatDo,
                _ => TaskBoardProblem.Unreachable,
            }, ex.HttpRequestError.ToString(), mayHaveArrived: ex.HttpRequestError is not (HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError));
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw Problem(TaskBoardProblem.Unreachable, ex.GetType().Name, mayHaveArrived: true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or ArgumentException)
        {
            throw Problem(TaskBoardProblem.NoMatDo, ex.GetType().Name, mayHaveArrived: arrived);
        }
    }

    private async Task<TaskBoardException> RefusalAsync(HttpResponseMessage answer, string? secret, CancellationToken ct)
    {
        var (error, words, field) = await WordsAsync(answer, secret, ct);
        var status = answer.StatusCode;
        var problem = status switch
        {
            HttpStatusCode.TooManyRequests => TaskBoardProblem.TooMany,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => TaskBoardProblem.Unreachable,
            >= HttpStatusCode.InternalServerError => TaskBoardProblem.Busy,

            // without MatDo's body something else on the way answers (a proxy, a redirect): it may pass
            _ when error is null => TaskBoardProblem.NoMatDo,
            HttpStatusCode.Unauthorized => TaskBoardProblem.Unauthorized,
            HttpStatusCode.NotFound => TaskBoardProblem.NotThere,
            _ => TaskBoardProblem.Refused,
        };
        return Problem(problem, ((int)status).ToString(CultureInfo.InvariantCulture), words, field ?? error, PauseOf(answer), mayHaveArrived: status >= HttpStatusCode.InternalServerError || status == HttpStatusCode.RequestTimeout);
    }

    /// <summary>What MatDo asks to wait (seconds or a moment); MatDo itself sends nothing, a proxy in front of it may.</summary>
    private static TimeSpan? PauseOf(HttpResponseMessage answer)
    {
        var after = answer.Headers.RetryAfter;
        var pause = after?.Delta ?? (after?.Date is { } moment ? moment - (answer.Headers.Date ?? DateTimeOffset.UtcNow) : null);
        return pause is not { } wait ? null : wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > LongestPause ? LongestPause : wait;
    }

    /// <summary>MatDo's own words: <c>{ "error", "message", "field"? }</c>.</summary>
    private static async Task<(string? Error, string? Words, string? Field)> WordsAsync(HttpResponseMessage answer, string? secret, CancellationToken ct)
    {
        try
        {
            await answer.Content.LoadIntoBufferAsync(64 * 1024, ct);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(ct), new JsonDocumentOptions { MaxDepth = 8 });
            string? Of(string name, int length) =>
                json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? TaskWords.Clean(value.GetString(), length, secret) : null;
            return Of("error", 60) is { } error ? (error, Of("message", TaskWords.MaxSentence) ?? error, Of("field", 60)) : (null, null, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or HttpRequestException)
        {
            return (null, null, null);
        }
    }

    private TaskBoardException Problem(TaskBoardProblem problem, string kind, string? words = null, string? wrong = null, TimeSpan? retryAfter = null, bool mayHaveArrived = false)
    {
        if (wrong != "authorization_pending")
        {
            logger.LogInformation("MatDo did not do it: {Problem} ({Kind}).", problem, kind);
        }

        return new TaskBoardException(problem, words) { Wrong = wrong, RetryAfter = retryAfter, MayHaveArrived = mayHaveArrived };
    }
}
