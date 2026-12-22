namespace MatBiz.Contracts.Modules;

/// <summary>
/// The ids of the modules of MatBiz (ARCHITECTURE 4.4). An id is the Razor area, the segment of the API (<c>/api/apps/v1/&lt;id&gt;</c>),
/// the schema and the prefix of rights and events. <c>Requires</c> and <c>Uses</c> of a module name only these constants, so no module
/// needs a reference to another one.
/// </summary>
public static class ModuleIds
{
    // ------------------------------------------------------------------------------------------------------------- core modules

    /// <summary>Contacts: customers, suppliers, people.</summary>
    public const string Contacts = "contacts";

    /// <summary>Items and services.</summary>
    public const string Items = "items";

    /// <summary>Quotes and orders.</summary>
    public const string Sales = "sales";

    /// <summary>Invoices: e-invoices, credit notes.</summary>
    public const string Invoicing = "invoicing";

    /// <summary>Payments and dunning.</summary>
    public const string Payments = "payments";

    /// <summary>Tax: rates, VAT return, DATEV, GoBD.</summary>
    public const string Tax = "tax";

    /// <summary>Stock.</summary>
    public const string Stock = "stock";

    /// <summary>Purchasing: orders, goods receipt, incoming invoices.</summary>
    public const string Purchasing = "purchasing";

    /// <summary>Reports.</summary>
    public const string Reports = "reports";

    /// <summary>Documents (or MatPaper connected).</summary>
    public const string Documents = "documents";

    // ------------------------------------------------------------------------------------------------------------- extensions

    /// <summary>Sales channels.</summary>
    public const string Channels = "channels";

    /// <summary>Used goods (margin scheme, section 25a UStG).</summary>
    public const string Used = "used";

    /// <summary>Serial numbers and batches.</summary>
    public const string Tracking = "tracking";

    /// <summary>Subscriptions.</summary>
    public const string Subscriptions = "subscriptions";

    /// <summary>Projects and times.</summary>
    public const string Projects = "projects";

    /// <summary>Bank.</summary>
    public const string Bank = "bank";

    /// <summary>Measurements and building sites.</summary>
    public const string Site = "site";

    /// <summary>Production.</summary>
    public const string Production = "production";

    /// <summary>Service and maintenance.</summary>
    public const string Service = "service";

    /// <summary>Point of sale.</summary>
    public const string Pos = "pos";

    /// <summary>Accounting.</summary>
    public const string Accounting = "accounting";

    /// <summary>Rental.</summary>
    public const string Rental = "rental";

    /// <summary>Staff.</summary>
    public const string Staff = "staff";

    /// <summary>Automation.</summary>
    public const string Automation = "automation";

    /// <summary>Price lists and wholesale.</summary>
    public const string Pricelists = "pricelists";

    /// <summary>Assistant (MatAi).</summary>
    public const string Assistant = "assistant";

    // ------------------------------------------------------------------------------------------------------------- development

    /// <summary>The sample module: only in development and tests (<c>Modules:Sample</c>).</summary>
    public const string Sample = "sample";

    /// <summary>The ten core modules, in the order of the catalogue.</summary>
    public static IReadOnlyList<string> Core { get; } =
        [Contacts, Items, Sales, Invoicing, Payments, Tax, Stock, Purchasing, Reports, Documents];

    /// <summary>The sixteen extensions, in the order of the catalogue.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
    [
        Channels, Used, Tracking, Subscriptions, Projects, Bank, Site, Production, Service, Pos, Accounting, Rental, Staff, Automation,
        Pricelists, Assistant,
    ];

    /// <summary>The modules that exist only in development and tests.</summary>
    public static IReadOnlyList<string> Development { get; } = [Sample];

    /// <summary>Every id above.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>([.. Core, .. Extensions, .. Development], StringComparer.Ordinal);
}
