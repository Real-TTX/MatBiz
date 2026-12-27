using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Settings;
using MatPlatform;

namespace MatBiz.Host.Connections.Ai;

/// <summary>
/// <see cref="IAiGateway"/> of the standalone MatBiz (C-06): the capability <c>ai.openai</c> of the platform (<c>MATAI_URL</c>, <c>MATAI_KEY</c>, <c>MATAI_MODEL</c>), else
/// what an administrator entered (<see cref="AiSettings"/>). As soon as <c>MATAI_URL</c> is set the environment decides: without a key it is asked without one, and with an
/// address that is none nobody is asked. What was entered here before never gets a question then. One question is one <c>POST {address}/chat/completions</c>, the whole answer within the time and up to a
/// size. The key goes into the header and nowhere else: the log gets only the kind of trouble, and an answer that repeats the key loses it here.
/// </summary>
internal sealed class MatAiGateway(IHttpClientFactory clients, IConfiguration configuration, IKernelSettings settings, ILogger<MatAiGateway> logger) : IAiGateway
{
    /// <summary>The name of the HTTP client (<see cref="HostConnectionServices"/> sets its limits).</summary>
    public const string HttpClientName = "MatBiz.Ai";

    /// <summary>The most bytes of an answer.</summary>
    public const int MaxAnswerBytes = 2 * 1024 * 1024;

    /// <summary>What for: MatAi counts by it.</summary>
    private const string TagHeader = "X-MatAi-Tags";

    /// <summary>A key shorter than that would be found in ordinary words.</summary>
    private const int ShortestKey = 8;

    /// <summary>One warning for the process: the menu asks on every page.</summary>
    private static int _warned;

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(TargetNow() is not null);

    public Task<AiService?> ServiceAsync(CancellationToken ct = default) =>
        Task.FromResult(TargetNow() is { } target ? new AiService(CloudAddress.Host(target.Address), target.Model, target.IsFixed) : null);

    public Task<bool> IsFixedAsync(CancellationToken ct = default) => Task.FromResult(Variable(MatCapabilities.Url) is not null);

    public async Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TargetNow() is not { } target)
        {
            throw new AiException(AiProblem.NotConnected);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(request.Timeout);
        try
        {
            return await AskAsync(target, request, limit.Token);
        }
        catch (Refusal refusal)
        {
            throw Problem(refusal.Problem, ((int)refusal.Status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (HttpRequestException ex)
        {
            throw Problem(ex.HttpRequestError switch
            {
                HttpRequestError.SecureConnectionError => AiProblem.Certificate,

                // an answer that does not end, or none of HTTP: something else listens there
                HttpRequestError.ConfigurationLimitExceeded or HttpRequestError.InvalidResponse => AiProblem.Unusable,
                _ => AiProblem.Unreachable,
            }, ex.HttpRequestError.ToString());
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw Problem(AiProblem.Unreachable, ex.GetType().Name);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or DecoderFallbackException)
        {
            throw Problem(AiProblem.Unusable, ex.GetType().Name);
        }
    }

    /// <summary>Never the message of the exception: it may have words of the other side in it.</summary>
    private AiException Problem(AiProblem problem, string why)
    {
        logger.LogWarning("The language model gave no answer: {Problem} ({Why}).", problem, why);
        return new AiException(problem);
    }

    /// <summary>What the environment says for a value of the capability; null for nothing.</summary>
    private string? Variable(string value) =>
        configuration[MatCapabilities.Of(MatCapabilities.AiOpenAi).Values.First(v => v.Key == value).Variable]?.Trim() is { Length: > 0 } text ? text : null;

    private Target? TargetNow()
    {
        // not MatBindings: a capability that lacks one of its values is not bound there, and the question would go to the server entered here
        if (Variable(MatCapabilities.Url) is { } wanted)
        {
            if (AiSettings.AddressOf(wanted) is { } fixedAddress)
            {
                return new Target(fixedAddress, Variable(MatCapabilities.Key), Variable("model") ?? AiRequest.DefaultModel, isFixed: true);
            }

            if (Interlocked.Exchange(ref _warned, 1) == 0)
            {
                logger.LogWarning("MATAI_URL is no address with http:// or https://: the assistant is not connected.");
            }

            return null;
        }

        return AiSettings.AddressOf(settings.Get(AiSettings.Address)) is { } address
            ? new Target(address, settings.Get(AiSettings.Key), settings.Get(AiSettings.Model) is { Length: > 0 } model ? model : AiRequest.DefaultModel, isFixed: false)
            : null;
    }

    private async Task<AiResponse> AskAsync(Target target, AiRequest request, CancellationToken ct)
    {
        var model = request.Model is { Length: > 0 } wanted ? wanted : target.Model;
        using var client = clients.CreateClient(HttpClientName);
        var answer = await SendAsync(client, target, request, Body(request, model, plain: false), ct);
        if (answer.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
        {
            // not every model takes a form of the answer, and newer ones call the limit another name: once more without both
            answer.Dispose();
            answer = await SendAsync(client, target, request, Body(request, model, plain: true), ct);
        }

        using (answer)
        {
            if (!answer.IsSuccessStatusCode)
            {
                throw new Refusal(answer.StatusCode);
            }

            using var json = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(ct), new JsonDocumentOptions { MaxDepth = 32 });
            return Read(json.RootElement, target, model);
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Target target, AiRequest request, byte[] body, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(target.Address + "/chat/completions")) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.UserAgent.ParseAdd("MatBiz");
        if (target.Key is { Length: > 0 } key)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        if (request.Tag is { Length: > 0 } tag)
        {
            message.Headers.TryAddWithoutValidation(TagHeader, new string([.. tag.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(60)]));
        }

        return await client.SendAsync(message, ct);
    }

    private static byte[] Body(AiRequest request, string model, bool plain)
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = request.System });
        foreach (var message in request.Messages)
        {
            JsonNode content = message.Images is not { Count: > 0 } images
                ? JsonValue.Create(message.Text)
                : new JsonArray(
                [
                    new JsonObject { ["type"] = "text", ["text"] = message.Text },
                    .. images.Select(i => new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = $"data:{i.ContentType};base64,{Convert.ToBase64String(i.Content.Span)}" },
                    }),
                ]);
            messages.Add((JsonNode)new JsonObject { ["role"] = "user", ["content"] = content });
        }

        var body = new JsonObject { ["model"] = model, ["messages"] = messages, [plain ? "max_completion_tokens" : "max_tokens"] = request.MaxTokens, ["stream"] = false };
        if (request.Json && !plain)
        {
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        }

        return Encoding.UTF8.GetBytes(body.ToJsonString());
    }

    private static AiResponse Read(JsonElement root, Target target, string asked)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0
            || choices[0] is not { ValueKind: JsonValueKind.Object } choice || !choice.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException();
        }

        var text = message.TryGetProperty("content", out var content) ? TextOf(content) : string.Empty;
        var truncated = choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String && reason.GetString() == "length";
        if (string.IsNullOrWhiteSpace(text) && !truncated)
        {
            throw new JsonException();
        }

        var usage = root.TryGetProperty("usage", out var used) && used.ValueKind == JsonValueKind.Object ? used : default;
        var model = root.TryGetProperty("model", out var name) && name.ValueKind == JsonValueKind.String ? CloudAddress.Name(name.GetString()) : null;
        return new AiResponse(target.Without(text), target.Without(model ?? asked), Count(usage, "prompt_tokens"), Count(usage, "completion_tokens")) { Truncated = truncated };
    }

    /// <summary>The text of a message: a text, or a list of parts.</summary>
    private static string TextOf(JsonElement content) => content.ValueKind switch
    {
        JsonValueKind.String => content.GetString() ?? string.Empty,
        JsonValueKind.Array => string.Concat(content.EnumerateArray()
            .Where(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
            .Select(p => p.GetProperty("text").GetString())),
        _ => string.Empty,
    };

    private static int Count(JsonElement usage, string name) =>
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? Math.Max(0, count) : 0;

    /// <summary>Where a question goes.</summary>
    private sealed class Target(string address, string? key, string model, bool isFixed)
    {
        public string Address { get; } = address;

        public string? Key { get; } = key;

        public string Model { get; } = model;

        public bool IsFixed { get; } = isFixed;

        /// <summary><paramref name="text"/> without the key, should the other side repeat it.</summary>
        public string Without(string text) => Key is { Length: >= ShortestKey } key ? text.Replace(key, "***", StringComparison.Ordinal) : text;
    }

    /// <summary>The service answered with an error; its words are not read.</summary>
    [SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "It never leaves this class.")]
    private sealed class Refusal(HttpStatusCode status) : Exception
    {
        public HttpStatusCode Status { get; } = status;

        public AiProblem Problem => Status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiProblem.Refused,
            HttpStatusCode.TooManyRequests => AiProblem.TooMany,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => AiProblem.Unreachable,
            >= HttpStatusCode.InternalServerError => AiProblem.Busy,
            _ => AiProblem.Unusable,
        };
    }
}
