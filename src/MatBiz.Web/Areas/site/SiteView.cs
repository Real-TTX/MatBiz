using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Site;

/// <summary>How the pages of the module write sites, sheets and invoices, in the language of the page, and where they are.</summary>
public static class SiteView
{
    /// <summary>The tab of the orders.</summary>
    public const string OrdersTab = "orders";

    /// <summary>The tab of the measurements.</summary>
    public const string MeasurementsTab = "measurements";

    /// <summary>The tab of the invoices.</summary>
    public const string InvoicesTab = "invoices";

    /// <summary>The tab of the files.</summary>
    public const string FilesTab = "files";

    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>The price of one with its currency, with all of its places.</summary>
    public static string Price(decimal price, string currency) => decimal.Round(price, 2) == price ? Money(price, currency) : DocumentFormat.Price(price, Language) + "\u00a0" + DocumentFormat.Symbol(currency);

    /// <summary>A price as a form field takes it.</summary>
    public static string PriceField(decimal? price) => DocumentFormat.Price(price, Language);

    /// <summary>A quantity with its unit.</summary>
    public static string Quantity(decimal quantity, string? unit) => DocumentFormat.QuantityUnit(quantity, unit, Language);

    /// <summary>A quantity or a percent as a form field takes it.</summary>
    public static string NumberField(decimal? value) => DocumentFormat.Quantity(value, Language);

    /// <summary>A percent; a dash for none.</summary>
    public static string Percent(decimal? percent) => percent is { } known ? known.ToString("0.##", DocumentFormat.Culture(Language)) + "\u00a0%" : "\u2013";

    /// <summary>A percent for a meter: 0 to 100 without places.</summary>
    public static int Share(decimal percent) => (int)Math.Clamp(decimal.Floor(percent), 0m, 100m);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>The days of the work.</summary>
    public static string Span(DateOnly from, DateOnly to) => from == to ? Day(from) : Day(from) + "\u00a0\u2013 " + Day(to);

    /// <summary>The place in one line; null for none.</summary>
    public static string? Place(SiteDto site)
    {
        ArgumentNullException.ThrowIfNull(site);
        var city = string.Join(' ', new[] { site.PostalCode, site.City }.Where(p => !string.IsNullOrEmpty(p)));
        return string.Join(", ", new[] { site.Street, city }.Where(p => !string.IsNullOrEmpty(p))) is { Length: > 0 } place ? place : null;
    }

    /// <summary>"Abgerechnet x von y"; null for whoever may not see one of both.</summary>
    public static string? Billed(SiteDto site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return site is { BilledNet: { } billed, OrderNet: { } ordered } ? Text.T("site.Billed", Money(billed, site.Currency), Money(ordered, site.Currency)) : null;
    }

    /// <summary>Where a site stands, and its pill.</summary>
    public static (string Label, string Css) Status(SiteStatus status) => (Text.T("site.Status." + status), DocumentFormat.Pill(status switch
    {
        SiteStatus.Running => DocumentTone.Info,
        SiteStatus.Accepted => DocumentTone.Warning,
        SiteStatus.Closed => DocumentTone.Success,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>Where a sheet stands, and its pill.</summary>
    public static (string Label, string Css) Status(MeasurementDto sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return sheet switch
        {
            { Status: MeasurementStatus.Draft } => (Text.T("site.SheetStatus.Draft"), DocumentFormat.Pill(DocumentTone.Neutral)),
            { IsBilled: true } => (Text.T("site.SheetStatus.Billed"), DocumentFormat.Pill(DocumentTone.Success)),
            _ => (Text.T("site.SheetStatus.Final"), DocumentFormat.Pill(DocumentTone.Info)),
        };
    }

    /// <summary>Where an invoice stands, and its pill.</summary>
    public static (string Label, string Css) Status(SiteInvoiceStatus status) => (Text.T("site.InvoiceStatus." + status), DocumentFormat.Pill(status switch
    {
        SiteInvoiceStatus.Issued => DocumentTone.Success,
        SiteInvoiceStatus.Cancelled => DocumentTone.Danger,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>What an invoice is called: "2. Abschlagsrechnung".</summary>
    public static string Name(SiteInvoiceDto invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.Kind switch
        {
            SiteInvoiceKind.Progress => Text.T("site.Invoice.Progress", invoice.Sequence ?? 0),
            SiteInvoiceKind.Final => Text.T("site.Invoice.Final"),
            _ => Text.T("site.Invoice.Other"),
        };
    }

    /// <summary>What comes next, in words; null for nothing.</summary>
    public static string? Step(SiteStep step) => step == SiteStep.None ? null : Text.T("site.Step." + step);

    /// <summary>The page of a site, on one of its tabs.</summary>
    public static string Details(Guid id, string? tab = null) => SiteModule.SitePages + "/Details?id=" + id.ToString("D") + (tab is null ? null : "&tab=" + tab);

    /// <summary>The form of a site.</summary>
    public static string Edit(Guid? id = null) => SiteModule.SitePages + "/Edit" + (id is { } site ? "?id=" + site.ToString("D") : null);

    /// <summary>The page that asks for the day of acceptance.</summary>
    public static string Accept(Guid id) => SiteModule.SitePages + "/Accept?id=" + id.ToString("D");

    /// <summary>The page that adds an order.</summary>
    public static string AddOrder(Guid id) => SiteModule.SitePages + "/Order?id=" + id.ToString("D");

    /// <summary>The page with the state of a line in percent.</summary>
    public static string Progress(Guid id, Guid line) => SiteModule.SitePages + "/Progress?id=" + id.ToString("D") + "&line=" + line.ToString("D");

    /// <summary>The look at the next invoice.</summary>
    public static string Bill(Guid id, SiteInvoiceKind kind) => SiteModule.SitePages + "/Invoice?id=" + id.ToString("D") + "&kind=" + kind;

    /// <summary>The page of a sheet.</summary>
    public static string Sheet(Guid id) => SiteModule.SheetPages + "/Details?id=" + id.ToString("D");

    /// <summary>The form of a sheet.</summary>
    public static string EditSheet(Guid id) => SiteModule.SheetPages + "/Edit?id=" + id.ToString("D");

    /// <summary>The form of a new sheet.</summary>
    public static string NewSheet(Guid? site = null) => SiteModule.SheetPages + "/Edit" + (site is { } id ? "?site=" + id.ToString("D") : null);

    /// <summary>The page of a line of a sheet; of a new one without <paramref name="line"/>, for the place of the one before.</summary>
    public static string Line(Guid sheet, Guid? line = null, bool extra = false, string? location = null, Guid? after = null) =>
        SiteModule.SheetPages + "/Line?id=" + sheet.ToString("D") + (line is { } known ? "&line=" + known.ToString("D") : extra ? "&extra=true" : null)
        + (string.IsNullOrWhiteSpace(location) ? null : "&place=" + Uri.EscapeDataString(location)) + (after is { } before ? "&after=" + before.ToString("D") : null);

    /// <summary>The page with the price of extra work.</summary>
    public static string Price(Guid sheet, Guid line) => SiteModule.SheetPages + "/Price?id=" + sheet.ToString("D") + "&line=" + line.ToString("D");

    /// <summary>The page of an invoice or its draft.</summary>
    public static string Invoice(Guid id) => "/Open/invoicing.invoice/" + id.ToString("D");

    /// <summary>The page of an order.</summary>
    public static string Order(Guid id) => "/Open/sales.order/" + id.ToString("D");

    /// <summary>Where the next step is done; null when it is a button of the site itself, or not for the one who acts.</summary>
    public static string? StepHref(SiteDto site, Func<string, bool> has, bool bills)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(has);
        return site.NextStep switch
        {
            SiteStep.AddOrder when has(SiteModule.Write) && has(SiteModule.ReadOrders) => AddOrder(site.Id),
            SiteStep.Measure when has(SiteModule.Measure) => NewSheet(site.Id),
            SiteStep.BillProgress when bills => Bill(site.Id, SiteInvoiceKind.Progress),
            SiteStep.BillFinal when bills => Bill(site.Id, SiteInvoiceKind.Final),
            SiteStep.IssueInvoice when site.DraftInvoiceId is { } draft => Invoice(draft),
            _ => null,
        };
    }
}
