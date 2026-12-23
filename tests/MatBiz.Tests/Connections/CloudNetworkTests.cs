using System.Collections.Concurrent;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Host.Connections;
using MatBiz.Kernel.Connections;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Connections;

/// <summary>
/// The real HTTP client of MatCloud (C-04) against two small servers on this machine: no redirect is followed, so the key of the device never reaches
/// another host; and a connection whose key cannot be read any more, an installation without a data folder.
/// </summary>
public sealed class CloudNetworkTests
{
    [DatabaseFact]
    public async Task No_redirect_takes_the_key_to_another_host()
    {
        await using var other = await LocalServer.StartAsync((_, _) => Results.Json(new { userName = "x", displayName = "x", deviceName = "x" }));
        var redirect = false;
        await using var cloud = await LocalServer.StartAsync((path, self) => (path, redirect) switch
        {
            (_, true) => Results.Redirect(other.Address + path, permanent: false, preserveMethod: true),
            ("/api/v1/devices/link", _) => Results.Json(new { code = "WXYZ-1234", verificationUrl = self + "/Connect", pollToken = "p", expiresInSeconds = 600, intervalSeconds = 2 }),
            ("/api/v1/devices/link/poll", _) => Results.Json(new { state = "Approved", login = new { token = FakeMatCloud.Token, deviceId = 1, account = new { userName = "firma", displayName = "Muster GmbH", deviceName = "MatBiz" } } }),
            _ => Results.NoContent(),
        });
        await using var app = new BizFactory();
        Task<CloudStatusDto> CloudAsync(Func<ICloudAccount, Task<CloudStatusDto>> action) =>
            app.AsAsync(TestActors.Administrator(), sp => action(sp.GetRequiredService<ICloudAccount>()));

        // a redirect at the sign-in is no MatCloud
        redirect = true;
        var problem = await Assert.ThrowsAsync<BizException>(() => CloudAsync(c => c.StartConnectAsync(cloud.Address)));
        Assert.Equal(("cloud_refused", "connections.MatCloud.NoMatCloud"), (problem.Code, problem.TextKey));

        redirect = false;
        await CloudAsync(c => c.StartConnectAsync(cloud.Address));
        Assert.Equal(CloudState.Connected, (await CloudAsync(c => c.PollAsync())).State);

        // connected, with a key to take along: the check and the sign-out do not follow either
        redirect = true;
        var status = await CloudAsync(c => c.CheckAsync());
        Assert.Equal((CloudState.Connected, "connections.MatCloud.Check.Refused"), (status.State, status.MessageKey));
        Assert.Contains(cloud.Requests, r => r == "/api/v1/account Bearer " + FakeMatCloud.Token);
        var ended = await CloudAsync(c => c.DisconnectAsync());
        Assert.Equal((CloudState.NotConnected, "MatBiz"), (ended.State, ended.LeftDevice));
        Assert.Contains(cloud.Requests, r => r == "/api/v1/devices/logout Bearer " + FakeMatCloud.Token);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task A_question_waits_ten_seconds_a_mail_three_minutes_and_the_app_is_matbiz()
    {
        await using var app = new TestApp(db: null, sample: false);

        var options = app.Services.GetRequiredService<MatCloudOptions>();

        Assert.Equal(("matbiz", "MatBiz", app.DataDirectory), (options.App, options.AppName, options.DataDirectory));

        // MatPlatform has one limit for all questions, so it gets the long one of a mail; the short one of every other question is in CloudAnswers
        Assert.Equal(TimeSpan.FromMinutes(3), options.RequestTimeout);
        Assert.Equal(HostConnectionServices.MailTimeout, options.RequestTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), HostConnectionServices.RequestTimeout);
    }

    [Fact]
    public async Task Only_a_mail_and_a_backup_may_take_longer_than_the_limit()
    {
        using var silent = new HttpClient(new CloudAnswers(TimeSpan.FromMilliseconds(50)) { InnerHandler = new Slow(TimeSpan.FromMilliseconds(400)) }) { BaseAddress = new Uri(FakeMatCloud.Server) };
        foreach (var path in new[] { "/api/v1/account", "/api/v1/mail", "/api/v1/backups" })
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => silent.GetAsync(new Uri(path, UriKind.Relative)));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => silent.DeleteAsync(new Uri("/api/v1/backups/bk_1", UriKind.Relative)));

        using var mail = await silent.PostAsync(new Uri("/api/v1/mail/send", UriKind.Relative), new StringContent("{}"));
        using var upload = await silent.PutAsync(new Uri("/api/v1/backups/x?keep=10", UriKind.Relative), new StringContent("x"));
        using var download = await silent.GetAsync(new Uri("/api/v1/backups/bk_1", UriKind.Relative));
        Assert.All([mail, upload, download], r => Assert.True(r.IsSuccessStatusCode));
    }

    /// <summary>Whether a mail may have gone out, against a real server: cut off after it was read, every kind of answer, and nobody there at all.</summary>
    [DatabaseFact]
    public async Task A_mail_without_a_clear_answer_counts_as_maybe_sent()
    {
        var how = (Status: 0, Json: false);
        var cloud = await LocalServer.StartAsync((path, self) => path switch
        {
            "/api/v1/devices/link" => Results.Json(new { code = "WXYZ-1234", verificationUrl = self + "/Connect", pollToken = "p", expiresInSeconds = 600, intervalSeconds = 2 }),
            "/api/v1/devices/link/poll" => Results.Json(new { state = "Approved", login = new { token = FakeMatCloud.Token, deviceId = 1, account = new { userName = "firma", displayName = "Muster GmbH", deviceName = "MatBiz" } } }),
            "/api/v1/mail/send" when how.Status == 0 => new Cut(),
            "/api/v1/mail/send" when how.Json => Results.Json(new { message = "Das geht nicht." }, statusCode: how.Status),
            "/api/v1/mail/send" => Results.Text("<html>", "text/html", statusCode: how.Status),
            _ => Results.NoContent(),
        });
        await using var app = new BizFactory();
        Task<T> CloudAsync<T>(Func<ICloudAccount, Task<T>> action) => app.AsAsync(TestActors.Administrator(), sp => action(sp.GetRequiredService<ICloudAccount>()));
        async Task<string> SendAsync()
        {
            var problem = await Assert.ThrowsAsync<BizException>(() => CloudAsync(async c =>
            {
                await c.SendMailAsync(new CloudMailDto(["kunde@example.com"], "Betreff", "Text"));
                return true;
            }));

            // the exception of the HTTP client would bring its own words into the log
            Assert.Null(problem.InnerException);
            return problem.Code;
        }

        try
        {
            await CloudAsync(c => c.StartConnectAsync(cloud.Address));
            Assert.Equal(CloudState.Connected, (await CloudAsync(c => c.PollAsync())).State);

            var seen = new List<string>();
            foreach (var answer in new[] { (0, false), (200, false), (500, true), (502, false), (504, false), (502, true), (503, true), (429, true), (400, true) })
            {
                how = answer;
                seen.Add($"{answer} {await SendAsync()}");
            }

            Assert.Equal(
                [
                    "(0, False) cloud_mail_unknown", "(200, False) cloud_mail_unknown", "(500, True) cloud_mail_unknown", "(502, False) cloud_mail_unknown",
                    "(504, False) cloud_mail_unknown", "(502, True) cloud_mail_refused", "(503, True) cloud_mail_unavailable", "(429, True) cloud_mail_limit",
                    "(400, True) cloud_mail_refused",
                ],
                seen);

            // each was asked once: the client does not try again by itself
            Assert.Equal(seen.Count, cloud.Requests.Count(r => r.StartsWith("/api/v1/mail/send", StringComparison.Ordinal)));
        }
        finally
        {
            await cloud.DisposeAsync();
        }

        // nobody there: the mail never left, it may be tried again
        Assert.Equal("cloud_unreachable", await SendAsync());
    }

    /// <summary>
    /// MatCloud refuses a backup before it has read it and hangs up. A client that is still sending never sees that answer, so it has to ask first
    /// (<c>Expect: 100-continue</c>); a server that is not asked hangs up here at once.
    /// </summary>
    [DatabaseFact]
    public async Task A_refused_backup_is_told_in_the_words_of_MatCloud_whatever_its_size()
    {
        var asked = new ConcurrentQueue<bool>();
        await using var cloud = await LocalServer.StartAsync((path, self) => path switch
        {
            "/api/v1/devices/link" => Results.Json(new { code = "WXYZ-1234", verificationUrl = self + "/Connect", pollToken = "p", expiresInSeconds = 600, intervalSeconds = 2 }),
            "/api/v1/devices/link/poll" => Results.Json(new { state = "Approved", login = new { token = FakeMatCloud.Token, deviceId = 1, account = new { userName = "firma", displayName = "Muster GmbH", deviceName = "MatBiz" } } }),
            _ when path.StartsWith("/api/v1/backups/", StringComparison.Ordinal) => new Unread(asked),
            _ => Results.NoContent(),
        });
        await using var app = new BizFactory();
        Task<T> CloudAsync<T>(Func<ICloudAccount, Task<T>> action) => app.AsAsync(TestActors.Administrator(), sp => action(sp.GetRequiredService<ICloudAccount>()));
        await CloudAsync(c => c.StartConnectAsync(cloud.Address));
        Assert.Equal(CloudState.Connected, (await CloudAsync(c => c.PollAsync())).State);

        using var backup = new MemoryStream(new byte[50 * 1024 * 1024]);
        var refused = await Assert.ThrowsAsync<BizException>(() => CloudAsync(c => c.UploadBackupAsync("matbiz-nachts-20260101-023000.mbbackup.enc", backup, 10, encrypted: true)));

        Assert.Equal(CloudErrors.StorageFull, refused.Code);
        Assert.Contains(FakeMatCloud.FullWords, string.Join(' ', refused.Args), StringComparison.Ordinal);
        Assert.Equal([true], asked);
    }

    [DatabaseFact]
    public async Task A_key_that_cannot_be_read_any_more_makes_the_connection_lost()
    {
        await using var app = new CloudFactory();
        await WriteUnreadableAsync(app);

        var status = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<ICloudAccount>().CheckAsync());

        Assert.Equal((CloudState.Lost, "connections.MatCloud.Lost.Key"), (status.State, status.MessageKey));
        Assert.Contains("nicht mehr lesbar", await app.ClientAs(TestActors.Administrator()).AssertPageAsync("/Settings/Connections/MatCloud"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_sign_out_with_a_key_that_cannot_be_read_confirms_nothing()
    {
        await using var app = new CloudFactory();
        await WriteUnreadableAsync(app);

        // nobody checked before: MatPlatform sends an empty key, and the 401 says nothing about the device
        var ended = await app.CloudAsync(c => c.DisconnectAsync());

        Assert.Equal(1, app.Cloud.Count("/api/v1/devices/logout"));
        Assert.Equal((CloudState.NotConnected, "MatBiz"), (ended.State, ended.LeftDevice));
    }

    /// <summary>A connection in the data folder whose key belongs to another key ring.</summary>
    private static async Task WriteUnreadableAsync(CloudFactory app)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(app.FilePath)!);
        await File.WriteAllTextAsync(
            app.FilePath,
            """{"server":"https://cloud.test/","token":"another-key-ring","deviceId":5,"userName":"firma","displayName":"Muster GmbH","deviceName":"MatBiz","since":"2026-06-01T08:00:00+00:00"}""");
    }

    /// <summary>An answer that comes late.</summary>
    private sealed class Slow(TimeSpan after) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(after, cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }

    /// <summary>Refuses an upload without reading it, as MatCloud does with a full storage; who did not ask before sending gets no answer.</summary>
    private sealed class Unread(ConcurrentQueue<bool> asked) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var expects = httpContext.Request.Headers.Expect.ToString().Equals("100-continue", StringComparison.OrdinalIgnoreCase);
            asked.Enqueue(expects);
            if (expects)
            {
                await Results.Json(new { message = FakeMatCloud.FullWords, field = "quota" }, statusCode: StatusCodes.Status507InsufficientStorage).ExecuteAsync(httpContext);
            }
            else
            {
                httpContext.Abort();
            }
        }
    }

    /// <summary>Reads the question and hangs up.</summary>
    private sealed class Cut : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            await httpContext.Request.Body.CopyToAsync(Stream.Null);
            httpContext.Abort();
        }
    }

    /// <summary>A server on this machine that answers by path and keeps what it was asked: the path and the header <c>Authorization</c>.</summary>
    private sealed class LocalServer(WebApplication web, ConcurrentQueue<string> requests) : IAsyncDisposable
    {
        public string Address { get; } = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        public ConcurrentQueue<string> Requests { get; } = requests;

        public static async Task<LocalServer> StartAsync(Func<string, string, IResult> answer)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var web = builder.Build();
            var requests = new ConcurrentQueue<string>();
            web.Run(async http =>
            {
                requests.Enqueue($"{http.Request.Path} {http.Request.Headers.Authorization}");
                await answer(http.Request.Path, $"http://{http.Request.Host}").ExecuteAsync(http);
            });
            await web.StartAsync();
            return new LocalServer(web, requests);
        }

        public async ValueTask DisposeAsync() => await web.DisposeAsync();
    }
}
