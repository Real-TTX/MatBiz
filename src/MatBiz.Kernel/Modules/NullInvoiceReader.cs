using MatBiz.Contracts.Invoicing;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IInvoiceReader"/> while the module <c>invoicing</c> is off in the company (or not installed): nothing was issued.</summary>
public sealed class NullInvoiceReader : IInvoiceReader
{
    public bool Available => false;

    public Task<IssuedInvoiceDto?> GetAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<IssuedInvoiceDto?>(null);

    public Task<IReadOnlyList<IssuedInvoiceDto>> FindAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IssuedInvoiceDto>>([]);

    public Task<IReadOnlyList<InvoiceTaxSumDto>> TaxesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<InvoiceTaxSumDto>>([]);

    public Task<IReadOnlyList<IssuedInvoiceDto>> IssuedAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IssuedInvoiceDto>>([]);

    public Task<IReadOnlyList<IssuedInvoiceDto>> CreditNotesAsync(Guid invoiceId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IssuedInvoiceDto>>([]);

    public Task<IReadOnlyList<IssuedInvoiceDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IssuedInvoiceDto>>([]);

    public Task<IReadOnlyList<IssuedInvoiceDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IssuedInvoiceDto>>([]);
}
