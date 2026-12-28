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

    /// <summary>All of it at once, for who books many records (E-11): the journal finds an account with the same rows and rules as the export. Null while the module is off.</summary>
    Task<DatevAccountSet?> SetAsync(CancellationToken ct = default);

    /// <summary>
    /// Gives the company the accounts of a template when it has none yet; what somebody assigned is never replaced. None of them is confirmed.
    /// </summary>
    /// <returns>Whether the company has the accounts of <paramref name="chart"/> now; false when it goes by another chart or has accounts without one.</returns>
    /// <exception cref="BizException"><c>forbidden</c>: it takes the rights to read and to manage the taxes.</exception>
    Task<bool> TakeTemplateAsync(DatevChart chart, CancellationToken ct = default);

    /// <summary>
    /// The account of a contact as <see cref="PartyAsync"/>; one that has to have its own and has none yet gets it now, for good, and the export names the same. Null when there is no account or the
    /// range is full.
    /// </summary>
    /// <param name="contactAppId">The contact; null for none.</param>
    /// <param name="role">Whether it is a customer or a supplier.</param>
    /// <param name="ct">The cancellation.</param>
    Task<string?> AssignPartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default);
}

/// <summary>The accounts of a company as they are now.</summary>
/// <param name="Chart">The chart.</param>
/// <param name="AccountLength">How many digits an account has; one of a customer or supplier has one more.</param>
/// <param name="FiscalYearStartMonth">The month the fiscal year starts in.</param>
/// <param name="Plan">Where an amount goes.</param>
/// <param name="InputTax">Whether the tax of a supplier was taken off on a day.</param>
/// <param name="NameOf">What a place of the accounts is called in the language of the one who acts.</param>
/// <param name="HasAccounts">Whether any account is assigned.</param>
public sealed record DatevAccountSet(
    DatevChart Chart, int AccountLength, int FiscalYearStartMonth, DatevAccountPlan Plan, Func<DateOnly, DatevInputTax> InputTax, Func<DatevSlot, string> NameOf, bool HasAccounts);
