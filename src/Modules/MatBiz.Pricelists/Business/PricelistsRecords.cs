using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>The names of the tabs the module adds to other records.</summary>
public static class PricelistTabs
{
    /// <summary>"Preise" at a contact.</summary>
    public const string ContactPrices = "pricelists.contact";

    /// <summary>"Kreditlimit" at a contact.</summary>
    public const string ContactCredit = "pricelists.contactCredit";

    /// <summary>"Preislisten" at an item.</summary>
    public const string ItemLists = "pricelists.item";

    /// <summary>"Lagerplatz" at an item.</summary>
    public const string ItemBins = "pricelists.itemBins";
}

/// <summary>The price lists for the search, notifications and links.</summary>
internal sealed class PriceListSource(PricelistsScope scope, PriceListService lists) : IRecordSource
{
    public string RecordType => PricelistNames.ListRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await lists.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await lists.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => scope.Actor.CompanyId is not null && scope.Actor.Has(PricelistRights.Read);

    private RecordSummaryDto Summary(PriceListDto found) => new(new RecordRef(RecordType, found.Id), found.Name, found.Code, PricelistsModule.ListIcon);
}

/// <summary>The tab "Preise" at a contact, with the number of its price lists, also those of its price group.</summary>
internal sealed class ContactPricesTab(PricelistsScope scope, PriceListService lists) : IRecordTabs
{
    public string RecordType => PricelistsModule.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!scope.Actor.Has(PricelistRights.Read) || await scope.Contacts.FindAsync(record.Id, ct) is not { IsCustomer: true })
        {
            return [];
        }

        var count = (await lists.ForContactAsync(record.Id, ct)).Count;
        return [new RecordTabDto(PricelistTabs.ContactPrices, Text.In(scope.Actor.Language, "pricelists.Tab.Prices"), PricelistsModule.ListIcon, PricelistsModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab "Kreditlimit" at a customer, for whoever may see credits.</summary>
internal sealed class ContactCreditTab(PricelistsScope scope) : IRecordTabs
{
    public string RecordType => PricelistsModule.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return scope.Actor.Has(PricelistRights.Credit) && await scope.Contacts.FindAsync(record.Id, ct) is { IsCustomer: true }
            ? [new RecordTabDto(PricelistTabs.ContactCredit, Text.In(scope.Actor.Language, "pricelists.Tab.Credit"), PricelistsModule.CreditIcon, PricelistsModule.ContactCreditPage + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>The tab "Preislisten" at an item, with the number of its prices.</summary>
internal sealed class ItemListsTab(PricelistsScope scope, PriceListService lists) : IRecordTabs
{
    public string RecordType => PricelistsModule.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!scope.Actor.Has(PricelistRights.Read))
        {
            return [];
        }

        var count = (await lists.ForItemAsync(record.Id, ct)).Count;
        return [new RecordTabDto(PricelistTabs.ItemLists, Text.In(scope.Actor.Language, "pricelists.Tab.Lists"), PricelistsModule.ListIcon, PricelistsModule.ItemPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab "Lagerplatz" at goods, only with the module stock.</summary>
internal sealed class ItemBinsTab(PricelistsScope scope, BinService bins) : IRecordTabs
{
    public string RecordType => PricelistsModule.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return bins.Available && scope.Actor.Has(PricelistRights.Read) && await scope.Items.FindAsync(record.Id, ct) is { Kind: ItemKind.Goods }
            ? [new RecordTabDto(PricelistTabs.ItemBins, Text.In(scope.Actor.Language, "pricelists.Tab.Bins"), PricelistsModule.BinIcon, PricelistsModule.ItemBinsPage + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>The price lists for <c>GET changes</c> (K-16): the DTO of <c>GET lists/{id}</c>. A client that sees one anew reads its prices again.</summary>
internal sealed class PriceListChanges(PriceListService lists) : IChangeRecords
{
    public string RecordType => PricelistNames.ListRecord;

    public string? ReadPermission => PricelistRights.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => (await lists.ManyAsync(ids, ct)).ToDictionary(l => l.Id, l => (object)l);
}

/// <summary>The credits for <c>GET changes</c> (K-16): the DTO of <c>GET credit/{contactId}</c>. What is open changes with documents and payments, without a line here.</summary>
internal sealed class CreditChanges(CreditService credits) : IChangeRecords
{
    public string RecordType => PricelistsModule.CreditType;

    public string? ReadPermission => PricelistRights.Credit;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => (await credits.ManyAsync(ids, ct)).ToDictionary(c => c.ContactId, c => (object)c);
}

/// <summary>The bins for <c>GET changes</c> (K-16): the DTO of <c>GET bins/{id}</c>.</summary>
internal sealed class BinChanges(BinService bins) : IChangeRecords
{
    public string RecordType => PricelistNames.BinRecord;

    public string? ReadPermission => PricelistRights.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => (await bins.ManyAsync(ids, ct)).ToDictionary(b => b.Id, b => (object)b);
}

/// <summary>The key figure "\u00dcber dem Kreditlimit" on "Heute" (K-18), for whoever may see credits.</summary>
internal sealed class OverLimitTile(PricelistsScope scope, CreditService credits) : ITile
{
    public string Id => "pricelists.overLimit";

    public string? Permission => PricelistRights.Credit;

    public TileSize Size => TileSize.Small;

    public int Order => 132;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        // with "off" nobody is held against a limit
        if (scope.Settings.Get(PricelistsModule.LimitModeKey) == CreditLimitModes.Off)
        {
            return null;
        }

        var count = await credits.OverCountAsync(ct);
        return new TileDto(Id, TileKind.Kpi, context.Text("pricelists.Tile.Over"))
        {
            Icon = PricelistsModule.CreditIcon,
            Href = PricelistsModule.CreditPage + "?" + CreditList.ShowFilter + "=" + CreditList.Over,
            Kpi = new KpiTile(context.Number(count), Note: context.Text(count == 1 ? "pricelists.Tile.Over.One" : "pricelists.Tile.Over.Count")) { RawValue = count },
        };
    }
}

/// <summary>A contact or an item that is gone takes its prices, its credit and its bins along.</summary>
internal sealed class GoneHandler(GoneRecords records) : IEventHandler
{
    /// <summary>What the deletions of both modules say.</summary>
    private sealed record Gone(Guid AppId);

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object || envelope.Data.Deserialize<Gone>(BizJson.Options) is not { } gone || gone.AppId == Guid.Empty)
        {
            return;
        }

        if (envelope.Type == PricelistsModule.ItemDeleted)
        {
            await records.ItemAsync(gone.AppId, ct);
        }
        else
        {
            await records.ContactAsync(gone.AppId, ct);
        }
    }
}

/// <summary>Removes what belongs to a contact or an item that is gone.</summary>
internal sealed class GoneRecords(PricelistsScope scope, PriceListService lists, CreditService credits, BinService bins)
{
    private const int Portion = 500;

    public async Task ItemAsync(Guid item, CancellationToken ct)
    {
        await lists.ForgetAsync(null, item, ct);
        await bins.ForgetAsync(item, ct);
    }

    public async Task ContactAsync(Guid contact, CancellationToken ct)
    {
        await lists.ForgetAsync(contact, null, ct);
        await credits.ForgetAsync(contact, ct);
    }

    /// <summary>Looks for everything whose contact or item is gone. A module that does not answer says nothing about what is gone, so then nothing is removed.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var db = scope.Db;
        if (scope.Items is { Available: true } items)
        {
            var known = await db.PriceListLine.Select(l => l.ItemId).Union(db.ItemBin.Select(i => i.ItemId)).ToListAsync(ct);
            foreach (var portion in known.Chunk(Portion))
            {
                foreach (var gone in portion.Except((await items.FindManyAsync(portion, ct)).Select(i => i.AppId)))
                {
                    await ItemAsync(gone, ct);
                }
            }
        }

        if (scope.Contacts is { Available: true } contacts)
        {
            var known = await db.PriceListAssignment.Where(a => a.ContactId != null).Select(a => a.ContactId!.Value).Union(db.CreditAccount.Select(a => a.ContactId)).ToListAsync(ct);
            foreach (var portion in known.Chunk(Portion))
            {
                foreach (var gone in portion.Except((await contacts.FindManyAsync(portion, ct)).Select(c => c.AppId)))
                {
                    await ContactAsync(gone, ct);
                }
            }
        }
    }
}
