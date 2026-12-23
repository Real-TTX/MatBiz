using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Purchasing.Business;

/// <summary>The tab "Einkauf" at an item: where it is bought and at what price, for whoever may read purchasing.</summary>
internal sealed class ItemSourcesTab(PurchasingContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "purchasing.item";

    /// <summary>The page of the tab (<c>?id=</c> the item).</summary>
    public const string Page = "/purchasing/Item";

    public string RecordType => PurchasingModule.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return context.Actor.Has(PurchasingRights.Read) && await context.Items.FindAsync(record.Id, ct) is not null
            ? [new RecordTabDto(Key, Text.In(context.Actor.Language, "purchasing.Tab.Item"), PurchasingModule.OrderIcon, Page + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>The tab "Einkauf" at a contact that is a supplier: its conditions, its orders and what is known of it.</summary>
internal sealed class SupplierTab(PurchasingContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "purchasing.supplier";

    /// <summary>The page of the tab (<c>?id=</c> the contact).</summary>
    public const string Page = "/purchasing/Supplier";

    public string RecordType => PurchasingModule.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return context.Actor.Has(PurchasingRights.Read) && await context.Contacts.FindAsync(record.Id, ct) is { IsSupplier: true }
            ? [new RecordTabDto(Key, Text.In(context.Actor.Language, "purchasing.Tab.Supplier"), PurchasingModule.OrderIcon, Page + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>The conditions as a CSV file (K-21), as in the list. Whoever exports them also needs the right to read them: every row has a price.</summary>
internal sealed class ConditionExport(PurchasingContext context, ConditionService conditions) : IExportSource
{
    string IExportSource.Type => ConditionList.Id;

    public string LabelKey => "purchasing.Conditions.Title";

    public string Permission => PurchasingModule.Export;

    public string? ListId => ConditionList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct)
    {
        context.Demand(PurchasingRights.Read);
        return Task.FromResult<IReadOnlyList<string>>(
        [
            "purchasing.Column.ItemNumber", "purchasing.Column.Item", "purchasing.Column.SupplierNumber", "purchasing.Column.Supplier", "purchasing.Column.SupplierSku",
            "purchasing.Column.Price", "purchasing.Column.Currency", "purchasing.Column.MinQuantity", "purchasing.Column.LeadTime", "purchasing.Column.Preferred",
        ]);
    }

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var c in conditions.ExportAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                c.ItemNumber, c.ItemName, c.SupplierNumber, c.SupplierName, c.SupplierSku, c.Price.ToString("0.00##", CultureInfo.InvariantCulture), c.Currency,
                c.MinQuantity.ToString("0.###", CultureInfo.InvariantCulture), c.LeadTimeDays.ToString(CultureInfo.InvariantCulture),
                Text.In(context.Actor.Language, c.IsPreferred ? "purchasing.Yes" : "purchasing.No"),
            ];
        }
    }
}
