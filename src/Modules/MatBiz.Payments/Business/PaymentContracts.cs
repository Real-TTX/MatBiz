using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary><see cref="IPaymentBooking"/> while the module is on: the payment of a source under its key, once.</summary>
internal sealed class PaymentBooking(PaymentService payments, PaymentScope scope) : IPaymentBooking
{
    public bool Available => true;

    public Task<PaymentProposalDto> ProposeAsync(PaymentProposalQuery query, CancellationToken ct = default) => payments.ProposeAsync(query, ct);

    public Task<PaymentDto> RecordAsync(string source, string key, PaymentInput input, CancellationToken ct = default) =>
        payments.RecordAsync(input, Checked(source, Payment.SourceLength, nameof(source)), Checked(key, Payment.KeyLength, nameof(key)), ct);

    public async Task<PaymentDto> ReverseAsync(string source, string key, Guid paymentId, string reason, CancellationToken ct = default)
    {
        scope.Demand(PaymentsModule.Record);
        return await payments.BySourceAsync(Checked(source, Payment.SourceLength, nameof(source)), Checked(key, Payment.KeyLength, nameof(key)), ct) is { } booked && booked.AppId == paymentId
            ? await payments.ReverseAsync(paymentId, new ReverseInput(reason), true, ct)
            : throw new BizException("not_found", "payments.Error.NotFound");
    }

    // a wrong name is a mistake of the module that calls, not of a person
    private static string Checked(string value, int max, string name) =>
        string.IsNullOrWhiteSpace(value) || value.Length > max ? throw new ArgumentException($"A source and its key have 1 to {max} characters.", name) : value;
}

/// <summary><see cref="IReceivablesReader"/> while the module is on.</summary>
internal sealed class ReceivablesReader(PaymentScope scope, PaymentService payments) : IReceivablesReader
{
    public bool Available => true;

    public async Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        scope.Actor.CompanyId is null ? [] : await payments.ReceivedAsync(from, to, ct);

    public async Task<IReadOnlyList<ReceivedPaymentDto>> PaymentsOfAsync(IReadOnlyCollection<Guid> documents, CancellationToken ct = default) =>
        scope.Actor.CompanyId is null || documents.Count == 0 ? [] : await payments.ReceivedAsync(documents, ct);

    public Task<IReadOnlyList<OpenItemDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) =>
        OpenAsync(scope.Db.OpenItem.Where(i => asOf == null || i.DocumentDate <= asOf), ct);

    public Task<IReadOnlyList<OpenItemDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default) =>
        OpenAsync(scope.Db.OpenItem.Where(i => i.ContactAppId == contactId), ct);

    public async Task<IReadOnlyDictionary<int, string>> DunningNamesAsync(CancellationToken ct = default) =>
        scope.Actor.CompanyId is null ? new Dictionary<int, string>() : await scope.LevelNamesAsync(ct);

    private async Task<IReadOnlyList<OpenItemDto>> OpenAsync(IQueryable<OpenItem> of, CancellationToken ct)
    {
        if (scope.Actor.CompanyId is null)
        {
            return [];
        }

        var items = await of.AsNoTracking().Where(i => i.Open != 0m)
            .OrderBy(i => i.DueDate ?? i.DocumentDate).ThenBy(i => i.Id).ToListAsync(ct);
        return await scope.ToDtosAsync(items, ct, everything: true);
    }
}

/// <summary>
/// An invoice was issued, credited or cancelled: its items follow (<see cref="ItemLedger.FollowAsync"/>). The event only says which invoice to look at, so it may
/// come twice, late or before the one of its invoice.
/// </summary>
internal sealed class InvoiceEventHandler(ItemLedger ledger) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var document = envelope.DataAs<InvoiceEvent>();
        return ledger.FollowAsync(document.CounterOfAppId ?? document.AppId, ct);
    }
}
