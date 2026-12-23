namespace MatBiz.Contracts.Contacts;

/// <summary>
/// When a contact was last used on an issued document: the contacts module (V-01) locks a contact in the retention period instead of
/// deleting it. Implemented by the document core (V-04) for every document type; modules with documents of their own may add one.
/// </summary>
public interface IContactUsage
{
    /// <summary>The date of the newest document with <paramref name="contactAppId"/> that was issued, also when it was cancelled later; null when there is none.</summary>
    Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default);
}
