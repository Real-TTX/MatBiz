using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Connections.Cards;

/// <summary>The card "MatAi" (C-06): the language model behind the assistant. Drawn from what MatBiz knows; only "Prüfen" asks it, with one tiny question.</summary>
internal sealed class MatAiCard(AiConnectionService connection, IAiGateway gateway) : IConnectionCard
{
    /// <summary>The page of the connection.</summary>
    private const string Href = "/Settings/Connections/MatAi";

    public string Id => AiConnectionService.ConnectionId;

    public int Order => 45;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        var last = (await connection.GetAsync(ct)).LastCheck;
        var service = await gateway.ServiceAsync(ct);
        var unusable = service is null && await gateway.IsFixedAsync(ct);
        var failed = unusable || (service is not null && last?.MessageKey is not null);
        List<ConnectionFactDto> facts =
        [
            new("file-text", Text.T("connections.MatAi.Reads")),
            new("edit", Text.T("connections.MatAi.Writes")),
            new("check", Text.T("connections.MatAi.OnlyProposals")),
        ];
        if (service is not null)
        {
            facts.Insert(0, new ConnectionFactDto("sparkles", Text.T("connections.MatAi.ModelAt", service.Model, service.Host)));
        }

        return new ConnectionCardDto(
            Id, "connections.MatAi.Title", "connections.MatAi.Text", "sparkles",
            service is null && !unusable ? ConnectionState.NotConnected : failed ? ConnectionState.Problem : ConnectionState.Connected,
            Text.T(service is null && !unusable ? "connections.State.NotConnected" : failed ? "connections.State.CheckFailed" : "connections.State.Connected"),
            Href, service is null && !unusable ? "connections.Connect" : "connections.Open")
        {
            Facts = facts,
            Hint = unusable ? Text.T(AiConnectionService.UnusableAddress) : failed ? Text.T(last!.MessageKey!) : null,
            CanCheck = service is not null,
            CheckedAt = last?.At,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        await connection.CheckAsync(ct);
        return await DescribeAsync(ct);
    }
}
