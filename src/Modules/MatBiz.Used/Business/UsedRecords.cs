using System.Globalization;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Used.Business;

/// <summary>The names of what the module adds to an item.</summary>
public static class UsedTabs
{
    /// <summary>The key of the tab "Gebrauchtware".</summary>
    public const string Item = "used.item";

    /// <summary>The key of the action "Ankaufbeleg erstellen".</summary>
    public const string Voucher = "used.newVoucher";

    /// <summary>The kind of record of the module items.</summary>
    public const string ItemType = "items.item";
}

/// <summary>
/// Pieces as a kind of record (K-13): a notification or an entry of the log leads to one. The search finds them by their serial number; by name and number it finds the
/// item itself.
/// </summary>
internal sealed class UsedItemSource(UsedScope scope, UsedItemService pieces) : IRecordSource
{
    public string RecordType => UsedNames.ItemRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await pieces.GetAsync(id, ct) is { Revision: > 0 } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text)
            ? [.. (await pieces.ListAsync(new ListRequest { Search = text, PageSize = ListRequest.MaxPageSize }, ct)).Items
                .Where(i => i.SerialNumber?.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase) == true).Take(max).Select(Summary)]
            : [];

    private bool May => scope.Actor.CompanyId is not null && scope.Actor.Has(UsedRights.Read);

    private RecordSummaryDto Summary(UsedItemDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.ItemName ?? string.Empty,
        string.Join(" \u00b7 ", new[] { found.ConditionName, found.SerialNumber }.Where(p => !string.IsNullOrEmpty(p))),
        UsedModule.PieceIcon);
}

/// <summary>The vouchers for the search, for links and for reference fields: only for whoever may see what was paid.</summary>
internal sealed class VoucherSource(UsedScope scope) : IRecordSource
{
    public string RecordType => UsedDocuments.Voucher;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        May && await scope.Documents.GetAsync(id, ct) is { TypeId: UsedDocuments.Voucher } document ? Summary(id, document.Number, document.Contact?.Name) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text)
            ? [.. (await scope.Documents.ListAsync(new DocumentQuery(UsedDocuments.Voucher, text, Page: new PageQuery(1, max)), ct)).Items.Take(max).Select(d => Summary(d.Id, d.Number, d.ContactName))]
            : [];

    private bool May => scope.Actor.CompanyId is not null && scope.Actor.Has(UsedRights.Margin);

    private RecordSummaryDto Summary(Guid id, string? number, string? contact) =>
        new(new RecordRef(RecordType, id), Text.In(scope.Actor.Language, "used.Record.VoucherTitle", number ?? string.Empty).TrimEnd(), contact, UsedModule.VoucherIcon);
}

/// <summary>The files at a voucher (the signed paper, a copy of the seller's receipt): whoever reads the voucher sees them, whoever writes vouchers adds and removes them.</summary>
internal sealed class VoucherAttachments(UsedScope scope) : IAttachmentAccess
{
    public string RecordType => UsedDocuments.Voucher;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        var actor = scope.Actor;
        if (actor.CompanyId is null || !actor.Has(UsedRights.Margin) || (await scope.Documents.TypesAsync(ct)).All(t => t.Id != UsedDocuments.Voucher))
        {
            return AttachmentRights.None;
        }

        return await scope.Documents.GetAsync(recordId, ct) is { TypeId: UsedDocuments.Voucher } ? new AttachmentRights(true, actor.Has(UsedRights.Voucher)) : AttachmentRights.None;
    }
}

/// <summary>The tab "Gebrauchtware" at goods.</summary>
internal sealed class UsedItemTab(UsedScope scope) : IRecordTabs
{
    public string RecordType => UsedTabs.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return scope.Actor.Has(UsedRights.Read) && await scope.Items.FindAsync(record.Id, ct) is { Kind: ItemKind.Goods }
            ? [new RecordTabDto(UsedTabs.Item, Text.In(scope.Actor.Language, "used.Tab.Item"), UsedModule.PieceIcon, UsedModule.ItemPage + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>"Ankaufbeleg erstellen" at goods the company can buy: not at a single piece it has already.</summary>
internal sealed class NewVoucherAction(UsedScope scope, UsedItemService pieces) : IRecordActions
{
    public string RecordType => UsedTabs.ItemType;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        // offered where somebody described the item as used goods; every other item would show it for nothing
        return scope.Actor.Has(UsedRights.Read) && scope.Actor.Has(UsedRights.Voucher) && scope.Actor.Has(UsedRights.Margin)
            && await pieces.GetAsync(record.Id, ct) is { Revision: > 0 } piece && !(piece is { IsUnique: true, Status: UsedItemStatus.Available, VoucherId: not null })
            ?
            [
                new RecordActionDto(
                    UsedTabs.Voucher, Text.In(scope.Actor.Language, "used.Action.NewVoucher"), UsedModule.VoucherIcon, UsedModule.VoucherPages + "/New?item=" + record.Id.ToString("D")),
            ]
            : [];
    }
}

/// <summary>The pieces for <c>GET changes</c> (K-16): the DTO of <c>GET used/items/{id}</c>, with what the one who asks may see.</summary>
internal sealed class UsedItemChanges(UsedItemService pieces) : IChangeRecords
{
    public string RecordType => UsedNames.ItemRecord;

    public string? ReadPermission => UsedRights.Read;

    public string? View => pieces.SeesPurchase ? UsedRights.Margin : null;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => (await pieces.ManyAsync(ids, ct)).ToDictionary(p => p.Id, p => (object)p);
}

/// <summary>"Zu erledigen": sales under the margin scheme whose purchase price nobody knows; without it the figures of their period are too low.</summary>
internal sealed class GapTodoSource(MarginService margins) : ITodoSource
{
    /// <summary>The kind of the point.</summary>
    public const string Kind = "used.gap";

    /// <summary>Its key.</summary>
    public const string Key = "used.gaps";

    public string Module => ModuleIds.Used;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var count = await margins.GapsAsync(ct);
        if (count > 0 && await margins.FirstGapAsync(ct) is { } first)
        {
            await sink.RaiseAsync(
                new TodoSignal(Key, Module, Kind, count == 1 ? "used.Todo.Gap.One" : "used.Todo.Gap")
                {
                    Args = [count.ToString(CultureInfo.InvariantCulture)],
                    ActionKey = "used.Todo.Gap.Open",
                    ActionHref = UsedModule.MarginPage + "?from=" + new DateOnly(first.Year, first.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Icon = UsedModule.MarginIcon,
                    Severity = TodoSeverity.Warn,
                    Permission = UsedRights.Margin,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, count > 0 ? [Key] : [], ct);
    }
}
