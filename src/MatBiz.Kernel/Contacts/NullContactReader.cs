using MatBiz.Contracts.Contacts;

namespace MatBiz.Kernel.Contacts;

/// <summary>
/// The empty <see cref="IContactReader"/> (K-05's <c>AddContractFallback</c>): what other modules get while the module <c>contacts</c> is off in
/// the actor's company or not installed. It knows no contact; callers see <see cref="Available"/> false and hide what needs contacts.
/// </summary>
public sealed class NullContactReader : IContactReader
{
    public bool Available => false;

    public Task<ContactRef?> FindAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<ContactRef?>(null);

    public Task<IReadOnlyList<ContactRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ContactRef>>([]);

    public Task<IReadOnlyList<ContactRef>> SearchAsync(string? text, ContactRole? role = null, int max = 20, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactRef>>([]);

    public Task<ContactSnapshot?> SnapshotAsync(Guid appId, Guid? personAppId = null, CancellationToken ct = default) => Task.FromResult<ContactSnapshot?>(null);

    public Task<IReadOnlyList<ContactAddressRef>> AddressesAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactAddressRef>>([]);

    public Task<IReadOnlyList<ContactPersonRef>> PersonsAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactPersonRef>>([]);

    public Task<IReadOnlyList<ContactMatch>> MatchAsync(string? vatId, string? iban, string? name, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactMatch>>([]);
}
