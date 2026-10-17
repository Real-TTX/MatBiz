using MatBiz.Modules.Accounting.Api;
using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Accounting;

/// <summary>
/// Finanzen &amp; Buchhaltung: double-entry bookkeeping on a chart of accounts (the SKR03 accounts a trading company needs first). Issued invoices,
/// credit notes and payments of the module "invoicing" are booked from their events, each once; other entries by hand. Reports: the ledger of an
/// account, the trial balance, the VAT of a period, the profit. Entries are never changed: a mistake is reversed. A period can be closed.
/// </summary>
public sealed class AccountingModule : MatBizModule
{
    public const string ModuleId = "accounting";

    public override string Id => ModuleId;

    public override string Name => "Buchhaltung";

    public override string Description => "Doppelte Buchführung mit Kontenrahmen, Journal, Auswertungen und Umsatzsteuer.";

    public override string Version => "1.0.0";

    public override string Icon => "layers";

    public static class Permissions
    {
        public const string Read = "accounting.read";
        public const string Book = "accounting.book";
        public const string Manage = "accounting.manage";
        public const string Export = "accounting.export";
    }

    public static class Events
    {
        public const string EntryPosted = "accounting.entry.posted";
    }

    public static class Settings
    {
        public const string ClosedUntil = "closedUntil";
        public const string BookInvoices = "bookInvoices";
    }

    public static readonly string[] SourceEvents = ["invoicing.invoice.issued", "invoicing.payment.received"];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Buchhaltung ansehen", "Journal, Konten und Auswertungen sehen.")
            .Permission(Permissions.Book, "Buchen", "Buchungen von Hand erfassen und stornieren.")
            .Permission(Permissions.Manage, "Kontenrahmen verwalten", "Konten anlegen und Zeiträume festschreiben.")
            .Permission(Permissions.Export, "Buchungen exportieren", "Das Journal als CSV herunterladen.")

            .Event<EntryEventPayload>(Events.EntryPosted, 1, "Ein Buchungssatz wurde gebucht.")

            .Setting(new SettingDefinition(Settings.BookInvoices, "Rechnungen und Zahlungen automatisch buchen", SettingType.Bool) { Default = "true", Group = "Automatik" })
            .Setting(new SettingDefinition(Settings.ClosedUntil, "Festgeschrieben bis", SettingType.Text)
            {
                Max = 10, Pattern = "^(\\d{4}-\\d{2}-\\d{2})?$", Group = "Abschluss", Hint = "Datum (JJJJ-MM-TT): bis dahin wird nichts mehr gebucht, auch nicht automatisch.",
            })

            .Menu("Finanzen", 50,
                new MenuEntry("Journal", "/accounting", "history", Permissions.Read),
                new MenuEntry("Konten", "/accounting/Accounts", "layers", Permissions.Read),
                new MenuEntry("Auswertungen", "/accounting/Reports", "file-text", Permissions.Read))

            .RecordPage("accounting.entry", "Buchung", "history", "/accounting/Entry?id={id}")
            .Database<AccountingDbContext>(AccountingDbContext.SchemaName)
            .DashboardTile<AccountingTile>();

        foreach (var type in SourceEvents)
        {
            module.On<InvoiceBooker>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<AccountingService>();
        services.AddScoped<IExportSource, JournalExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => AccountingApi.Map(api);
}
