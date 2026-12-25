using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Pos.Business;

/// <summary>Sales as a kind of record (K-13): found by number, customer and amount, with the right to read them.</summary>
internal sealed class SaleSource(IBizHost host, SaleService sales) : IRecordSource
{
    public string RecordType => PosNames.Receipt;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await sales.FindAsync(id, ct) is { } sale ? Summary(sale) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await sales.ListAsync(new ListRequest { Search = text, PageSize = Math.Clamp(max, 1, 50) }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(PosRights.Read);

    private RecordSummaryDto Summary(PosSaleListItem sale)
    {
        var language = host.Actor.Language;
        var parts = new[] { Text.In(language, "pos.SaleKind." + sale.Kind), PosScope.Money(sale.Total, sale.Currency, language), sale.ContactName }.Where(p => !string.IsNullOrWhiteSpace(p));
        return new RecordSummaryDto(new RecordRef(RecordType, sale.Id), sale.Number, string.Join(" \u00b7 ", parts), PosModule.SalesIcon);
    }
}

/// <summary>Tills as a kind of record: the audit log names them.</summary>
internal sealed class RegisterSource(IBizHost host, RegisterService registers) : IRecordSource
{
    public string RecordType => PosNames.Register;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await registers.FindAsync(id, ct) is { } register ? Summary(register) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) => !May || string.IsNullOrWhiteSpace(text)
        ? []
        : [.. (await registers.ListAsync(ct)).Where(r => r.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)).Take(max).Select(Summary)];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(PosRights.Manage);

    private RecordSummaryDto Summary(PosRegisterDto register) => new(new RecordRef(RecordType, register.Id), register.Name, register.Code, PosModule.TillIcon);
}

/// <summary>Shifts as a kind of record: the audit log names them.</summary>
internal sealed class ShiftSource(IBizHost host, ShiftService shifts) : IRecordSource
{
    public string RecordType => PosNames.Shift;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await shifts.FindAsync(id, ct) is { } shift ? Summary(shift) : null;

    /// <summary>Nobody looks for a shift by a word: the list has filters.</summary>
    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecordSummaryDto>>([]);

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(PosRights.Read);

    private RecordSummaryDto Summary(PosShiftDto shift)
    {
        var language = host.Actor.Language;
        var day = HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(shift.OpenedAt, DateTimeKind.Utc)), host.Actor.TimeZone).ToString("d", HomeClock.CultureOf(language));
        var title = shift.ClosingNumber is { } number ? Text.In(language, "pos.Shift.Closing", number) : Text.In(language, "pos.Shift.Of", day);
        return new RecordSummaryDto(new RecordRef(RecordType, shift.Id), title, shift.RegisterName + " \u00b7 " + day, PosModule.ShiftsIcon);
    }
}

/// <summary>The key figure "Kasse heute" on "Heute": what the tills took in, less what was cancelled.</summary>
internal sealed class TodayTile(SaleService sales) : ITile
{
    public string Id => "pos.today";

    public string? Permission => PosRights.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 45;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (total, count) = await sales.DayAsync(context.Today, context.Currency, ct);
        return new TileDto(Id, TileKind.Kpi, context.Text("pos.Tile.Today"))
        {
            Icon = PosModule.TillIcon,
            Href = PosModule.SalesPage + "?" + SaleList.PeriodFilter + "=" + SaleList.Today,
            Kpi = new KpiTile(context.Money(total), Note: count == 1 ? context.Text("pos.Tile.Today.One") : string.Format(context.Culture, context.Text("pos.Tile.Today.Many"), count)) { RawValue = total },
        };
    }
}

/// <summary>The sales as a CSV file (K-21): what the list shows with its search, filters and sort.</summary>
internal sealed class SaleExport(SaleService sales, IBizHost host) : IExportSource
{
    public string Type => SaleList.Id;

    public string LabelKey => "pos.Sales.Title";

    public string Permission => PosRights.Read;

    public string? ListId => SaleList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
        ["pos.Column.Number", "pos.Column.Time", "pos.Column.Register", "pos.Column.Kind", "pos.Column.Original", "pos.Column.Contact", "pos.Column.Payment", "pos.Column.Currency", "pos.Column.Total"]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var s in sales.AllAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                s.Number,
                HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(s.FinishedAt, DateTimeKind.Utc)), host.Actor.TimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                s.RegisterName,
                Text.In(host.Actor.Language, "pos.SaleKind." + s.Kind),
                s.OriginalNumber,
                s.ContactName,
                string.Join(", ", s.Payments.Select(p => p.Label).Distinct(StringComparer.Ordinal)),
                s.Currency,
                s.Total.ToString("0.00", CultureInfo.InvariantCulture),
            ];
        }
    }
}

/// <summary>Whether receipts are signed (<see cref="PosModule.SignedFeature"/>): clients say then that the till is for practice only, or not.</summary>
internal sealed class SignedCondition(IReceiptSigner signer) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => Task.FromResult(signer.Available);
}
