using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>
/// "Mit eBay verbinden": the seller signs in at eBay (OAuth authorization code grant with the RuName of the settings), eBay sends a code back to the
/// page, the code becomes a refresh token, and that is kept encrypted for the tenant (18 months). The state of the round trip is protected and names
/// the tenant and the time, so an answer for another tenant or an old one is refused.
/// </summary>
public sealed class EbayConnect(ChannelsDbContext db, ISettings settings, IDataProtectionProvider protection, IHttpClientFactory http, TimeProvider clock, EbayTokens tokens)
{
    private IDataProtector Protector => protection.CreateProtector("MatBiz.Channels.Credentials");

    private IDataProtector StateProtector => protection.CreateProtector("MatBiz.Channels.EbayState");

    private string? Get(string key) => settings.Get(ChannelsModule.ModuleId, key) is { Length: > 0 } v ? v.Trim() : null;

    public bool Sandbox => Get(ChannelsModule.Settings.EbaySandbox) == "true";

    /// <summary>What is missing for the button, or null.</summary>
    public string? Missing => Get(ChannelsModule.Settings.EbayClientId) is null || Get(ChannelsModule.Settings.EbayClientSecret) is null
        ? "Erst App-ID und Cert-ID in den Einstellungen eintragen."
        : Get(ChannelsModule.Settings.EbayRuName) is null ? "Erst den RuName in den Einstellungen eintragen." : null;

    /// <summary>The address of eBay's sign-in for this tenant.</summary>
    public string AuthorizeUrl()
    {
        var state = StateProtector.Protect($"{db.CurrentTenantId}|{clock.GetUtcNow().ToUnixTimeSeconds()}");
        var host = Sandbox ? "https://auth.sandbox.ebay.com" : "https://auth.ebay.com";
        return $"{host}/oauth2/authorize?client_id={Uri.EscapeDataString(Get(ChannelsModule.Settings.EbayClientId)!)}&response_type=code"
            + $"&redirect_uri={Uri.EscapeDataString(Get(ChannelsModule.Settings.EbayRuName)!)}&scope={Uri.EscapeDataString(EbayAdapter.Scopes)}&state={Uri.EscapeDataString(state)}";
    }

    /// <summary>Takes the answer of eBay: null when connected, else why not.</summary>
    public async Task<string?> CompleteAsync(string? code, string? state, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
        {
            return "eBay hat die Anmeldung nicht bestätigt (abgebrochen?).";
        }

        try
        {
            var parts = StateProtector.Unprotect(state).Split('|');
            if (parts.Length != 2 || parts[0] != db.CurrentTenantId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                || clock.GetUtcNow().ToUnixTimeSeconds() - long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) > 3600)
            {
                return "Die Antwort von eBay gehört nicht zu dieser Anmeldung (anderer Mandant oder zu alt). Bitte noch einmal verbinden.";
            }
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return "Die Antwort von eBay ist nicht gültig. Bitte noch einmal verbinden.";
        }

        if (Missing is { } missing)
        {
            return missing;
        }

        using var client = http.CreateClient(EbayAdapter.ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, (Sandbox ? "https://api.sandbox.ebay.com" : "https://api.ebay.com") + "/identity/v1/oauth2/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Get(ChannelsModule.Settings.EbayRuName)!,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Get(ChannelsModule.Settings.EbayClientId)}:{Get(ChannelsModule.Settings.EbayClientSecret)}")));
        using var response = await client.SendAsync(request, ct);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!response.IsSuccessStatusCode || json?["refresh_token"]?.GetValue<string>() is not { } refresh)
        {
            return "eBay hat keinen Zugang ausgegeben: " + (json?["error_description"]?.GetValue<string>() ?? json?["error"]?.GetValue<string>() ?? ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var seconds = json["refresh_token_expires_in"]?.GetValue<long>() ?? 47_304_000;
        var row = await db.ChannelCredential.FirstOrDefaultAsync(c => c.Channel == ChannelKind.Ebay && c.Sandbox == Sandbox, ct);
        if (row is null)
        {
            row = new ChannelCredential { TenantId = db.CurrentTenantId, Channel = ChannelKind.Ebay, Sandbox = Sandbox };
            db.ChannelCredential.Add(row);
        }

        row.Protected = Protector.Protect(refresh);
        row.ExpiresDate = clock.GetUtcNow().UtcDateTime.AddSeconds(seconds);
        await db.SaveChangesAsync(ct);
        tokens.Forget($"{db.CurrentTenantId}:{Get(ChannelsModule.Settings.EbayClientId)}:{Sandbox}");
        return null;
    }

    /// <summary>Until when the stored access holds, or null when there is none.</summary>
    public async Task<DateTime?> ConnectedUntilAsync(CancellationToken ct)
        => await db.ChannelCredential.AsNoTracking().Where(c => c.Channel == ChannelKind.Ebay && c.Sandbox == Sandbox).Select(c => c.ExpiresDate).FirstOrDefaultAsync(ct);

    public async Task DisconnectAsync(CancellationToken ct)
    {
        await db.ChannelCredential.Where(c => c.Channel == ChannelKind.Ebay && c.Sandbox == Sandbox).ExecuteDeleteAsync(ct);
        tokens.Forget($"{db.CurrentTenantId}:{Get(ChannelsModule.Settings.EbayClientId)}:{Sandbox}");
    }

    /// <summary>The stored refresh token (decrypted), or null.</summary>
    public async Task<string?> RefreshTokenAsync(CancellationToken ct)
    {
        var row = await db.ChannelCredential.AsNoTracking().FirstOrDefaultAsync(c => c.Channel == ChannelKind.Ebay && c.Sandbox == Sandbox, ct);
        if (row is null || row.ExpiresDate < clock.GetUtcNow().UtcDateTime)
        {
            return null;
        }

        try
        {
            return Protector.Unprotect(row.Protected);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
