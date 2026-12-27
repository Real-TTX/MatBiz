namespace MatBiz.Domain.Service;

/// <summary>What a service order is about.</summary>
public enum ServiceOrderKind
{
    /// <summary>Something does not work.</summary>
    Repair,

    /// <summary>The regular maintenance of an installation; it moves the next one.</summary>
    Maintenance,

    /// <summary>Something is set up.</summary>
    Installation,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>How pressing a service order is.</summary>
public enum ServicePriority
{
    Low,

    Normal,

    High,

    Urgent,
}

/// <summary>Where a service order stands.</summary>
public enum ServiceOrderStatus
{
    /// <summary>It came in.</summary>
    New,

    /// <summary>It has a day.</summary>
    Scheduled,

    /// <summary>Somebody works on it.</summary>
    InProgress,

    /// <summary>The work is done and described; nothing more is booked on it, and it can be billed.</summary>
    Done,

    /// <summary>It stands on an invoice or its draft.</summary>
    Billed,

    /// <summary>It was given up.</summary>
    Cancelled,
}

/// <summary>What an item of a service order is.</summary>
public enum ServiceItemKind
{
    /// <summary>Hours somebody worked.</summary>
    Labor,

    /// <summary>Material that was used.</summary>
    Material,
}

/// <summary>Why something cannot be booked on a service order.</summary>
public enum ServiceItemProblem
{
    /// <summary>Not a quarter of an hour, nothing, or more than a day has.</summary>
    Hours,

    /// <summary>Nothing, more than <see cref="ServiceRules.MaxQuantity"/>, or with more than two decimals.</summary>
    Quantity,

    /// <summary>Less than nothing, more than <see cref="ServiceRules.MaxPrice"/>, or with more than four decimals.</summary>
    Price,

    /// <summary>The day is before <see cref="ServiceRules.FirstDay"/> or more than <see cref="ServiceRules.DaysAhead"/> days away.</summary>
    Day,
}

/// <summary>
/// The rules of service orders and maintenance (E-09, port of generation 2's <c>ServiceService</c>): which state follows which, when an installation is maintained next,
/// what hours and material may be booked and what they come to.
/// </summary>
public static class ServiceRules
{
    /// <summary>The most hours of one item.</summary>
    public const decimal HoursPerDay = 24m;

    /// <summary>The most of a material in one item.</summary>
    public const decimal MaxQuantity = 999_999.99m;

    /// <summary>The highest price of an hour or a piece.</summary>
    public const decimal MaxPrice = 9_999_999.99m;

    /// <summary>The longest interval of a maintenance in months.</summary>
    public const int MaxInterval = 120;

    /// <summary>How many days ahead work can be booked.</summary>
    public const int DaysAhead = 7;

    /// <summary>The first day work can be booked on: a year before it nobody meant.</summary>
    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    /// <summary>
    /// The states a person can choose after <paramref name="status"/>. Billed is none of them: only an invoice makes an order billed, and only its end gives the order back.
    /// </summary>
    public static IReadOnlyList<ServiceOrderStatus> NextStatuses(ServiceOrderStatus status) => status switch
    {
        ServiceOrderStatus.New => [ServiceOrderStatus.Scheduled, ServiceOrderStatus.InProgress, ServiceOrderStatus.Done, ServiceOrderStatus.Cancelled],
        ServiceOrderStatus.Scheduled => [ServiceOrderStatus.InProgress, ServiceOrderStatus.Done, ServiceOrderStatus.Cancelled],
        ServiceOrderStatus.InProgress => [ServiceOrderStatus.Scheduled, ServiceOrderStatus.Done, ServiceOrderStatus.Cancelled],
        ServiceOrderStatus.Done => [ServiceOrderStatus.InProgress],
        _ => [],
    };

    /// <summary>Whether <paramref name="to"/> can be chosen after <paramref name="from"/>.</summary>
    public static bool CanFollow(ServiceOrderStatus from, ServiceOrderStatus to) => NextStatuses(from).Contains(to);

    /// <summary>Whether there is still something to do: hours and material are booked only on such an order.</summary>
    public static bool IsOpen(ServiceOrderStatus status) => status is ServiceOrderStatus.New or ServiceOrderStatus.Scheduled or ServiceOrderStatus.InProgress;

    /// <summary>The next maintenance <paramref name="months"/> after <paramref name="from"/>, on the last day of a month that is shorter; null without an interval or a day.</summary>
    public static DateOnly? NextAfter(DateOnly? from, int? months) => from is { } day && months is > 0 and var interval && day <= DateOnly.MaxValue.AddMonths(-interval) ? day.AddMonths(interval) : null;

    /// <summary>Whether <paramref name="months"/> can be the interval of a maintenance; null (none) can.</summary>
    public static bool IsInterval(int? months) => months is null or (>= 1 and <= MaxInterval);

    /// <summary>The last day a maintenance is due when it is told <paramref name="dueDays"/> days before.</summary>
    public static DateOnly DueUntil(DateOnly today, int dueDays) => today.AddDays(Math.Max(0, dueDays));

    /// <summary>
    /// The day the work of an order was done, as long as nobody names it: the last day of work, or the one it had before it was taken up again when nothing was done later, else today. It is
    /// the day of supply of the invoice, not the day somebody pressed a button.
    /// </summary>
    /// <param name="before">The day it was done on before it was taken up again; null for the first time.</param>
    /// <param name="lastWork">The last day of work (<see cref="LastWork"/>); null for none.</param>
    /// <param name="today">Today in the company: work booked ahead was not done yet.</param>
    public static DateOnly DoneDay(DateOnly? before, DateOnly? lastWork, DateOnly today) =>
        (before is null || lastWork > before ? lastWork : before) is { } day && day < today ? day : today;

    /// <summary>
    /// The last day somebody worked on an order: the last one with hours. Without hours it is the last one of material, but not of material from before the appointment: that was only
    /// put aside for it. Null when nothing says it.
    /// </summary>
    /// <param name="items">What is booked, with its day.</param>
    /// <param name="scheduled">The day of the appointment; null for none.</param>
    public static DateOnly? LastWork(IReadOnlyCollection<(ServiceItemKind Kind, DateOnly Day)> items, DateOnly? scheduled)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Last(ServiceItemKind.Labor, null) ?? Last(ServiceItemKind.Material, scheduled);

        DateOnly? Last(ServiceItemKind kind, DateOnly? from) => items.Where(i => i.Kind == kind && (from is null || i.Day >= from)).Max(i => (DateOnly?)i.Day);
    }

    /// <summary>Whether an order can have been done on <paramref name="day"/>.</summary>
    public static bool IsDoneDay(DateOnly day, DateOnly today) => day >= FirstDay && day <= today;

    /// <summary>Whether <paramref name="hours"/> is a number of whole quarters of an hour, more than 0 and at most a day.</summary>
    public static bool AreHours(decimal hours) => hours is > 0m and <= HoursPerDay && hours * 4m == decimal.Truncate(hours * 4m);

    /// <summary>What is wrong with an item; null when nothing is.</summary>
    /// <param name="kind">Hours or material.</param>
    /// <param name="quantity">How many hours or pieces.</param>
    /// <param name="unitPrice">The price of one without tax; null while nobody knows it.</param>
    /// <param name="day">The day it was done.</param>
    /// <param name="today">Today in the company.</param>
    public static ServiceItemProblem? Check(ServiceItemKind kind, decimal quantity, decimal? unitPrice, DateOnly day, DateOnly today)
    {
        if (kind == ServiceItemKind.Labor && !AreHours(quantity))
        {
            return ServiceItemProblem.Hours;
        }

        if (quantity is <= 0m or > MaxQuantity || decimal.Round(quantity, 2) != quantity)
        {
            return ServiceItemProblem.Quantity;
        }

        if (unitPrice is < 0m or > MaxPrice || (unitPrice is { } price && decimal.Round(price, 4) != price))
        {
            return ServiceItemProblem.Price;
        }

        return day < FirstDay || day > today.AddDays(DaysAhead) ? ServiceItemProblem.Day : null;
    }

    /// <summary>What an item comes to without tax, rounded to cents like a line of an invoice; null while its price is not known. A price of 0 is free of charge.</summary>
    public static decimal? Amount(decimal quantity, decimal? unitPrice) => unitPrice is { } price ? Rounding.Commercial(quantity * price) : null;

    /// <summary>What the items of an order come to; null when the price of one is not known: a sum without it would be wrong.</summary>
    public static decimal? Amount(IEnumerable<(decimal Quantity, decimal? UnitPrice)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var sum = 0m;
        foreach (var (quantity, price) in items)
        {
            if (Amount(quantity, price) is not { } amount)
            {
                return null;
            }

            sum += amount;
        }

        return sum;
    }

    /// <summary>The hours of an order: material counts none.</summary>
    public static decimal Hours(IEnumerable<(ServiceItemKind Kind, decimal Quantity)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Where(i => i.Kind == ServiceItemKind.Labor).Sum(i => i.Quantity);
    }
}
