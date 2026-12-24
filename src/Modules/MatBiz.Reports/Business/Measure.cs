using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Reports;

namespace MatBiz.Reports.Business;

/// <summary>
/// A figure: what it adds up, whose data it is and who may see it. A person sees a figure only when the module it comes from lets them read the documents
/// it is made of, so the reports show nobody more than those modules do. A new figure is a line in <see cref="All"/>.
/// </summary>
/// <param name="Name">Its name (<see cref="ReportMeasures"/>).</param>
/// <param name="Kind">The single values it adds up.</param>
/// <param name="ModuleId">The module they come from; while it is off, the figure is not there.</param>
/// <param name="Right">The right of that module to read the documents.</param>
internal sealed record Measure(string Name, FactKind Kind, string ModuleId, string Right)
{
    /// <summary>The right of the module invoicing to read invoices with their amounts and lines.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module sales to read orders.</summary>
    public const string ReadOrders = "sales.orders.read";

    /// <summary>The right of the module payments to read payments.</summary>
    public const string ReadPayments = "payments.read";

    /// <summary>Every figure, in the order the page shows them.</summary>
    public static IReadOnlyList<Measure> All { get; } =
    [
        new(ReportMeasures.Revenue, FactKind.Revenue, ModuleIds.Invoicing, ReadInvoices),
        new(ReportMeasures.Orders, FactKind.OrderIntake, ModuleIds.Sales, ReadOrders),
        new(ReportMeasures.Payments, FactKind.Payment, ModuleIds.Payments, ReadPayments) { Groups = [ReportGroups.Month, ReportGroups.Quarter, ReportGroups.Contact] },
        new(ReportMeasures.Expense, FactKind.Expense, ModuleIds.Purchasing, PurchasingRights.InvoicesRead),
        new(ReportMeasures.Invoices, FactKind.Revenue, ModuleIds.Invoicing, ReadInvoices) { IsCount = true, Groups = [ReportGroups.Month, ReportGroups.Quarter, ReportGroups.Contact] },
        new(ReportMeasures.Average, FactKind.Revenue, ModuleIds.Invoicing, ReadInvoices) { Groups = [] },
    ];

    /// <summary>It counts documents instead of adding up amounts.</summary>
    public bool IsCount { get; init; }

    /// <summary>What a view may group it by; none for a figure that does not add up (an average).</summary>
    public IReadOnlyList<string> Groups { get; init; } = ReportGroups.All;

    /// <summary>The key of its title.</summary>
    public string TitleKey => "reports.Measure." + Name;

    /// <summary>The key of the name of its rows when they are <paramref name="group"/>: the contact of an expense is a supplier.</summary>
    public string GroupKey(string group) => "reports.Group." + (Kind == FactKind.Expense && group == ReportGroups.Contact ? "supplier" : group);

    /// <summary>The figure called <paramref name="name"/>; null for one there is not (any more).</summary>
    public static Measure? Find(string? name) => All.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal));
}
