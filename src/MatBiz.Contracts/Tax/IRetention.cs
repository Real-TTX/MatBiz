using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Tax;

/// <summary>
/// How long a record has to be kept (S-03, module <c>tax</c>), for whoever deletes something: before the day has passed it stays. While <c>tax</c> is off the kernel's empty implementation answers:
/// nobody says anything, and the rules of the modules alone hold (an issued document is never deleted).
/// </summary>
public interface IRetention
{
    /// <summary>
    /// The last day <paramref name="record"/> has to be kept: a document from its booking day on, a contact from the last document that names it; null when no rule holds it.
    /// </summary>
    Task<DateOnly?> RetainedUntilAsync(RecordRef record, CancellationToken ct = default);
}
