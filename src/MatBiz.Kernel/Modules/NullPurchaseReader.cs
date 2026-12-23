using MatBiz.Contracts.Purchasing;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IPurchaseReader"/> while the module <c>purchasing</c> is off in the company (or not installed): nothing is on its way.</summary>
public sealed class NullPurchaseReader : IPurchaseReader
{
    public bool Available => false;

    public Task<IReadOnlyList<OnOrderDto>> OnOrderAsync(IReadOnlyCollection<Guid>? itemIds = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OnOrderDto>>([]);

    public Task<SupplierConditionDto?> PreferredSourceAsync(Guid itemId, CancellationToken ct = default) => Task.FromResult<SupplierConditionDto?>(null);

    public Task<ReorderProposalDto?> ProposalAsync(CancellationToken ct = default) => Task.FromResult<ReorderProposalDto?>(null);

    public Task<SupplierProfileDto?> SupplierAsync(Guid supplierId, CancellationToken ct = default) => Task.FromResult<SupplierProfileDto?>(null);
}
