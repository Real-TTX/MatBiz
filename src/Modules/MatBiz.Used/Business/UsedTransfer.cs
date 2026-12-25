using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Transfer;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// Condition, serial number and margin scheme of items from a CSV file (K-21). A row finds its item by the number, and changes only what the file has columns for.
/// </summary>
internal sealed class UsedItemImport(UsedScope scope, UsedItemService pieces) : IImportTarget
{
    private const string Number = "itemNumber";

    private const string Condition = "condition";

    private const string Note = "conditionNote";

    private const string Serial = "serialNumber";

    private const string Unique = "isUnique";

    private const string Margin = "marginScheme";

    private const string Price = "purchasePrice";

    string IImportTarget.Type => UsedItemList.Id;

    public string LabelKey => "used.Items.Title";

    public string Permission => UsedRights.Write;

    public Task<IReadOnlyList<ImportField>> FieldsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportField>>(
    [
        new ImportField(Number, "used.Column.ItemNumber", Required: true, HintKey: "used.Import.Number.Hint", Aliases: ["Artikel-Nr.", "Artikelnr.", "SKU", "Number"]),
        new ImportField(Condition, "used.Field.Condition", HintKey: "used.Import.Condition.Hint"),
        new ImportField(Note, "used.Field.ConditionNote"),
        new ImportField(Serial, "used.Field.SerialNumber", Aliases: ["SN", "Serien-Nr."]),
        new ImportField(Unique, "used.Field.IsUnique", HintKey: "used.Import.YesNo.Hint"),
        new ImportField(Margin, "used.Field.MarginScheme", HintKey: "used.Import.YesNo.Hint", Aliases: ["\u00a7 25a", "\u00a725a"]),
        .. pieces.SeesPurchase ? new[] { new ImportField(Price, "used.Field.PurchasePrice") } : [],
    ]);

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) => ImportRows.RunAsync(
        async () =>
        {
            var (item, input) = await ReadAsync(row, ct);
            await pieces.ValidateAsync(item, input, ct);
            return null;
        },
        FieldOf);

    public Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) => ImportRows.RunAsync(
        async () =>
        {
            var (item, input) = await ReadAsync(row, ct);
            return (await pieces.SaveAsync(item, input, ct)).Id;
        },
        FieldOf);

    private async Task<(Guid Item, UsedItemInput Input)> ReadAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        // null: the file has no such column; an empty cell takes away what was there
        bool Has(string field) => row.GetValueOrDefault(field) is not null;
        string? Cell(string field) => row.GetValueOrDefault(field) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        var number = Cell(Number) ?? throw UsedError.Of("required", "used.Error.NumberRequired", Number);
        var item = await scope.Items.FindByNumberAsync(number, ct)
            ?? throw UsedError.Of("not_found", "used.Error.NumberUnknown", Number, number);
        if (item.Kind != ItemKind.Goods)
        {
            throw UsedError.Of("used_goods_only", "used.Error.GoodsOnly", Number);
        }

        var known = await scope.Db.UsedItem.AsNoTracking().SingleOrDefaultAsync(i => i.AppId == item.AppId, ct);
        return (item.AppId, new UsedItemInput
        {
            Condition = Has(Condition) ? await ConditionAsync(Cell(Condition), ct) : known?.Condition,
            ConditionNote = Has(Note) ? Cell(Note) : known?.ConditionNote,
            SerialNumber = Has(Serial) ? Cell(Serial) : known?.SerialNumber,
            IsUnique = Has(Unique) ? YesNo(Cell(Unique), Unique) : known?.IsUnique ?? false,
            MarginScheme = Has(Margin) ? YesNo(Cell(Margin), Margin) : known?.MarginScheme ?? false,
            PurchasePrice = !pieces.SeesPurchase ? null : Cell(Price) is { } price ? Amount(price) : known?.PurchasePrice,
            PurchaseDate = pieces.SeesPurchase ? known?.PurchaseDate : null,
        });
    }

    /// <summary>The key of a condition named by its key or its label; an unknown one stays as it is written and is refused by the service.</summary>
    private async Task<string?> ConditionAsync(string? text, CancellationToken ct) =>
        text is null ? null
        : (await scope.Lookups.ValuesAsync(UsedNames.ConditionLookup, includeInactive: true, ct))
            .FirstOrDefault(v => string.Equals(v.Key, text, StringComparison.OrdinalIgnoreCase) || string.Equals(v.Label, text, StringComparison.CurrentCultureIgnoreCase))?.Key
        ?? throw UsedError.Of("used_unknown_condition", "used.Error.UnknownCondition", nameof(UsedItemInput.Condition), text);

    private static bool YesNo(string? text, string field) => text?.ToUpperInvariant() switch
    {
        null or "NEIN" or "NO" or "N" or "0" or "FALSE" => false,
        "JA" or "YES" or "J" or "Y" or "1" or "X" or "TRUE" => true,
        _ => throw UsedError.Of("invalid", "used.Error.YesNo", field, text!),
    };

    private static decimal Amount(string text) =>
        MatBill.Domain.Billing.Amount.TryParse(text, out var amount) ? amount : throw UsedError.Of("invalid_price", "used.Error.Price", nameof(UsedItemInput.PurchasePrice));

    private static string? FieldOf(string? property) => property switch
    {
        nameof(UsedItemInput.Condition) => Condition,
        nameof(UsedItemInput.ConditionNote) => Note,
        nameof(UsedItemInput.SerialNumber) => Serial,
        nameof(UsedItemInput.IsUnique) => Unique,
        nameof(UsedItemInput.MarginScheme) => Margin,
        nameof(UsedItemInput.PurchasePrice) => Price,
        _ => property,
    };
}

/// <summary>The pieces as a CSV file, as in the list; what they cost has a column only for whoever may see it.</summary>
internal sealed class UsedItemExport(UsedScope scope, UsedItemService pieces) : IExportSource
{
    string IExportSource.Type => UsedItemList.Id;

    public string LabelKey => "used.Items.Title";

    public string Permission => UsedRights.Read;

    public string? ListId => UsedItemList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "used.Column.ItemNumber", "used.Column.Item", "used.Field.Condition", "used.Field.ConditionNote", "used.Field.SerialNumber", "used.Field.IsUnique", "used.Field.MarginScheme",
        "used.Column.Status", .. pieces.SeesPurchase ? new[] { "used.Field.PurchasePrice", "used.Field.PurchaseDate" } : [],
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        var language = scope.Actor.Language;
        string YesNo(bool value) => Text.In(language, value ? "used.Yes" : "used.No");
        await foreach (var p in pieces.ExportAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                p.ItemNumber, p.ItemName, p.ConditionName, p.ConditionNote, p.SerialNumber, YesNo(p.IsUnique), YesNo(p.MarginScheme), Text.In(language, "used.Status." + p.Status),
                .. pieces.SeesPurchase
                    ? new[] { Price(p.PurchasePrice), p.PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                    : [],
            ];
        }
    }

    /// <summary>Two places, or all four: with three the import would read a separator of thousands.</summary>
    private static string? Price(decimal? price) => price?.ToString(price == decimal.Round(price.Value, 2) ? "0.00" : "0.0000", CultureInfo.InvariantCulture);
}

/// <summary>
/// The margins of a period as a CSV file, for whoever may see them. The page gives the period along as filters (<see cref="From"/>, <see cref="To"/>,
/// <see cref="By"/>); without it is the current month.
/// </summary>
internal sealed class MarginExport(UsedScope scope, MarginService margins) : IExportSource
{
    string IExportSource.Type => MarginList.Id;

    public string LabelKey => "used.Margins.Title";

    public string Permission => UsedRights.Margin;

    public string? ListId => MarginList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "used.Column.Kind", "used.Column.Document", "used.Column.DocumentDate", "used.Column.SupplyDate", "used.Column.TaxDay", "used.Column.ItemNumber", "used.Column.Item", "used.Column.Quantity",
        "used.Column.SalePrice", "used.Column.PurchasePrice", "used.Column.Margin", "used.Column.Rate", "used.Column.MarginNet", "used.Column.MarginVat",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in margins.ExportAsync(MarginList.Read(query), ct))
        {
            yield return
            [
                Text.In(scope.Actor.Language, "used.Kind." + r.Kind), r.DocumentNumber, Day(r.DocumentDate), Day(r.SupplyDate), Day(r.TaxDay), r.ItemNumber, r.Name, r.Quantity.ToString("0.###", CultureInfo.InvariantCulture),
                Money(r.SalePrice), Money(r.PurchasePrice), Money(r.Margin), r.RatePercent.ToString("0.##", CultureInfo.InvariantCulture), Money(r.MarginNet), Money(r.MarginVat),
            ];
        }
    }

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
