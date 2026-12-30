using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Accounting.Business;

/// <summary>Entries as a kind of record (K-13): found by number, text, record and account, with the right to read the books.</summary>
internal sealed class JournalEntryRecords(AccountingScope scope, JournalService journal) : IRecordSource
{
    public string RecordType => AccountingNames.Entry;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => scope.May(AccountingRights.Read) && await journal.FindAsync(id, ct) is { } entry ? Summary(entry) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        scope.May(AccountingRights.Read) && !string.IsNullOrWhiteSpace(text) ? [.. (await journal.SearchAsync(text, max, ct)).Select(Summary)] : [];

    private RecordSummaryDto Summary(JournalEntryDto entry) => new(
        new RecordRef(RecordType, entry.Id), entry.Text, entry.Number + " \u00b7 " + entry.EntryDate.ToString("d", HomeClock.CultureOf(scope.Language)), AccountingModule.AccountingIcon);
}

/// <summary>Accounts as a kind of record: found by number and name; the history names them.</summary>
internal sealed class LedgerAccountSource(AccountingScope scope, AccountService accounts) : IRecordSource
{
    public string RecordType => AccountingNames.Account;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => scope.May(AccountingRights.Read) && await accounts.FindAsync(id, ct) is { } account ? Summary(account) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        scope.May(AccountingRights.Read) && !string.IsNullOrWhiteSpace(text) ? [.. (await accounts.SearchAsync(text, max, ct: ct)).Select(Summary)] : [];

    private RecordSummaryDto Summary(LedgerAccountDto account) =>
        new(new RecordRef(RecordType, account.Id), account.Number + " " + account.Name, scope.T("accounting.Type." + account.Type), AccountingModule.AccountingIcon);
}

/// <summary>The tab "Buchungen" at an invoice or credit note of either side, once it is booked or waits to be.</summary>
internal abstract class DocumentEntriesTab(AccountingScope scope, JournalService journal, UnpostedService unposted, string recordType) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "accounting.document";

    public string RecordType => recordType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!scope.May(AccountingRights.Read) || await scope.BooksAsync(ct) is null)
        {
            return [];
        }

        var count = await journal.CountOfRecordAsync(record.Id, ct);
        return count == 0 && (await unposted.OfRecordAsync(record.Id, ct)).Count == 0 ? []
            : [new RecordTabDto(Key, scope.T("accounting.Tab.Document"), AccountingModule.AccountingIcon, AccountingModule.DocumentPage + "?type=" + recordType + "&id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab at an invoice.</summary>
internal sealed class InvoiceEntriesTab(AccountingScope scope, JournalService journal, UnpostedService unposted) : DocumentEntriesTab(scope, journal, unposted, InvoicingDocuments.Invoice);

/// <summary>The tab at a credit note.</summary>
internal sealed class CreditNoteEntriesTab(AccountingScope scope, JournalService journal, UnpostedService unposted) : DocumentEntriesTab(scope, journal, unposted, InvoicingDocuments.CreditNote);

/// <summary>The tab at an invoice of a supplier.</summary>
internal sealed class PurchaseEntriesTab(AccountingScope scope, JournalService journal, UnpostedService unposted) : DocumentEntriesTab(scope, journal, unposted, PurchasingDocuments.Invoice);

/// <summary>The tab at a credit note of a supplier.</summary>
internal sealed class PurchaseCreditEntriesTab(AccountingScope scope, JournalService journal, UnpostedService unposted) : DocumentEntriesTab(scope, journal, unposted, PurchasingDocuments.CreditNote);

/// <summary>"Ergebnis des Jahres" on "Heute", with the VAT of the month below.</summary>
internal sealed class ResultTile(AccountingScope scope, LedgerReportService reports) : ITile
{
    public string Id => "accounting.result";

    public string? Permission => AccountingRights.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 490;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await scope.BooksAsync(ct) is null)
        {
            return null;
        }

        var result = (await reports.ResultAsync(await reports.YearStartAsync(context.Today, ct), context.Today, ct)).Result;
        var vat = (await reports.VatAsync(new DateOnly(context.Today.Year, context.Today.Month, 1), context.Today, ct)).Payable;
        return new TileDto(Id, TileKind.Kpi, context.Text("accounting.Tile.Result"))
        {
            Icon = AccountingModule.AccountingIcon,
            Href = AccountingModule.ReportsPage + "?report=result",
            Kpi = new KpiTile(context.Money(result), Note: context.Text("accounting.Tile.Vat", context.Money(vat))) { RawValue = result },
        };
    }
}

/// <summary>"Zu erledigen" (K-17): one point for all that is not booked; it comes back when something new is added.</summary>
internal sealed class UnpostedTodoSource(AccountingScope scope, UnpostedService unposted) : ITodoSource
{
    public const string Kind = "unposted";

    public string Module => ModuleIds.Accounting;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        List<string> live = [];
        if (scope.Actor.CompanyId is not null && await unposted.OpenAsync(ct) is { Count: > 0, Newest: { } newest } open)
        {
            var signal = new TodoSignal("accounting." + Kind + ":" + newest.ToString("D"), Module, Kind, open.Count == 1 ? "accounting.Todo.Unposted.One" : "accounting.Todo.Unposted")
            {
                Args = [open.Count.ToString(HomeClock.CultureOf(scope.Language))],
                ActionKey = "accounting.Todo.Unposted.Do",
                ActionHref = AccountingModule.UnpostedPage,
                Icon = AccountingModule.AccountingIcon,
                Severity = TodoSeverity.Info,
                DueDate = open.Oldest,
                Permission = AccountingRights.Read,
            };
            live.Add(signal.Key);
            await sink.RaiseAsync(signal, ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
