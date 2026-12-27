using System.Globalization;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Service;

/// <summary>How the pages of the module write orders and installations, in the language of the page.</summary>
public static class ServiceView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>What an order comes to; a missing price says so, an order with nothing on it a dash.</summary>
    public static string Amount(ServiceOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order switch
        {
            { ItemCount: 0 } => "\u2013",
            { Amount: { } amount } => Money(amount, order.Currency),
            _ => Text.T("service.Items.PriceMissing"),
        };
    }

    /// <summary>Hours with their unit, without needless zeros (<c>7,5 h</c>); it never breaks.</summary>
    public static string Hours(decimal hours) => hours.ToString("#,0.##", DocumentFormat.Culture(Language)) + "\u00a0h";

    /// <summary>How much of an item: hours, or a quantity with its unit.</summary>
    public static string Quantity(ServiceOrderItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind == ServiceItemKind.Labor ? Hours(item.Quantity) : DocumentFormat.QuantityUnit(item.Quantity, item.Unit, Language);
    }

    /// <summary>The price of one with its currency, with all of its places.</summary>
    public static string Price(decimal price, string currency) => decimal.Round(price, 2) == price ? Money(price, currency) : DocumentFormat.Price(price, Language) + "\u00a0" + DocumentFormat.Symbol(currency);

    /// <summary>A price as a form field takes it.</summary>
    public static string PriceField(decimal? price) => DocumentFormat.Price(price, Language);

    /// <summary>A quantity as a form field takes it.</summary>
    public static string QuantityField(decimal? quantity) => DocumentFormat.Quantity(quantity, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A day with its weekday (<c>Mo, 02.11.2026</c>).</summary>
    public static string DayLong(DateOnly day) => day.ToString("ddd", DocumentFormat.Culture(Language)) + ", " + Day(day);

    /// <summary>The interval of a maintenance in words.</summary>
    public static string Interval(int? months) => months switch
    {
        null => Text.T("service.Interval.None"),
        1 => Text.T("service.Interval.One"),
        { } many => Text.T("service.Interval.Many", many.ToString(CultureInfo.InvariantCulture)),
    };

    public static string Kind(ServiceOrderKind kind) => Text.T("service.Kind." + kind);

    /// <summary>The name of a priority, and its pill; only a high one needs one.</summary>
    public static (string Label, string? Css) Priority(ServicePriority priority) => (Text.T("service.Priority." + priority), priority switch
    {
        ServicePriority.Urgent => DocumentFormat.Pill(DocumentTone.Danger),
        ServicePriority.High => DocumentFormat.Pill(DocumentTone.Warning),
        _ => null,
    });

    /// <summary>Where an order stands, and its pill: a late one says so.</summary>
    public static (string Label, string Css) Status(ServiceOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var label = Text.T("service.Status." + order.Status);
        return order.IsLate
            ? (label + " \u00b7 " + Text.T("service.Late"), DocumentFormat.Pill(DocumentTone.Danger))
            : (label, DocumentFormat.Pill(order.Status switch
            {
                ServiceOrderStatus.InProgress => DocumentTone.Info,
                ServiceOrderStatus.Scheduled => DocumentTone.Info,
                ServiceOrderStatus.Done => DocumentTone.Warning,
                ServiceOrderStatus.Billed => DocumentTone.Success,
                _ => DocumentTone.Neutral,
            }));
    }

    /// <summary>How pressing the next maintenance is, and its pill; null when it is not due.</summary>
    public static (string Label, string Css)? Due(AssetDto asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return asset switch
        {
            { IsOverdue: true } => (Text.T("service.Overdue"), DocumentFormat.Pill(DocumentTone.Danger)),
            { IsDue: true } => (Text.T("service.Due"), DocumentFormat.Pill(DocumentTone.Warning)),
            _ => null,
        };
    }

    /// <summary>The page of an order.</summary>
    public static string Order(Guid id) => ServiceModule.OrderPages + "/Details?id=" + id.ToString("D");

    /// <summary>The form of an order.</summary>
    public static string EditOrder(Guid id) => ServiceModule.OrderPages + "/Edit?id=" + id.ToString("D");

    /// <summary>The form of a new order for a customer or an installation.</summary>
    public static string NewOrder(Guid? contact = null, Guid? asset = null) =>
        ServiceModule.OrderPages + "/Edit" + (contact is { } c ? "?contact=" + c.ToString("D") : asset is { } a ? "?asset=" + a.ToString("D") : string.Empty);

    /// <summary>The page that asks what was done.</summary>
    public static string Complete(Guid id) => ServiceModule.OrderPages + "/Complete?id=" + id.ToString("D");

    /// <summary>The page of hours or material of an order; of new ones without <paramref name="item"/>, for the day and the person of the one before.</summary>
    public static string Item(Guid order, ServiceItemKind kind, Guid? item = null, DateOnly? day = null, long? person = null) =>
        ServiceModule.OrderPages + "/Item?id=" + order.ToString("D") + (item is { } i ? "&item=" + i.ToString("D") : "&kind=" + kind) + (day is { } d ? "&day=" + DocumentFormat.Iso(d) : string.Empty)
        + (person is { } p ? "&person=" + p.ToString(CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>The page of an installation.</summary>
    public static string Asset(Guid id) => ServiceModule.AssetPages + "/Details?id=" + id.ToString("D");

    /// <summary>The form of an installation.</summary>
    public static string EditAsset(Guid id) => ServiceModule.AssetPages + "/Edit?id=" + id.ToString("D");

    /// <summary>The page of an invoice or its draft.</summary>
    public static string Invoice(Guid id) => "/Open/invoicing.invoice/" + id.ToString("D");
}
