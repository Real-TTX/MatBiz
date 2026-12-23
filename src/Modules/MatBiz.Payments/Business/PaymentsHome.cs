using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Payments.Business;

/// <summary>The key figure "Überfällig" on "Heute" (K-18): what should have been paid already. The amounts are those of invoices, so it needs the right to read them too.</summary>
internal sealed class OverdueTile(OpenItemService items) : ITile
{
    public string Id => "payments.overdue";

    public string? Permission => PaymentsModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 125;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!items.MayRead)
        {
            return null;
        }

        var sums = (await items.SummaryAsync(null, ct)).Sums;

        // the sum in the currency of the company; other currencies stand beside it, never added up with it
        var own = sums.FirstOrDefault(s => string.Equals(s.Currency, context.Currency, StringComparison.OrdinalIgnoreCase));
        var others = sums.Where(s => s != own && s.Overdue > 0m).Select(s => HomeClock.Money(s.Overdue, s.Currency, context.Culture)).ToList();
        var count = sums.Sum(s => s.OverdueCount);
        var note = count switch
        {
            0 => context.Text("payments.Tile.Overdue.None"),
            1 => context.Text("payments.Tile.Overdue.One"),
            _ => context.Text("payments.Tile.Overdue.Count", context.Number(count)),
        };
        return new TileDto(Id, TileKind.Kpi, context.Text("payments.Tile.Overdue"))
        {
            Icon = "clock",
            Href = PaymentsModule.OpenItemPages + "?status=" + OpenItemList.Overdue,
            Kpi = new KpiTile(context.Money(own?.Overdue ?? 0m), Note: others.Count == 0 ? note : note + " \u00b7 " + string.Join(" \u00b7 ", others)) { RawValue = own?.Overdue ?? 0m },
        };
    }
}

/// <summary>The open items as a CSV file (K-21): what the list shows with its search, filters and sort; without the right to read contacts their columns stay empty.</summary>
internal sealed class OpenItemExport(OpenItemService items, IBizHost host) : IExportSource
{
    public string Type => OpenItemList.Id;

    public string LabelKey => "payments.OpenItems.Title";

    public string Permission => PaymentsModule.Read;

    public string? ListId => OpenItemList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "payments.Column.Document", "payments.Column.ContactNumber", "payments.Column.Contact", "payments.Column.Date", "payments.Column.Due", "payments.Column.Currency",
        "payments.Column.Amount", "payments.Column.Paid", "payments.Column.Discount", "payments.Column.WrittenOff", "payments.Column.Offset", "payments.Column.Open",
        "payments.Column.Dunning",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var i in items.AllAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                i.DocumentNumber,
                i.ContactNumber,
                i.ContactName,
                Day(i.DocumentDate),
                Day(i.DueDate),
                i.Currency,
                Money(i.Amount),
                Money(i.Paid),
                Money(i.Discount),
                Money(i.WrittenOff),
                Money(i.Offset + i.Credited),
                Money(i.Open),
                i.DunningName ?? (i.Block is null ? null : Text.In(host.Actor.Language, "payments.State.Blocked")),
            ];
        }
    }

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
