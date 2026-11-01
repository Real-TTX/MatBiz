using System.Net;
using System.Text;
using MatBiz.Modules.Channels;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>"Mit eBay verbinden" against a simulated eBay: the sign-in address, the answer becomes an encrypted refresh token, a foreign answer is refused.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class EbayConnectTests(AppFixture app)
{
    private sealed class FakeEbay : HttpMessageHandler, IHttpClientFactory
    {
        public string? Sent { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"a","expires_in":7200,"refresh_token":"v^1.1#refresh","refresh_token_expires_in":47304000}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    [DatabaseFact]
    public async Task The_answer_of_eBay_becomes_an_encrypted_access_of_this_tenant()
    {
        var tenant = await app.CreateTenantAsync("eBay verbinden");
        var other = await app.CreateTenantAsync("eBay fremd");
        foreach (var t in new[] { tenant, other })
        {
            await app.AsAdminInAsync(t, async sp =>
            {
                Assert.Empty(await sp.GetRequiredService<SettingsService>().SaveAsync(ChannelsModule.ModuleId, t, new Dictionary<string, string?>
                {
                    ["ebay.enabled"] = "true", ["ebay.clientId"] = "Topas-App", ["ebay.clientSecret"] = "geheim", ["ebay.ruName"] = "Topas-RuName",
                }, new HashSet<string>()));
                return 0;
            });
        }

        var fake = new FakeEbay();
        EbayConnect Connect(IServiceProvider sp) => new(sp.GetRequiredService<ChannelsDbContext>(), sp.GetRequiredService<ISettings>(),
            sp.GetRequiredService<IDataProtectionProvider>(), fake, TimeProvider.System, new EbayTokens());

        var foreignState = await app.AsAdminInAsync(other, sp => Task.FromResult(StateOf(Connect(sp).AuthorizeUrl())));
        var (url, refused, problem, token, until) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var connect = Connect(sp);
            var url = connect.AuthorizeUrl();
            var refused = await connect.CompleteAsync("code-1", foreignState, CancellationToken.None);
            var problem = await connect.CompleteAsync("code-2", StateOf(url), CancellationToken.None);
            return (url, refused, problem, await connect.RefreshTokenAsync(CancellationToken.None), await connect.ConnectedUntilAsync(CancellationToken.None));
        });

        Assert.StartsWith("https://auth.ebay.com/oauth2/authorize?client_id=Topas-App&response_type=code&redirect_uri=Topas-RuName&scope=", url, StringComparison.Ordinal);
        Assert.Contains("anderer Mandant", refused, StringComparison.Ordinal);
        Assert.Null(problem);
        Assert.Contains("code=code-2", fake.Sent, StringComparison.Ordinal);
        Assert.Equal("v^1.1#refresh", token);
        Assert.True(until > DateTime.UtcNow.AddDays(500));

        // Kept encrypted, and the adapter needs no refresh token in the settings any more.
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var stored = sp.GetRequiredService<ChannelsDbContext>().ChannelCredential.Single();
            Assert.DoesNotContain("refresh", stored.Protected, StringComparison.Ordinal);
            var connect = Connect(sp);
            await connect.DisconnectAsync(CancellationToken.None);
            Assert.Null(await connect.RefreshTokenAsync(CancellationToken.None));
            return 0;
        });
    }

    private static string StateOf(string url) => Uri.UnescapeDataString(url[(url.IndexOf("&state=", StringComparison.Ordinal) + 7)..]);
}
