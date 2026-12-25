using MatBiz.Contracts.Production;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Production;

/// <summary>How the pages of the module write orders and bills of materials, in the language of the page.</summary>
public static class ProductionView
{
    private static string Language => BizLanguages.Current;

    /// <summary>A quantity with its unit.</summary>
    public static string Quantity(decimal quantity, string? unit = null) => DocumentFormat.QuantityUnit(quantity, unit, Language);

    /// <summary>A quantity as a form field takes it.</summary>
    public static string Field(decimal? quantity) => DocumentFormat.Quantity(quantity, Language);

    /// <summary>A quantity typed into a form; null for an empty field, <paramref name="valid"/> false for text that is no number.</summary>
    public static decimal? Read(string? text, out bool valid)
    {
        valid = string.IsNullOrWhiteSpace(text);
        if (valid)
        {
            return null;
        }

        valid = DocumentFormat.TryRead(text, Language, out var value) && Math.Abs(value) <= Domain.Stock.StockRules.MaxQuantity;
        return valid ? value : null;
    }

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>Where an order stands, and its pill: a late one says so.</summary>
    public static (string Key, string Label, string Css) State(ProductionOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var tone = order switch
        {
            { IsOverdue: true } => DocumentTone.Danger,
            { Status: ProductionStatus.Planned } => DocumentTone.Neutral,
            { Status: ProductionStatus.Started } => DocumentTone.Info,
            { Status: ProductionStatus.Completed } => DocumentTone.Success,
            _ => DocumentTone.Neutral,
        };
        var label = Text.T("production.Status." + order.Status);
        return (order.Status.ToString(), order.IsOverdue ? label + " \u00b7 " + Text.T("production.Overdue") : label, DocumentFormat.Pill(tone));
    }

    /// <summary>Where a report stands, and its pill.</summary>
    public static (string Key, string Label, string Css) State(ProductionOutputDto output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var (key, tone) = output switch
        {
            { ReversedDate: not null } => ("Reversed", DocumentTone.Neutral),
            { BooksStock: false } => ("NotBooked", DocumentTone.Neutral),
            { IsBooked: true } => ("Booked", DocumentTone.Success),
            _ => ("Waiting", DocumentTone.Warning),
        };
        return (key, Text.T("production.Output." + key), DocumentFormat.Pill(tone));
    }

    /// <summary>The page of an order.</summary>
    public static string Order(Guid id) => ProductionModule.DetailsPage + "?id=" + id.ToString("D");

    /// <summary>The form of an order.</summary>
    public static string EditOrder(Guid id) => ProductionModule.EditPage + "?id=" + id.ToString("D");

    /// <summary>The page of what an order really takes of a component.</summary>
    public static string Component(Guid order, Guid component) => ProductionModule.Pages + "/Component?id=" + order.ToString("D") + "&component=" + component.ToString("D");

    /// <summary>The page that reports what is done.</summary>
    public static string Complete(Guid order) => ProductionModule.Pages + "/Complete?id=" + order.ToString("D");

    /// <summary>The page that ends an order although not everything is made.</summary>
    public static string Close(Guid order) => ProductionModule.Pages + "/Close?id=" + order.ToString("D");

    /// <summary>The page that asks for the reason to give an order up, or to take back <paramref name="output"/>.</summary>
    public static string Cancel(Guid order, Guid? output = null) =>
        ProductionModule.Pages + "/Cancel?id=" + order.ToString("D") + (output is { } o ? "&output=" + o.ToString("D") : string.Empty);

    /// <summary>The bill of an article: its form for whoever may change it, else its tab.</summary>
    public static string Bom(Guid item, bool canWrite) => (canWrite ? ProductionModule.BomEditPage : ProductionModule.ItemBomPage) + "?id=" + item.ToString("D");

    /// <summary>The page of a component of a bill; of a new one without <paramref name="component"/>.</summary>
    public static string BomLine(Guid item, Guid? component = null) =>
        ProductionModule.BomsPage + "/Line?id=" + item.ToString("D") + (component is { } c ? "&component=" + c.ToString("D") : string.Empty);
}
