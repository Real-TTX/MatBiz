using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "MatPaper" (C-07): where the company files copies of its invoices and fetches receipts. The connection belongs to the company the administrator works in;
/// drawn from what MatBiz knows, only "Prüfen" asks MatPaper.
/// </summary>
internal sealed class MatPaperCard(PaperConnectionService connection, IBizHost host) : IConnectionCard
{
    public string Id => PaperConnectionService.ConnectionId;

    public int Order => 42;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        var status = host.Actor.CompanyId is null ? null : await connection.StatusAsync(ct);
        var isConnected = status is { Connected: true };
        var failed = isConnected && status!.LastCheck?.MessageKey is not null;
        return new ConnectionCardDto(
            Id, "archive.Title", "archive.Card.Text", "file-text",
            !isConnected ? ConnectionState.NotConnected : failed ? ConnectionState.Problem : ConnectionState.Connected,
            Text.T(!isConnected ? "connections.State.NotConnected" : failed ? "connections.State.CheckFailed" : "connections.State.Connected"),
            PaperConnectionService.Page, isConnected ? "connections.Open" : "connections.Connect")
        {
            Facts =
            [
                new("upload", Text.T("archive.Card.Files")),
                new("download", Text.T("archive.Card.Pulls")),
                new("folder", Text.T("archive.Card.Replaces")),
            ],
            Hint = failed ? Text.T(status!.LastCheck!.MessageKey!) : status is { Connected: true, CanWrite: false } ? Text.T("archive.ReadOnly") : null,
            CanCheck = isConnected,
            CheckedAt = status?.LastCheck?.At,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        await connection.CheckAsync(ct);
        return await DescribeAsync(ct);
    }
}
