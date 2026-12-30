using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// Prices of the lists from a CSV file (K-21): list, item, from which quantity and price. A price the list has already for the item and the quantity gets the new amount;
/// the same one twice in a file is a fault of the file.
/// </summary>
internal sealed class PriceListLineImport(PricelistsScope scope, PriceListService lists) : IImportTarget
{
    private const string List = "list";

    private const string Number = "itemNumber";

    private const string Quantity = "minQuantity";

    private const string Price = "price";

    private readonly HashSet<(Guid List, Guid Item, decimal Quantity)> _checked = [];

    private readonly HashSet<(Guid List, Guid Item, decimal Quantity)> _imported = [];

    string IImportTarget.Type => PricelistNames.LinesTransfer;

    public string LabelKey => "pricelists.Lines.Title";

    public string Permission => PricelistRights.Write;

    public Task<IReadOnlyList<ImportField>> FieldsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportField>>(
    [
        new ImportField(List, "pricelists.Column.List", Required: true, HintKey: "pricelists.Import.List.Hint", Aliases: ["Preisliste", "K\u00fcrzel", "Price list", "Code"]),
        new ImportField(Number, "pricelists.Column.ItemNumber", Required: true, HintKey: "pricelists.Import.Number.Hint", Aliases: ["Artikel-Nr.", "Artikelnr.", "SKU"]),
        new ImportField(Quantity, "pricelists.Column.MinQuantity", HintKey: "pricelists.Import.Quantity.Hint", Aliases: ["Menge", "ab", "Quantity"]),
        new ImportField(Price, "pricelists.Column.Price", Required: true, HintKey: "pricelists.Import.Price.Hint", Aliases: ["VK", "Einzelpreis"]),
    ]);

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) => ImportRows.RunAsync(
        async () =>
        {
            var (_, input) = await ReadAsync(row, _checked, ct);
            await lists.ValidateLineAsync(input, ct);
            return null;
        },
        FieldOf);

    public Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) => ImportRows.RunAsync(
        async () =>
        {
            var (list, input) = await ReadAsync(row, _imported, ct);
            return (await lists.SaveLineAsync(list, input with { Id = await lists.LineOfAsync(list, input.ItemId, input.MinQuantity!.Value, ct) }, ct)).Id;
        },
        FieldOf);

    private async Task<(Guid List, PriceListLineInput Input)> ReadAsync(IReadOnlyDictionary<string, string?> row, HashSet<(Guid, Guid, decimal)> seen, CancellationToken ct)
    {
        string? Cell(string field) => row.GetValueOrDefault(field) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        var list = await lists.ByNameAsync(Cell(List) ?? throw PricelistError.Of("required", "pricelists.Error.ListRequired", List), List, ct);
        var number = Cell(Number) ?? throw PricelistError.Of("required", "pricelists.Error.ItemRequired", Number);
        var item = await scope.Items.FindByNumberAsync(number, ct) ?? throw PricelistError.Of("not_found", "pricelists.Error.NumberUnknown", Number, number);
        var quantity = Cell(Quantity) is { } from ? Amount(from, "invalid_quantity", "pricelists.Error.Quantity", Quantity) : 1m;
        var price = Amount(Cell(Price) ?? throw PricelistError.Of("required", "pricelists.Error.PriceRequired", Price), "invalid_price", "pricelists.Error.Price", Price);
        quantity = MatBiz.Domain.Rounding.Commercial(quantity, 3);
        return seen.Add((list, item.AppId, quantity))
            ? (list, new PriceListLineInput { ItemId = item.AppId, MinQuantity = quantity, Price = price })
            : throw PricelistError.Of("price_twice", "pricelists.Error.PriceTwice", Number);
    }

    private static decimal Amount(string text, string code, string key, string field) =>
        MatBill.Domain.Billing.Amount.TryParse(text, out var amount) ? amount : throw PricelistError.Of(code, key, field);

    private static string? FieldOf(string? property) => property switch
    {
        nameof(PriceListLineInput.ItemId) => Number,
        nameof(PriceListLineInput.MinQuantity) => Quantity,
        nameof(PriceListLineInput.Price) => Price,
        _ => property,
    };
}

/// <summary>The prices as a CSV file the import reads again: of the list the page shows (its filter <see cref="PriceListLines.ListFilter"/>), else of all.</summary>
internal sealed class PriceListLineExport(PriceListService lists) : IExportSource
{
    string IExportSource.Type => PricelistNames.LinesTransfer;

    public string LabelKey => "pricelists.Lines.Title";

    public string Permission => PricelistRights.Export;

    public string? ListId => PriceListLines.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "pricelists.Column.List", "pricelists.Column.ItemNumber", "pricelists.Column.Item", "pricelists.Column.MinQuantity", "pricelists.Column.Price", "pricelists.Column.Currency",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var line in lists.ExportAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                line.PriceListCode, line.ItemNumber, line.ItemName, Number(line.MinQuantity, "0.##"), Number(line.Price, "0.00"), line.Currency,
            ];
        }
    }

    // up to two places as asked, or all four: with three the import would read a separator of thousands
    private static string Number(decimal number, string format) => number.ToString(number == decimal.Round(number, 2) ? format : "0.0000", CultureInfo.InvariantCulture);
}
