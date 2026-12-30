using MatBiz.Contracts;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IPaymentBooking"/> while the module <c>payments</c> is off in the company (or not installed): nothing can be booked.</summary>
public sealed class NullPaymentBooking : IPaymentBooking
{
    public bool Available => false;

    public Task<PaymentProposalDto> ProposeAsync(PaymentProposalQuery query, CancellationToken ct = default) => throw Off();

    public Task<PaymentDto> RecordAsync(string source, string key, PaymentInput input, CancellationToken ct = default) => throw Off();

    public Task<PaymentDto> ReverseAsync(string source, string key, Guid paymentId, string reason, CancellationToken ct = default) => throw Off();

    private static BizException Off() => new("module_off", "modules.Error.Off");
}

/// <summary>The empty <see cref="IReceivablesReader"/> while the module <c>payments</c> is off in the company (or not installed): nothing was paid.</summary>
public sealed class NullReceivablesReader : IReceivablesReader
{
    public bool Available => false;

    public Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ReceivedPaymentDto>>([]);

    public Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsOfAsync(IReadOnlyCollection<Guid> documents, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ReceivedPaymentDto>>([]);

    public Task<IReadOnlyList<OpenItemDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OpenItemDto>>([]);

    public Task<IReadOnlyList<OpenItemDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OpenItemDto>>([]);

    public Task<IReadOnlyDictionary<int, string>> DunningNamesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());
}

/// <summary>The empty <see cref="IPeriodLocks"/> while the module <c>tax</c> is off in the company (or not installed; S-03): nothing is locked.</summary>
public sealed class NullPeriodLocks : IPeriodLocks
{
    public Task<DateOnly?> LockedUntilAsync(CancellationToken ct = default) => Task.FromResult<DateOnly?>(null);

    public Task<bool> IsLockedAsync(DateOnly date, CancellationToken ct = default) => Task.FromResult(false);
}

/// <summary>The empty <see cref="IRetention"/> while the module <c>tax</c> is off in the company (or not installed; S-03): nobody says how long a record has to be kept.</summary>
public sealed class NullRetention : IRetention
{
    public Task<DateOnly?> RetainedUntilAsync(Contracts.Records.RecordRef record, CancellationToken ct = default) => Task.FromResult<DateOnly?>(null);
}
