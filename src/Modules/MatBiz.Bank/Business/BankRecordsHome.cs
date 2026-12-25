using System.Globalization;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Bank.Business;

/// <summary>Movements as a kind of record (K-13): found by counterparty, purpose and amount, with the right to read them.</summary>
internal sealed class TransactionSource(IBizHost host, MatchingService matching) : IRecordSource
{
    public string RecordType => BankNames.TransactionRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await matching.FindAsync(id, ct) is { } movement ? Summary(movement) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await matching.SearchAsync(text, max, ct)).Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(BankRights.Read);

    private RecordSummaryDto Summary(BankTransactionDto movement)
    {
        var language = host.Actor.Language;
        var purpose = movement.Purpose is { Length: > 80 } long1 ? long1[..80] : movement.Purpose;
        var parts = new[] { BankText.Day(movement.BookingDate, language), BankText.Money(movement.Amount, movement.Currency, language), purpose }.Where(p => !string.IsNullOrWhiteSpace(p));
        return new RecordSummaryDto(
            new RecordRef(RecordType, movement.Id), movement.CounterpartyName ?? Text.In(language, "bank.Unnamed"), string.Join(" \u00b7 ", parts), BankModule.BankIcon);
    }
}

/// <summary>Accounts as a kind of record: the audit log names them.</summary>
internal sealed class AccountSource(IBizHost host, BankAccountService accounts) : IRecordSource
{
    public string RecordType => BankNames.AccountRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await accounts.FindAsync(id, ct) is { } account ? Summary(account) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!May || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var iban = text.Replace(" ", string.Empty, StringComparison.Ordinal);
        return [.. (await accounts.ListAsync(ct)).Where(a => a.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) || a.Iban?.Contains(iban, StringComparison.OrdinalIgnoreCase) == true).Take(max).Select(Summary)];
    }

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(BankRights.Read);

    private RecordSummaryDto Summary(StatementAccountDto account) =>
        new(new RecordRef(RecordType, account.Id), account.Name, Domain.Companies.Iban.Format(account.Iban), BankModule.BankIcon);
}

/// <summary>The names of the tabs the module adds.</summary>
public static class BankTabs
{
    /// <summary>The key of the tab "Bankumsätze" at an invoice of either side.</summary>
    public const string Document = "bank.document";
}

/// <summary>The tab at an invoice movements paid, with their number; none while there is no movement.</summary>
internal abstract class DocumentMovementsTab(IBizHost host, MatchingService matching, string recordType, BankItemKind kind) : IRecordTabs
{
    public string RecordType => recordType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (host.Actor.CompanyId is null || !host.Actor.Has(BankRights.Read) || (await matching.OfDocumentAsync(kind, record.Id, ct)).Count is not (> 0 and var count))
        {
            return [];
        }

        return [new RecordTabDto(BankTabs.Document, Text.In(host.Actor.Language, "bank.Tab.Document"), BankModule.BankIcon, BankModule.DocumentPage + "?kind=" + kind + "&id=" + record.Id.ToString("D"), count)];
    }
}

/// <summary>The tab at an invoice to a customer.</summary>
internal sealed class InvoiceMovementsTab(IBizHost host, MatchingService matching) : DocumentMovementsTab(host, matching, InvoicingDocuments.Invoice, BankItemKind.Invoice);

/// <summary>The tab at an invoice of a supplier.</summary>
internal sealed class IncomingMovementsTab(IBizHost host, MatchingService matching) : DocumentMovementsTab(host, matching, PurchasingDocuments.Invoice, BankItemKind.Incoming);

/// <summary>The tab at a credit note of a supplier.</summary>
internal sealed class CreditNoteMovementsTab(IBizHost host, MatchingService matching) : DocumentMovementsTab(host, matching, PurchasingDocuments.CreditNote, BankItemKind.Incoming);

/// <summary>The key figure "Offene Umsätze" on "Heute": what waits to be assigned.</summary>
internal sealed class OpenMovementsTile(MatchingService matching) : ITile
{
    public string Id => "bank.open";

    public string? Permission => BankRights.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 130;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var open = (await matching.CountsAsync(null, ct)).GetValueOrDefault(BankTransactionState.Open);
        return new TileDto(Id, TileKind.Kpi, context.Text("bank.Tile.Open"))
        {
            Icon = BankModule.BankIcon,
            Href = BankModule.Pages + "?" + TransactionList.StateFilter + "=" + BankTransactionState.Open,
            Kpi = new KpiTile(context.Number(open), Note: context.Text(open == 0 ? "bank.Tile.Open.None" : "bank.Tile.Open.Some")) { RawValue = open },
        };
    }
}

/// <summary>The movements as a CSV file (K-21): what the list shows with its search, filters and sort.</summary>
internal sealed class TransactionExport(MatchingService matching, IBizHost host) : IExportSource
{
    public string Type => TransactionList.Id;

    public string LabelKey => "bank.Transactions.Title";

    public string Permission => BankRights.Read;

    public string? ListId => TransactionList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "bank.Column.Date", "bank.Column.ValueDate", "bank.Column.Account", "bank.Column.Name", "bank.Column.Iban", "bank.Column.Purpose", "bank.Column.Currency", "bank.Column.Amount",
        "bank.Column.Assigned", "bank.Column.State", "bank.Column.Documents", "bank.Column.Note",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var t in matching.AllAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                Day(t.BookingDate),
                Day(t.ValueDate),
                t.AccountName,
                t.CounterpartyName,
                t.CounterpartyIban,
                t.Purpose,
                t.Currency,
                Money(t.Amount),
                Money(t.Assigned),
                Text.In(host.Actor.Language, "bank.State." + t.State),
                string.Join(", ", t.Allocations.Where(a => a is { TakenBack: false, DocumentNumber: not null }).Select(a => a.DocumentNumber)),
                t.Note,
            ];
        }
    }

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>A payment the bank booked was taken back at the invoice: its movement waits again.</summary>
internal sealed class ReversalHandler(MatchingService matching) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Type == PurchasingEvents.PaymentReversed)
        {
            return matching.FollowReversalAsync(BankItemKind.Incoming, envelope.DataAs<SupplierPaymentEvent>().ReversesId, ct);
        }

        return envelope.DataAs<ReceivedPaymentDto>().ReversesId is { } payment ? matching.FollowReversalAsync(BankItemKind.Invoice, payment, ct) : Task.CompletedTask;
    }
}
