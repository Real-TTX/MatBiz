using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Used;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IUsedItemReader"/> while the module <c>used</c> is off in the company (or not installed): no item is used goods.</summary>
public sealed class NullUsedItemReader : IUsedItemReader
{
    public bool Available => false;

    public Task<UsedItemInfo?> FindAsync(Guid itemAppId, CancellationToken ct = default) => Task.FromResult<UsedItemInfo?>(null);

    public Task<IReadOnlyList<UsedItemInfo>> FindManyAsync(IReadOnlyCollection<Guid> itemAppIds, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<UsedItemInfo>>([]);
}

/// <summary>The empty <see cref="IMarginReader"/> while the module <c>used</c> is off in the company (or not installed): nothing has a margin.</summary>
public sealed class NullMarginReader : IMarginReader
{
    public bool Available => false;

    public Task<MarginTotals> TotalsAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.TaxDay, CancellationToken ct = default) =>
        Task.FromResult(new MarginTotals(from, to, by, string.Empty, [], []));

    public Task<IReadOnlyList<MarginRecordDto>> EntriesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.TaxDay, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MarginRecordDto>>([]);

    public Task<IReadOnlyList<InvoiceMarginTax>> TaxesOfAsync(IReadOnlyCollection<Guid> invoices, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InvoiceMarginTax>>([]);
}
