using MatBiz.Contracts.Connections;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "MatIdentity" (C-10): on when <c>MATIDENTITY_AUTHORITY</c> names an address. The environment sets it, nobody can end it here, so the card has no
/// "Trennen". Drawn from what MatBiz knows; only "Prüfen" asks MatIdentity (<see cref="IdentityProbe"/>).
/// </summary>
internal sealed class IdentityCard(
    MatPlatformSettings platform, MatAccess access, AccountService accounts, IdentityProbe probe, ConnectionChecks checks, MatIdentitySignInOptions? signIn = null)
    : IConnectionCard
{
    /// <summary>The id of the connection.</summary>
    public const string ConnectionId = "identity";

    /// <summary>The part of the page that names the variables (the Connections area of MatPlatform).</summary>
    private const string HelpHref = "/Settings/Connections#connections-more";

    public string Id => ConnectionId;

    public int Order => 20;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        if (!platform.IdentityEnabled)
        {
            return Card(ConnectionState.NotConnected, "connections.State.NotConnected", HelpHref, "connections.Identity.Help");
        }

        // without a user in it: an address that has one is not shown at all
        var address = CloudAddress.Server(platform.Authority);
        var host = address is null ? null : CloudAddress.Host(address);
        var facts = new List<ConnectionFactDto>
        {
            new("lock", host is null ? Text.T("connections.Identity.On") : Text.T("connections.Identity.Through", host)),
            new("users", await PeopleAsync(ct)),
        };
        if (signIn?.BackchannelLogoutMapped == true)
        {
            facts.Add(new ConnectionFactDto("refresh", Text.T("connections.Identity.SessionEnds")));
        }

        facts.Add(new ConnectionFactDto("info", Text.T("connections.Identity.Environment")));

        var last = Same(await checks.LastAsync(ConnectionId, ct), host);
        var failed = last?.MessageKey is not null;
        return Card(
            failed ? ConnectionState.Problem : ConnectionState.Connected,
            failed ? "connections.State.CheckFailed" : "connections.State.Connected",
            address is null ? HelpHref : address + "/",
            address is null ? "connections.Identity.Help" : "connections.Identity.Open") with
        {
            Facts = facts,
            Hint = last?.MessageKey is { } why ? Text.T(why) : null,
            CanCheck = true,
            CheckHere = true,
            CheckedAt = last?.At,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        var problem = await probe.CheckAsync(ct);
        var address = CloudAddress.Server(platform.Authority);
        await checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, address is null ? null : CloudAddress.Host(address), ct);
        return await DescribeAsync(ct);
    }

    /// <summary>A check of another address says nothing about this one.</summary>
    private static ConnectionCheckDto? Same(ConnectionCheckDto? last, string? host) => last?.Note == host ? last : null;

    /// <summary>"6 Personen", and that MatIdentity sets the roles when it does so for one of them.</summary>
    private async Task<string> PeopleAsync(CancellationToken ct)
    {
        var count = await accounts.CountLinkedAsync(ct);
        var people = count == 1 ? Text.T("connections.Identity.Person") : Text.T("connections.Identity.People", count);
        if (count > 0)
        {
            foreach (var subject in await accounts.LinkedSubjectsAsync(ct))
            {
                if (await access.IsDecidedAsync(subject, ct))
                {
                    return people + " \u00b7 " + Text.T("connections.Identity.Roles");
                }
            }
        }

        return people;
    }

    private static ConnectionCardDto Card(ConnectionState state, string stateKey, string href, string actionKey) =>
        new(ConnectionId, "connections.Identity.Title", "connections.Identity.Text", "user-circle", state, Text.T(stateKey), href, actionKey);
}
