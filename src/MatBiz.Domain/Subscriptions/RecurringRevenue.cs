using MatBill.Domain.Billing;

namespace MatBiz.Domain.Subscriptions;

/// <summary>What a series of invoices brings in a month.</summary>
public static class RecurringRevenue
{
    /// <summary>The part of <paramref name="amount"/> (one invoice of the series) that falls on a month, to the cent; a week counts as 12/52 of a month.</summary>
    public static decimal PerMonth(decimal amount, RecurrenceInterval interval) => Rounding.Commercial(
        interval switch
        {
            RecurrenceInterval.Weekly => amount * 52m / 12m,
            RecurrenceInterval.Monthly => amount,
            RecurrenceInterval.Quarterly => amount / 3m,
            RecurrenceInterval.HalfYearly => amount / 6m,
            RecurrenceInterval.Yearly => amount / 12m,
            _ => throw new ArgumentOutOfRangeException(nameof(interval)),
        },
        2);
}
