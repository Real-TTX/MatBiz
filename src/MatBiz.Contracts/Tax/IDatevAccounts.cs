using MatBiz.Domain.Datev;

namespace MatBiz.Contracts.Tax;

/// <summary>
/// The accounts the company assigned for DATEV (S-02), for modules that book themselves (E-11). It works in the company of the actor and checks no right. Null always means that nobody assigned an
/// account: never guess one. While the module is off the kernel's empty implementation answers.
/// </summary>
public interface IDatevAccounts
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>The chart of accounts of the company.</summary>
    Task<DatevChart> ChartAsync(CancellationToken ct = default);

    /// <summary>The account of sales of a tax case and rate, with the tax key that belongs to it.</summary>
    Task<DatevTarget?> RevenueAsync(string caseKey, decimal percent, CancellationToken ct = default);

    /// <summary>
    /// The account of a cost category (null for none) at a tax case and rate, with the tax key that belongs to it. <paramref name="taxDay"/> is the day the tax counts: whether the company took input tax
    /// off is asked for that day, not for today; null also when nobody kept it.
    /// </summary>
    Task<DatevTarget?> ExpenseAsync(string? costCategory, string caseKey, decimal percent, DateOnly taxDay, CancellationToken ct = default);

    /// <summary>The account of a method of payment (null for none).</summary>
    Task<string?> MoneyAsync(string? paymentMethod, CancellationToken ct = default);

    /// <summary>The account of a contact: the collective one, or its own; null while it has none yet (it gets it with its first export).</summary>
    Task<string?> PartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default);
}
