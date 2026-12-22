using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Devices;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary>What the tests of the client API share: a device's sign-in, a client with a key, problems.</summary>
internal static class ClientKit
{
    /// <summary>The group of the client API.</summary>
    public const string Api = "/api/apps/v1/";

    /// <summary><c>POST device/start</c> without a key.</summary>
    public static async Task<DeviceStartDto> StartAsync(this BizFactory app, string deviceName = "ANNA-PC", string client = DeviceClients.Desktop)
    {
        using var response = await app.ApiClient().PostAsJsonAsync(Api + "device/start", new { client, deviceName, platform = "windows" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DeviceStartDto>(PageKit.Json))!;
    }

    /// <summary><c>POST device/poll</c> without a key.</summary>
    public static Task<HttpResponseMessage> PollAsync(this BizFactory app, string deviceCode) =>
        app.ApiClient().PostAsJsonAsync(Api + "device/poll", new { deviceCode });

    /// <summary>
    /// A key of a device of <paramref name="account"/>, the short way: start, allow as the person through <see cref="IDevices"/> (what the page
    /// does), poll.
    /// </summary>
    public static async Task<string> DeviceTokenAsync(this BizFactory app, TestAccount account, string deviceName = "ANNA-PC")
    {
        var start = await app.StartAsync(deviceName);
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().DecideAsync(start.UserCode, allow: true));
        using var poll = await app.PollAsync(start.DeviceCode);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        return (await poll.Content.ReadFromJsonAsync<DeviceTokenDto>(PageKit.Json))!.Token;
    }

    /// <summary>A client of the API with <paramref name="token"/> (and the company of <paramref name="company"/>, when given).</summary>
    public static HttpClient Bearer(this BizFactory app, string token, Guid? company = null)
    {
        var client = app.ApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (company is { } id)
        {
            client.DefaultRequestHeaders.Add(ApiHeaders.Company, id.ToString("D"));
        }

        return client;
    }

    /// <summary>The problem of <paramref name="response"/>, asserting its status and the form of the group.</summary>
    public static async Task<JsonElement> ProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
        return problem;
    }

    /// <summary>The JSON of <paramref name="url"/>.</summary>
    public static async Task<JsonElement> JsonAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.True(response.IsSuccessStatusCode, $"{url} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
