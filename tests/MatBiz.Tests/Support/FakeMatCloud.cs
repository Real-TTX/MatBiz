using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MatBiz.Tests.Support;

/// <summary>
/// The routes of MatCloud that MatBiz uses (contract 1.42.0: sign-in in the browser, account, logout), answered in memory like MatCloud does (camel case,
/// enums as text, a German <c>message</c> with a refusal); port of MatBill's fake. A sign-in is confirmed by <see cref="Approve"/>, as an account would
/// on MatCloud's page; its key is handed out once, every later question gets "Expired", and every sign-in has a code of its own. Hung in as the
/// handler of <c>MatCloudConnection.HttpClientName</c>. Mail and backups are in the other half.
/// </summary>
public sealed partial class FakeMatCloud : HttpMessageHandler
{
    /// <summary>The key of the device: a word a test can search for everywhere.</summary>
    public const string Token = "fake-device-token-7f3a9c51e2";

    /// <summary>The address the tests connect with.</summary>
    public const string Server = "https://cloud.test";

    /// <summary>The words of a refusal: a page must never show them.</summary>
    public const string RawMessage = "Rohtext der Gegenseite";

    /// <summary>The code of the first sign-in after <see cref="Reset"/>.</summary>
    public const string Code = "WXYZ-1234";

    private string _state = "Pending";
    private int _signIns;

    /// <summary>Every call: method, host and path.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>The app id of the last sign-in.</summary>
    public string? App { get; private set; }

    /// <summary>The platform of the last sign-in.</summary>
    public string? Platform { get; private set; }

    /// <summary>The device name of the last sign-in.</summary>
    public string? DeviceName { get; private set; }

    /// <summary>The device was removed in MatCloud: its key answers 401.</summary>
    public bool DeviceRemoved { get; set; }

    /// <summary>The app is switched off in MatCloud: every route but the sign-in answers 403 with a German message.</summary>
    public bool AppSwitchedOff { get; set; }

    /// <summary>Nobody answers.</summary>
    public bool Unreachable { get; set; }

    /// <summary>An answer in place of the usual one (null: the usual one).</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Answer { get; set; }

    /// <summary>Somebody confirms the code.</summary>
    public void Approve() => _state = "Approved";

    /// <summary>Somebody refuses the code.</summary>
    public void Deny() => _state = "Denied";

    /// <summary>How often <paramref name="path"/> was called (<c>/api/v1/account</c>).</summary>
    public int Count(string path) => Requests.Count(r => r.EndsWith(path, StringComparison.Ordinal));

    /// <summary>As in the beginning.</summary>
    public void Reset()
    {
        _state = "Pending";
        _signIns = 0;
        DeviceRemoved = false;
        AppSwitchedOff = false;
        Unreachable = false;
        Answer = null;
        App = Platform = DeviceName = null;
        Requests.Clear();
        ResetServices();
    }

    /// <summary>The code of the <paramref name="number"/>th sign-in after <see cref="Reset"/> (<see cref="Code"/> is the first).</summary>
    public static string CodeOf(int number) => "WXYZ-" + (1233 + number).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The answer to the question about a sign-in without a key: <c>Pending</c>, <c>Denied</c>, <c>Expired</c>.</summary>
    public static HttpResponseMessage Waiting(string state = "Pending") => Json(new { state });

    /// <summary>A refusal as MatCloud writes it.</summary>
    public static HttpResponseMessage Refusal(HttpStatusCode status, string message = RawMessage) => Json(new { message }, status);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        Requests.Enqueue($"{request.Method} {request.RequestUri.Authority}{path}");
        if (Unreachable)
        {
            throw new HttpRequestException("No such host is known.");
        }

        if (Answer?.Invoke(request) is { } other)
        {
            return other;
        }

        var signIn = path.StartsWith("/api/v1/devices/link", StringComparison.Ordinal);
        if (!signIn && (DeviceRemoved || request.Headers.Authorization?.Parameter != Token))
        {
            return Refusal(HttpStatusCode.Unauthorized);
        }

        if (!signIn && AppSwitchedOff)
        {
            return Refusal(HttpStatusCode.Forbidden);
        }

        switch (request.Method.Method, path)
        {
            case ("POST", "/api/v1/devices/link"):
                var link = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
                App = (string?)link["app"];
                Platform = (string?)link["platform"];
                DeviceName = (string?)link["deviceName"];
                _state = "Pending";
                var code = CodeOf(++_signIns);
                return Json(new { code, verificationUrl = Server + "/Connect?code=" + code, pollToken = "poll", expiresInSeconds = 600, intervalSeconds = 1 });
            case ("POST", "/api/v1/devices/link/poll"):
                if (_state != "Approved")
                {
                    return Waiting(_state);
                }

                _state = "Expired";
                return Json(new { state = "Approved", login = new { token = Token, deviceId = 5, account = Account() } });
            case ("POST", "/api/v1/devices/logout"):
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case ("GET", "/api/v1/account"):
                return Json(Account());
            default:
                return await ServeAsync(request, path, cancellationToken);
        }
    }

    private object Account() => new { userName = "firma", displayName = "Muster GmbH", deviceName = DeviceName ?? "MatBiz (test)", app = "matbiz", serverVersion = "0.1.240" };

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
}
