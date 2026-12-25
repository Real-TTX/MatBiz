using MatBiz.Contracts.Items;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The empty <see cref="IItemReader"/> while the module <c>items</c> is off in the company (or not installed): nothing is available, nothing
/// is found; a caller hides what needs items.
/// </summary>
public sealed class NullItemReader : IItemReader
{
    public bool Available => false;

    public Task<ItemRef?> FindAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<ItemRef?>(null);

    public Task<IReadOnlyList<ItemRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemRef>>([]);

    public Task<IReadOnlyList<ItemRef>> SearchAsync(string text, int max = 20, ItemKind? kind = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ItemRef>>([]);

    public Task<ItemRef?> FindByNumberAsync(string number, CancellationToken ct = default) => Task.FromResult<ItemRef?>(null);

    public Task<ItemLine?> LineAsync(ItemLineRequest request, CancellationToken ct = default) => Task.FromResult<ItemLine?>(null);

    public Task<IReadOnlyList<ItemImageDto>> ImagesAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemImageDto>>([]);

    public Task<IReadOnlyList<ItemRef>> VariantsAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemRef>>([]);

    public bool SeesPurchasePrices => false;

    public Task<IReadOnlyList<TrackedItem>> TrackedAsync(string? search = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TrackedItem>>([]);
}
