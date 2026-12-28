using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Rental.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Rental.Business;

/// <summary>Rental contracts as a kind of record (K-13): found by number, customer and unit.</summary>
internal sealed class RentalContractSource(IBizHost host, RentalContractService contracts) : IRecordSource
{
    public string RecordType => RentalNames.ContractRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await contracts.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await contracts.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(RentalModule.Read);

    private RecordSummaryDto Summary(RentalContractDto found)
    {
        var culture = HomeClock.CultureOf(host.Actor.Language);
        return new RecordSummaryDto(
            new RecordRef(RecordType, found.Id),
            found.Number,
            string.Join(" \u00b7 ", new[] { found.ContactName, found.FromDate.ToString("d", culture) + " \u2013 " + found.ToDate.ToString("d", culture) }.Where(p => !string.IsNullOrEmpty(p))),
            RentalModule.ContractIcon);
    }
}

/// <summary>Units as a kind of record (K-13): found by number, name and serial number.</summary>
internal sealed class RentalUnitSource(IBizHost host, RentalUnitService units) : IRecordSource
{
    public string RecordType => RentalNames.UnitRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await units.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await units.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(RentalModule.Read);

    private RecordSummaryDto Summary(RentalUnitDto found) =>
        new(new RecordRef(RecordType, found.Id), found.Name, string.Join(" \u00b7 ", new[] { found.Number, found.SerialNumber }.Where(p => !string.IsNullOrEmpty(p))), RentalModule.UnitIcon);
}

/// <summary>Whom a contract is with: what leaves the stock for one goes to its customer.</summary>
internal sealed class RentalContacts(RentalDbContext db) : IRecordContacts
{
    public string RecordType => RentalNames.ContractRecord;

    public async Task<IReadOnlyDictionary<Guid, RecordContact>> ForAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.RentalContract.AsNoTracking().Where(c => ids.Contains(c.AppId)).ToDictionaryAsync(c => c.AppId, c => new RecordContact(c.ContactId, c.ContactName), ct);
}

/// <summary>
/// A customer with a contract that was reserved is kept as long as one with an invoice: the rent is still to be billed, and the contract names it. One that was given up keeps it when
/// money of a deposit came and went; without any there is nothing to prove.
/// </summary>
internal sealed class RentalContactUsage(RentalDbContext db) : IContactUsage
{
    public async Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default) =>
        await db.RentalContract.AsNoTracking()
            .Where(c => c.ContactId == contactAppId && c.Status != RentalStatus.Draft && (c.Status != RentalStatus.Cancelled || db.RentalDeposit.Any(d => d.ContractId == c.Id)))
            .MaxAsync(c => (DateOnly?)c.ToDate, ct);
}

/// <summary>The names of what the module adds to other records.</summary>
public static class RentalTabs
{
    /// <summary>The key of the tab "Mietvertr\u00e4ge" at a contact.</summary>
    public const string Contact = "rental.contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";
}

/// <summary>The tab "Mietvertr\u00e4ge" at a contact, with the number of those that hold units.</summary>
internal sealed class ContactRentalsTab(IBizHost host, RentalContractService contracts) : IRecordTabs
{
    public string RecordType => RentalTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(RentalModule.Read))
        {
            return [];
        }

        var count = await contracts.CountAsync(record.Id, ct);
        return [new RecordTabDto(RentalTabs.Contact, Text.In(host.Actor.Language, "rental.Tab.Contact"), RentalModule.ContractIcon, RentalModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>"Heute zur\u00fcck, heute raus" on "Heute" (K-18): what comes back and goes out today, and what should have before.</summary>
internal sealed class RentalTile(RentalContractService contracts) : ITile
{
    /// <summary>The rows it shows.</summary>
    public const int Rows = 5;

    public string Id => "rental.today";

    public string? Permission => RentalModule.Read;

    public TileSize Size => TileSize.Wide;

    public int Order => 480;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var today = await contracts.TodayAsync(ct);
        var rows = (await contracts.MovesAsync(today, ct)).Take(Rows).Select(m => new ListRow(
            [m.ContactName ?? m.Number, m.Day.ToString("d", context.Culture)],
            RentalModule.ContractPages + "/Details?id=" + m.Contract.ToString("D"),
            context.Text(m.IsReturn ? m.Day < today ? "rental.Tile.Late" : "rental.Tile.Return" : "rental.Tile.HandOut"),
            m.IsReturn && m.Day < today ? TileTone.Warn : TileTone.None)).ToList();
        return new TileDto(Id, TileKind.List, context.Text("rental.Tile"))
        {
            Icon = RentalModule.ContractIcon,
            Href = RentalModule.ContractPages,
            List = new ListTile([new ListColumn(context.Text("rental.Column.Contact")), new ListColumn(context.Text("rental.Tile.Day"))], rows),
        };
    }
}
