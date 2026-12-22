using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MatBiz.Contracts.Devices;

namespace MatBiz.Contracts.Client;

/// <summary>
/// The client of MatBiz's client API (<c>/api/apps/v1</c>, docs/API.md) for the desktop client, a phone and other programs: no ASP.NET, trimmable.
/// It sends the key (<c>Authorization: Bearer mbz_…</c>), the company (<c>X-MatBiz-Company</c>) and, for every change, an
/// <c>Idempotency-Key</c>; an error becomes a <see cref="MatBizApiException"/>. A module brings its own calls on top of
/// <see cref="GetAsync{T}"/>, <see cref="PostAsync{T}"/>, <see cref="PutAsync{T}"/>, <see cref="DeleteAsync"/> and <see cref="GetFileAsync"/>
/// (paths relative to the API, <c>contacts/contacts</c>).
/// </summary>
public sealed class MatBizClient
{
    /// <summary>The path of the API below the address of the server.</summary>
    public const string ApiPath = "api/apps/v1/";

    private readonly HttpClient _http;
    private readonly Uri _api;

    /// <param name="http">The connection (the caller owns it).</param>
    /// <param name="server">The address of the server (<c>https://biz.example.com</c>, a path below it is kept).</param>
    /// <param name="token">The key of the device; null before the sign-in.</param>
    /// <param name="company">The company to work in; null for the person's only or last one.</param>
    public MatBizClient(HttpClient http, Uri server, string? token = null, Guid? company = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(server);
        _http = http;
        var root = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        _api = new Uri(root, ApiPath);
        Token = token;
        Company = company;
    }

    /// <summary>The key of the device (<c>mbz_…</c>) or of another program (<c>mbk_…</c>); null before the sign-in.</summary>
    public string? Token { get; set; }

    /// <summary>The company of every call; null for the person's only or last one.</summary>
    public Guid? Company { get; set; }

    // ------------------------------------------------------------------------------------------------------------- the sign-in of a device

    /// <summary><c>POST device/start</c>: asks for a code the person allows in the browser.</summary>
    public Task<DeviceStartDto> StartDeviceAsync(string client, string deviceName, string? platform = null, CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "device/start",
            JsonContent.Create(new DeviceStartInput(client, deviceName, platform), MatBizJson.Default.DeviceStartInput),
            MatBizJson.Default.DeviceStartDto,
            idempotencyKey: null,
            ct);

    /// <summary>
    /// <c>POST device/poll</c>: <see cref="DevicePollState.Pending"/> while nobody decided, <see cref="DevicePollState.Token"/> with the key
    /// once (it is put into <see cref="Token"/>), <see cref="DevicePollState.Denied"/> or <see cref="DevicePollState.Expired"/>.
    /// </summary>
    public async Task<DevicePollResult> PollDeviceAsync(string deviceCode, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Post, "device/poll", JsonContent.Create(new DevicePollInput(deviceCode), MatBizJson.Default.DevicePollInput), null);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            var token = await ReadAsync(response, MatBizJson.Default.DeviceTokenDto, ct).ConfigureAwait(false);
            Token = token.Token;
            return new DevicePollResult(DevicePollState.Token, token);
        }

        var problem = await ProblemAsync(response, ct).ConfigureAwait(false);
        return problem.Code switch
        {
            ApiCodes.AuthorizationPending => new DevicePollResult(DevicePollState.Pending),
            ApiCodes.AccessDenied => new DevicePollResult(DevicePollState.Denied),
            ApiCodes.ExpiredToken => new DevicePollResult(DevicePollState.Expired),
            _ => throw Error(response.StatusCode, problem),
        };
    }

    /// <summary><c>DELETE device</c>: the device signs itself off; the key stops working at once and <see cref="Token"/> is cleared.</summary>
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await SendAsync(HttpMethod.Delete, "device", null, ct).ConfigureAwait(false);
        Token = null;
    }

    // ------------------------------------------------------------------------------------------------------------- the kernel

    /// <summary><c>GET me</c>: person, device, companies, and the rights, modules and features in the company of the request.</summary>
    public Task<MeDto> MeAsync(CancellationToken ct = default) => GetAsync("me", MatBizJson.Default.MeDto, ct);

    /// <summary><c>GET changes?since=</c>: the changes after <paramref name="cursor"/> (null: from the start).</summary>
    public Task<ChangesDto> ChangesAsync(string? cursor, CancellationToken ct = default) =>
        GetAsync(cursor is null ? "changes" : "changes?since=" + Uri.EscapeDataString(cursor), MatBizJson.Default.ChangesDto, ct);

    // ------------------------------------------------------------------------------------------------------------- for the modules

    /// <summary>A JSON body for <see cref="PostAsync{T}"/>, <see cref="PutAsync{T}"/> and <see cref="DeleteAsync"/>.</summary>
    public static HttpContent Json<TBody>(TBody body, JsonTypeInfo<TBody> type) => JsonContent.Create(body, type);

    /// <summary><c>GET</c> of <paramref name="path"/> (relative to the API), read as <typeparamref name="T"/>.</summary>
    public Task<T> GetAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, path, null, type, null, ct);

    /// <summary><c>POST</c> (a new record, an action), with an <c>Idempotency-Key</c> (a new one when none is given).</summary>
    public Task<T> PostAsync<T>(string path, HttpContent? body, JsonTypeInfo<T> type, string? idempotencyKey = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, path, body, type, idempotencyKey ?? Guid.NewGuid().ToString("D"), ct);

    /// <summary><c>PUT</c> (a change with the revision the client saw), with an <c>Idempotency-Key</c> (a new one when none is given).</summary>
    public Task<T> PutAsync<T>(string path, HttpContent? body, JsonTypeInfo<T> type, string? idempotencyKey = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, path, body, type, idempotencyKey ?? Guid.NewGuid().ToString("D"), ct);

    /// <summary><c>DELETE</c>, with an <c>Idempotency-Key</c> (a new one when none is given).</summary>
    public async Task DeleteAsync(string path, HttpContent? body = null, string? idempotencyKey = null, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Delete, path, body, idempotencyKey ?? Guid.NewGuid().ToString("D"));
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        await EnsureAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary><c>GET</c> of a file (a PDF, an attachment): the caller disposes the answer.</summary>
    public async Task<MatBizFile> GetFileAsync(string path, CancellationToken ct = default)
    {
        var request = NewRequest(HttpMethod.Get, path, null, null);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        try
        {
            await EnsureAsync(response, ct).ConfigureAwait(false);
            var content = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var headers = response.Content.Headers;
            return new MatBizFile(
                response,
                content,
                headers.ContentType?.MediaType ?? "application/octet-stream",
                headers.ContentDisposition?.FileNameStar ?? headers.ContentDisposition?.FileName?.Trim('"'));
        }
        catch
        {
            response.Dispose();
            throw;
        }
        finally
        {
            request.Dispose();
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the wire

    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? body, JsonTypeInfo<T> type, string? idempotencyKey, CancellationToken ct)
    {
        using var request = NewRequest(method, path, body, idempotencyKey);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        await EnsureAsync(response, ct).ConfigureAwait(false);
        return await ReadAsync(response, type, ct).ConfigureAwait(false);
    }

    private async Task SendAsync(HttpMethod method, string path, HttpContent? body, CancellationToken ct)
    {
        using var request = NewRequest(method, path, body, null);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        await EnsureAsync(response, ct).ConfigureAwait(false);
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path, HttpContent? body, string? idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var request = new HttpRequestMessage(method, new Uri(_api, path.TrimStart('/'))) { Content = body };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        if (Company is { } company)
        {
            request.Headers.Add(ApiHeaders.Company, company.ToString("D"));
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add(ApiHeaders.IdempotencyKey, idempotencyKey);
        }

        return request;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken ct)
    {
        var value = await response.Content.ReadFromJsonAsync(type, ct).ConfigureAwait(false);
        return value ?? throw new MatBizApiException((int)response.StatusCode, "empty_answer", "The server answered without a body.");
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw Error(response.StatusCode, await ProblemAsync(response, ct).ConfigureAwait(false));
        }
    }

    private static async Task<ProblemDto> ProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(text) && JsonSerializer.Deserialize(text, MatBizJson.Default.ProblemDto) is { } problem)
            {
                return problem with { Code = problem.Code ?? problem.Error, Detail = problem.Detail ?? problem.Message };
            }
        }
        catch (JsonException)
        {
            // not problem details (a proxy's page): the status says enough
        }

        return new ProblemDto(null, null, status, null, null);
    }

    private static MatBizApiException Error(HttpStatusCode status, ProblemDto problem) => new(
        (int)status,
        problem.Code ?? "http_" + (int)status,
        problem.Detail ?? problem.Title ?? status.ToString(),
        problem.Field,
        problem.Current);
}

/// <summary>A file of <see cref="MatBizClient.GetFileAsync"/>: read <see cref="Content"/> once, then dispose.</summary>
public sealed class MatBizFile : IDisposable
{
    private readonly HttpResponseMessage _response;

    internal MatBizFile(HttpResponseMessage response, Stream content, string contentType, string? fileName)
    {
        _response = response;
        Content = content;
        ContentType = contentType;
        FileName = fileName;
    }

    /// <summary>The bytes.</summary>
    public Stream Content { get; }

    /// <summary>The content type.</summary>
    public string ContentType { get; }

    /// <summary>The name the server gave it; null for none.</summary>
    public string? FileName { get; }

    public void Dispose()
    {
        Content.Dispose();
        _response.Dispose();
    }
}
