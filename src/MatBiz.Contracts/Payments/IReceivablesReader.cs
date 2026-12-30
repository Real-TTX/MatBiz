namespace MatBiz.Contracts.Payments;

/// <summary>
/// The read contract of the module <c>payments</c> (ARCHITECTURE 4.3) for tax, exports, accounting, bank and reports. It works in the company of the actor and
/// checks no right: the caller checks its own. While the module is off the kernel's empty implementation answers: <see cref="Available"/> is false and nothing
/// is found.
/// </summary>
public interface IReceivablesReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// The bookings of a period, both days included, in the order they were made, reversals with the other signs. Dunning fees and interest a customer paid
    /// are bookings of their own (<see cref="PaymentKind.Fee"/>, <see cref="ReceivedPaymentDto.Fee"/>): no sale with tax. What the invoices had as paid when the
    /// module was switched on (<see cref="PaymentKind.Opening"/>) is not among them.
    /// </summary>
    Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// Every booking that names one of <paramref name="documents"/> (invoices or credit notes), whole and in the order they were made, reversals with the other
    /// signs; like <see cref="PaymentsAsync"/> without what was paid before the module was switched on.
    /// </summary>
    Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsOfAsync(IReadOnlyCollection<Guid> documents, CancellationToken ct = default);

    /// <summary>
    /// What is open now of the documents dated until <paramref name="asOf"/> (null for all), credits with a negative amount, the oldest due first. It is the state
    /// of now, not that of the day.
    /// </summary>
    Task<IReadOnlyList<OpenItemDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default);

    /// <summary>What <see cref="OpenAsync"/> has of one contact (E-15), without reading that of the others.</summary>
    Task<IReadOnlyList<OpenItemDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>The names of the dunning levels, by level.</summary>
    Task<IReadOnlyDictionary<int, string>> DunningNamesAsync(CancellationToken ct = default);
}
