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
    public async Task The_client_waits_ten_seconds_at_most_and_signs_in_as_matbiz()
    {
        await using var app = new TestApp(db: null, sample: false);

        var options = app.Services.GetRequiredService<MatCloudOptions>();

        Assert.Equal(("matbiz", "MatBiz", app.DataDirectory), (options.App, options.AppName, options.DataDirectory));
        Assert.Equal(TimeSpan.FromSeconds(10), options.RequestTimeout);
        Assert.Equal(HostConnectionServices.RequestTimeout, options.RequestTimeout);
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
