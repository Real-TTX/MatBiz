using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IPurchaseInvoiceReader"/> while the module <c>purchasing</c> is off in the company (or not installed): nothing was bought.</summary>
public sealed class NullPurchaseInvoiceReader : IPurchaseInvoiceReader
{
    public bool Available => false;

    public Task<IReadOnlyList<ApprovedPurchaseInvoiceDto>> ApprovedAsync(
        DateOnly from, DateOnly to, PurchaseInvoiceDate by = PurchaseInvoiceDate.Invoice, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ApprovedPurchaseInvoiceDto>>([]);
}

/// <summary>The empty <see cref="IPayablesReader"/> while the module <c>purchasing</c> is off in the company (or not installed): nothing is owed.</summary>
public sealed class NullPayablesReader : IPayablesReader
{
    public bool Available => false;

    public Task<IReadOnlyList<SupplierPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SupplierPaymentDto>>([]);

    public Task<IReadOnlyList<PayableDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PayableDto>>([]);
}

/// <summary>The empty <see cref="IPayablesBooking"/> while the module <c>purchasing</c> is off in the company (or not installed): nothing can be booked.</summary>
public sealed class NullPayablesBooking : IPayablesBooking
{
    public bool Available => false;

    public Task<SupplierPaymentDto> PayAsync(string source, Guid invoiceId, SupplierPaymentInput input, CancellationToken ct = default) => throw Off();

    public Task<SupplierPaymentDto> ReverseAsync(Guid paymentId, string reason, CancellationToken ct = default) => throw Off();

    private static BizException Off() => new("module_off", "modules.Error.Off");
}
