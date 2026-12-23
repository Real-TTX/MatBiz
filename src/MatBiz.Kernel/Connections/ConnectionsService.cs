using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// The connections of the installation (C-04): the cards of every package (<see cref="IConnectionCard"/>) in their order, with the count
/// "3 von 6 verbunden". For administrators of the installation only.
/// </summary>
public sealed class ConnectionsService(IBizHost host, IEnumerable<IConnectionCard> cards, ILogger<ConnectionsService> logger)
{
    /// <summary>The cards as they are known, without asking anybody outside.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task<ConnectionsOverviewDto> ListAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        var list = new List<ConnectionCardDto>();
        foreach (var card in Ordered())
        {
            list.Add(await card.DescribeAsync(ct));
        }

        return Overview(list);
    }

    /// <summary>
    /// Checks every connection that has something to check, one after the other, and returns the cards as they are afterwards. A check that
    /// fails unexpectedly goes to the log; the others still run.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task<ConnectionsOverviewDto> CheckAllAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        var list = new List<ConnectionCardDto>();
        foreach (var card in Ordered())
        {
            list.Add(await CheckedAsync(card, ct));
        }

        return Overview(list);
    }

    /// <summary>Checks the connection <paramref name="id"/> ("Prüfen" on its card, C-10) and returns the card as it is afterwards; null when no card has this id.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task<ConnectionCardDto?> CheckAsync(string? id, CancellationToken ct = default)
    {
        DemandAdministrator();
        return Ordered().FirstOrDefault(c => c.Id == id) is { } card ? await CheckedAsync(card, ct) : null;
    }

    private async Task<ConnectionCardDto> CheckedAsync(IConnectionCard card, CancellationToken ct)
    {
        var now = await card.DescribeAsync(ct);
        if (now.CanCheck)
        {
            try
            {
                now = await card.CheckAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogError(ex, "The check of the connection {Connection} failed.", card.Id);
            }
        }

        return now;
    }

    private static ConnectionsOverviewDto Overview(List<ConnectionCardDto> cards) =>
        new(cards, cards.Count(c => c.State == ConnectionState.Connected), cards.Count);

    private IEnumerable<IConnectionCard> Ordered() => cards
        .GroupBy(c => c.Id, StringComparer.Ordinal)
        .Select(g => g.Last())
        .OrderBy(c => c.Order)
        .ThenBy(c => c.Id, StringComparer.Ordinal);

    private void DemandAdministrator()
    {
        if (!host.Actor.IsAdmin)
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }
    }
}
