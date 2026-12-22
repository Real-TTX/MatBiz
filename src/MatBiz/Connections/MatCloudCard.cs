using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Connections;

/// <summary>The card "MatCloud" of the page "Verbindungen" (C-04): the state, the account with its address and since when; C-05 adds mail and backups.</summary>
internal sealed class MatCloudCard(ICloudAccount cloud) : IConnectionCard
{
    public string Id => MatCloudAccount.ConnectionId;

    public int Order => 10;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default) => Card(await cloud.StatusAsync(ct));

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default) => Card(await cloud.CheckAsync(ct));

    private static ConnectionCardDto Card(CloudStatusDto status)
    {
        // a check without an answer: the connection is there, but somebody should look
        var failed = status.State == CloudState.Connected && status.MessageKey is not null;
        var (state, text, action) = status.State switch
        {
            CloudState.Pending => (ConnectionState.NotConnected, "connections.MatCloud.State.Pending", "connections.MatCloud.ShowCode"),
            CloudState.Connected when failed => (ConnectionState.Problem, "connections.MatCloud.State.Unreachable", "connections.Open"),
            CloudState.Connected => (ConnectionState.Connected, "connections.State.Connected", "connections.Open"),
            CloudState.Lost => (ConnectionState.Problem, "connections.MatCloud.State.Lost", "connections.MatCloud.Reconnect"),
            CloudState.SwitchedOff => (ConnectionState.Problem, "connections.MatCloud.State.SwitchedOff", "connections.Open"),
            _ => (ConnectionState.NotConnected, "connections.State.NotConnected", "connections.MatCloud.Connect"),
        };

        var facts = new List<ConnectionFactDto>();
        if (status.State is CloudState.Connected or CloudState.Lost or CloudState.SwitchedOff && status.Server is { } server)
        {
            var name = status.DisplayName ?? status.Account;
            facts.Add(new ConnectionFactDto("user", name is null ? CloudAddress.Host(server) : $"{name} · {CloudAddress.Host(server)}"));
            if (status.State != CloudState.Lost && status.Since is { } since)
            {
                facts.Add(new ConnectionFactDto("clock", Text.T("connections.MatCloud.SinceAt", UiDates.Stamp(since.UtcDateTime))));
            }
        }

        return new ConnectionCardDto(MatCloudAccount.ConnectionId, "connections.MatCloud.Title", "connections.MatCloud.Text", "cloud", state, Text.T(text), "/Settings/Connections/MatCloud", action)
        {
            Facts = facts,
            CanCheck = status.State is CloudState.Connected or CloudState.SwitchedOff,
            CheckedAt = status.CheckedAt,
        };
    }
}
