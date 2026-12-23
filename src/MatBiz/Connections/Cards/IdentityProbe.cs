using System.Text.Json;
using MatPlatform;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// "Prüfen" of MatIdentity (C-10): loads the discovery document of the address in <c>MATIDENTITY_AUTHORITY</c> (at <c>MATIDENTITY_INTERNAL_URL</c>, when it is
/// set) and looks whether an OpenID provider answers. No secret goes along; the answer of the other side is never shown, only a sentence of the catalogue.
/// </summary>
internal sealed class IdentityProbe(IHttpClientFactory clients, MatPlatformSettings platform, ILogger<IdentityProbe> logger)
{
    /// <summary>The name of the HTTP client (<see cref="HostConnectionServices"/> sets its limits).</summary>
    public const string HttpClientName = "MatBiz.IdentityCheck";

    /// <summary>The path of the discovery document.</summary>
    public const string DiscoveryPath = "/.well-known/openid-configuration";

    /// <summary>Asks now: the text key of what went wrong, null for nothing.</summary>
    public async Task<string?> CheckAsync(CancellationToken ct)
    {
        var problem = await AskAsync(ct);
        if (problem is not null)
        {
            logger.LogWarning("The check of MatIdentity failed: {Problem}", problem);
        }

        return problem;
    }

    private async Task<string?> AskAsync(CancellationToken ct)
    {
        if (CloudAddress.Server(platform.Authority) is not { } authority)
        {
            return "connections.Identity.Check.NoIdentity";
        }

        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var answer = await client.GetAsync(Inside(new Uri(authority), new Uri(authority + DiscoveryPath)), ct);
            if ((int)answer.StatusCode >= 500)
            {
                return "connections.Identity.Check.Busy";
            }

            return answer.IsSuccessStatusCode && IsDiscovery(await answer.Content.ReadAsByteArrayAsync(ct)) ? null : "connections.Identity.Check.NoIdentity";
        }
        catch (HttpRequestException ex)
        {
            return ex.HttpRequestError switch
            {
                HttpRequestError.SecureConnectionError => "connections.Identity.Check.Certificate",

                // an answer that does not end, or none of HTTP: something else listens there
                HttpRequestError.ConfigurationLimitExceeded or HttpRequestError.InvalidResponse => "connections.Identity.Check.NoIdentity",
                _ => "connections.Identity.Check.Unreachable",
            };
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return "connections.Identity.Check.Unreachable";
        }
    }

    /// <summary>The address as this server reaches it, by the rule of the platform.</summary>
    private Uri Inside(Uri authority, Uri address)
    {
        if (!Uri.TryCreate(platform.InternalUrl, UriKind.Absolute, out var inside))
        {
            return address;
        }

        using var rule = new MatIdentityBackchannelHandler(authority, inside);
        return rule.Rewrite(address) ?? address;
    }

    private static bool IsDiscovery(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root && HasText(root, "issuer") && HasText(root, "authorization_endpoint");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasText(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 };
}
