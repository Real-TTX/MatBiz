using MatBiz.Modules.Invoicing.Api;
using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Invoicing;

/// <summary>
/// Rechnungen: invoices (also from a sales order, with its lines) and credit notes that cancel them. Issuing fixes an invoice and gives it the next
/// number without gaps; payments (also in parts) settle it; due dates make the overdue ones visible. Customers, articles and orders come from the
/// events of crm, products and sales (read models of this module). The accounting module books invoices and payments from the events of this one.
/// </summary>
public sealed class InvoicingModule : MatBizModule
{
    public const string ModuleId = "invoicing";

    public override string Id => ModuleId;

    public override string Name => "Rechnungen";

    public override string Description => "Rechnungen und Gutschriften mit Zahlungseingängen und offenen Posten.";

    public override string Version => "1.0.0";

    public override string Icon => "receipt";

    public static class Permissions
    {
        public const string Read = "invoicing.read";
        public const string Write = "invoicing.write";
        public const string Issue = "invoicing.issue";
        public const string Payments = "invoicing.payments";
        public const string Export = "invoicing.export";
    }

    public static class Records
    {
        public const string Invoice = "invoicing.invoice";
    }

    public static class Events
    {
        public const string InvoiceIssued = "invoicing.invoice.issued";
        public const string InvoicePaid = "invoicing.invoice.paid";
        public const string InvoiceCancelled = "invoicing.invoice.cancelled";
        public const string PaymentReceived = "invoicing.payment.received";
    }

    public static class Settings
    {
        public const string InvoicePrefix = "invoicePrefix";
        public const string CreditPrefix = "creditPrefix";
        public const string NumberDigits = "numberDigits";
        public const string PaymentTermDays = "paymentTermDays";
        public const string CompanyName = "companyName";
        public const string CompanyAddress = "companyAddress";
        public const string CompanyTaxId = "companyTaxId";
        public const string BankDetails = "bankDetails";
    }

    public static readonly string[] CatalogEvents =
    [
        "crm.customer.created", "crm.customer.updated", "crm.customer.deleted",
        "products.product.created", "products.product.updated", "products.product.deleted",
        "sales.order.created", "sales.order.confirmed", "sales.order.completed", "sales.order.cancelled",
    ];

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Rechnungen ansehen", "Rechnungen, Gutschriften und Zahlungen lesen und drucken.", PlatformRole.User)
            .Permission(Permissions.Write, "Rechnungen vorbereiten", "Entwürfe anlegen und ändern.", PlatformRole.User)
            .Permission(Permissions.Issue, "Rechnungen ausstellen", "Rechnungen festschreiben (Nummer vergeben) und mit Gutschrift stornieren.")
            .Permission(Permissions.Payments, "Zahlungen erfassen", "Zahlungseingänge buchen.")
            .Permission(Permissions.Export, "Rechnungen exportieren", "Die Liste als CSV herunterladen.")

            .Event<InvoiceEventPayload>(Events.InvoiceIssued, 1, "Eine Rechnung oder Gutschrift wurde ausgestellt (festgeschrieben).")
            .Event<InvoiceEventPayload>(Events.InvoicePaid, 1, "Eine Rechnung ist vollständig bezahlt.")
            .Event<InvoiceEventPayload>(Events.InvoiceCancelled, 1, "Eine Rechnung wurde durch eine Gutschrift storniert.")
            .Event<PaymentEventPayload>(Events.PaymentReceived, 1, "Eine Zahlung zu einer Rechnung ist eingegangen.")

            .Setting(new SettingDefinition(Settings.InvoicePrefix, "Präfix der Rechnungsnummer", SettingType.Text) { Default = "RE-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Nummern" })
            .Setting(new SettingDefinition(Settings.CreditPrefix, "Präfix der Gutschriftnummer", SettingType.Text) { Default = "GS-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Nummern" })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number) { Default = "5", Min = 3, Max = 10, Required = true, Group = "Nummern" })
            .Setting(new SettingDefinition(Settings.PaymentTermDays, "Zahlungsziel (Tage)", SettingType.Number) { Default = "14", Min = 0, Max = 120, Required = true, Group = "Zahlung" })
            .Setting(new SettingDefinition(Settings.BankDetails, "Bankverbindung auf Rechnungen", SettingType.Text)
            {
                Max = 300, Group = "Zahlung", Hint = "z. B. Kieler Bank · IBAN DE12 3456 7890 1234 5678 90 · BIC KIELDE21",
            })
            .Setting(new SettingDefinition(Settings.CompanyName, "Firmenname", SettingType.Text) { Max = 100, Group = "Pflichtangaben" })
            .Setting(new SettingDefinition(Settings.CompanyAddress, "Anschrift des Unternehmens", SettingType.Text) { Max = 200, Group = "Pflichtangaben" })
            .Setting(new SettingDefinition(Settings.CompanyTaxId, "USt-IdNr. oder Steuernummer", SettingType.Text) { Max = 50, Group = "Pflichtangaben" })

            .Menu("Finanzen", 50,
                new MenuEntry("Rechnungen", "/invoicing", "receipt", Permissions.Read))

            .RecordPage("invoicing.invoice", "Rechnung", "receipt", "/invoicing/Details?id={id}")
            .CustomFields(Records.Invoice, "Rechnung")
            .Database<InvoicingDbContext>(InvoicingDbContext.SchemaName)
            .DashboardTile<InvoicingTile>()
            .Search<InvoicingSearch>();

        foreach (var type in CatalogEvents)
        {
            module.On<InvoicingCatalog>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<InvoicingService>();
        services.AddScoped<IExportSource, InvoicingExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => InvoicingApi.Map(api);
}
