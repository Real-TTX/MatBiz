using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Tasks;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Tasks;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "MatDo" (C-08): the account, the project and how many open tasks lie there. The connection belongs to the company the administrator works in; drawn from what
/// MatBiz knows, only "Prüfen" asks MatDo.
/// </summary>
internal sealed class MatDoCard(TaskBoardService tasks, IBizHost host) : IConnectionCard
{
    public string Id => TaskBoardService.ConnectionId;

    public int Order => 43;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        var status = host.Actor.CompanyId is null ? null : await tasks.StatusAsync(ct);
        var isConnected = status is { State: TaskBoardState.Connected };
        var isLost = status is { State: TaskBoardState.Reconnect };
        var problem = isConnected || isLost ? status!.Problem : null;
        return new ConnectionCardDto(
            Id, "tasks.Title", "tasks.Card.Text", "list-checks",
            isLost || problem is not null ? ConnectionState.Problem : isConnected ? ConnectionState.Connected : ConnectionState.NotConnected,
            Text.T(isLost ? "tasks.State.Reconnect" : problem is not null ? "tasks.State.Problem" : isConnected ? "connections.State.Connected" : "connections.State.NotConnected"),
            TaskBoardService.Page, isLost ? "tasks.Reconnect" : isConnected ? "connections.Open" : "connections.Connect")
        {
            Facts = isConnected ? Known(status!) : [new("list-checks", Text.T("tasks.Card.Sends")), new("check", Text.T("tasks.Card.Ticks"))],
            Hint = problem,
            CanCheck = isConnected,
            CheckedAt = status?.LastCheck?.At,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        await tasks.CheckAsync(ct);
        return await DescribeAsync(ct);
    }

    private static IReadOnlyList<ConnectionFactDto> Known(TaskBoardStatusDto status) =>
    [
        .. status.Account is { } account ? new[] { new ConnectionFactDto("user", account) } : [],
        .. status.Project is { } project ? new[] { new ConnectionFactDto("folder", Text.T("tasks.Card.Project", project)) } : [],
        new("list-checks", status.Open == 1 ? Text.T("tasks.Card.Open.One") : Text.T("tasks.Card.Open", status.Open)),
    ];
}
