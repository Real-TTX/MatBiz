using MatBiz.Modules.Crm.Api;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Crm;

/// <summary>
/// CRM &amp; Kundenverwaltung: customers (companies and persons), their contact persons and their history. The reference module of MatBiz:
/// everything a module can bring is used here once.
/// </summary>
public sealed class CrmModule : MatBizModule
{
    public const string ModuleId = "crm";

    public override string Id => ModuleId;

    public override string Name => "CRM & Kunden";

    public override string Description => "Kunden (Firmen und Personen), Ansprechpartner und Verlauf.";

    public override string Version => "1.0.0";

    public override string Icon => "users";

    public static class Permissions
    {
        public const string Read = "crm.customers.read";
        public const string Write = "crm.customers.write";
        public const string Delete = "crm.customers.delete";
        public const string Export = "crm.customers.export";
    }

    /// <summary>The kinds of record of this module (custom fields, record pages).</summary>
    public static class Records
    {
        public const string Customer = "crm.customer";
        public const string Person = "crm.person";
    }

    public static class Lists
    {
        public const string Industry = "crm.industry";
        public const string Group = "crm.group";
        public const string Source = "crm.source";
        public const string Salutation = "crm.salutation";
    }

    public static class Events
    {
        public const string CustomerCreated = "crm.customer.created";
        public const string CustomerUpdated = "crm.customer.updated";
        public const string CustomerDeleted = "crm.customer.deleted";
        public const string NoteAdded = "crm.note.added";
        public const string PersonCreated = "crm.person.created";
        public const string PersonUpdated = "crm.person.updated";
        public const string PersonDeleted = "crm.person.deleted";
    }

    public static class Settings
    {
        public const string NumberPrefix = "numberPrefix";
        public const string NumberDigits = "numberDigits";
        public const string DefaultCountry = "defaultCountry";
        public const string RequireEmail = "requireEmail";
        public const string UseCreditLimit = "useCreditLimit";
        public const string DefaultCreditLimit = "defaultCreditLimit";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Kunden ansehen", "Kunden, Ansprechpartner und Verlauf lesen.", PlatformRole.User)
            .Permission(Permissions.Write, "Kunden bearbeiten", "Kunden und Ansprechpartner anlegen und ändern, Notizen schreiben.", PlatformRole.User)
            .Permission(Permissions.Delete, "Kunden löschen", "Kunden und Ansprechpartner löschen (nur Administratoren, solange es nicht freigegeben wird).")
            .Permission(Permissions.Export, "Kunden exportieren", "Die Kundenliste als CSV herunterladen.", PlatformRole.User)

            .Event<CustomerEventPayload>(Events.CustomerCreated, 1, "Ein Kunde wurde angelegt.")
            .Event<CustomerEventPayload>(Events.CustomerUpdated, 1, "Ein Kunde wurde geändert.")
            .Event<CustomerEventPayload>(Events.CustomerDeleted, 1, "Ein Kunde wurde gelöscht.")
            .Event<NoteEventPayload>(Events.NoteAdded, 1, "Im Verlauf eines Kunden wurde ein Eintrag geschrieben.")

            .Event<PersonEventPayload>(Events.PersonCreated, 1, "Eine Person wurde angelegt.")
            .Event<PersonEventPayload>(Events.PersonUpdated, 1, "Eine Person wurde geändert oder einer Firma zugeordnet (mit allen Firmen).")
            .Event<PersonEventPayload>(Events.PersonDeleted, 1, "Eine Person wurde gelöscht.")

            .CustomFields(Records.Customer, "Kunde")
            .CustomFields(Records.Person, "Person")
            .Lookup(Lists.Salutation, "Anrede", ("herr", "Herr"), ("frau", "Frau"), ("divers", "Divers"))
            .Lookup(Lists.Industry, "Branche", ("handel", "Handel"), ("handwerk", "Handwerk"), ("industrie", "Industrie"), ("it", "IT & Software"),
                ("logistik", "Logistik"), ("gastronomie", "Gastronomie & Hotellerie"), ("gesundheit", "Gesundheit"), ("oeffentlich", "Öffentliche Hand"),
                ("dienstleistung", "Dienstleistung"))
            .Lookup(Lists.Group, "Kundengruppe", ("a", "A-Kunde"), ("b", "B-Kunde"), ("c", "C-Kunde"), ("haendler", "Händler"), ("endkunde", "Endkunde"))
            .Lookup(Lists.Source, "Herkunft", ("empfehlung", "Empfehlung"), ("messe", "Messe"), ("website", "Website"), ("kaltakquise", "Kaltakquise"),
                ("bestand", "Bestandskunde"))

            .Setting(new SettingDefinition(Settings.NumberPrefix, "Präfix der Kundennummer", SettingType.Text)
            {
                Default = "K-", Max = 10, Pattern = "^[A-Za-z0-9-_/]*$", Group = "Kundennummern",
                Hint = "Steht vor der laufenden Nummer, z. B. K- für K-00042.",
            })
            .Setting(new SettingDefinition(Settings.NumberDigits, "Stellen der laufenden Nummer", SettingType.Number)
            {
                Default = "5", Min = 3, Max = 10, Required = true, Group = "Kundennummern",
            })
            .Setting(new SettingDefinition(Settings.DefaultCountry, "Land für neue Kunden", SettingType.Text)
            {
                Default = "DE", Pattern = "^[A-Z]{2}$", Group = "Neue Kunden", Hint = "Ländercode nach ISO 3166 (DE, AT, CH …).",
            })
            .Setting(new SettingDefinition(Settings.RequireEmail, "E-Mail-Adresse ist Pflicht", SettingType.Bool)
            {
                Default = "false", Group = "Neue Kunden",
            })
            .Setting(new SettingDefinition(Settings.UseCreditLimit, "Kreditlimit verwalten", SettingType.Bool)
            {
                Default = "false", Group = "Finanzen", Hint = "Zeigt das Feld Kreditlimit bei jedem Kunden.",
            })
            .Setting(new SettingDefinition(Settings.DefaultCreditLimit, "Standard-Kreditlimit (EUR)", SettingType.Number)
            {
                Min = 0, Max = 10_000_000, ShowIf = Settings.UseCreditLimit, Group = "Finanzen", Hint = "Wird bei neuen Kunden vorgeschlagen.",
            })

            .Menu("Vertrieb & Kunden", 10,
                new MenuEntry("Kunden", "/crm/Customers", "users", Permissions.Read),
                new MenuEntry("Personen", "/crm/Persons", "user", Permissions.Read))

            .RecordPage("crm.customer", "Kunde", "users", "/crm/Customers/Details?id={id}")
            .RecordPage("crm.person", "Person", "user", "/crm/Persons/Details?id={id}")
            .Database<CrmDbContext>(CrmDbContext.SchemaName)
            .DashboardTile<CustomerTile>()
            .Search<CustomerSearch>()
            .Search<PersonSearch>()
            .Share<CustomerShare>();

        foreach (var type in SupplierRoles.Events)
        {
            module.On<SupplierRoles>(type);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<CustomerService>();
        services.AddScoped<PersonService>();
        services.AddScoped<IImportTarget, CustomerImport>();
        services.AddScoped<IExportSource, CustomerExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => CrmApi.Map(api);
}
