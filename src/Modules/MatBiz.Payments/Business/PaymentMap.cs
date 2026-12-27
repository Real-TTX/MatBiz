using MatBiz.Contracts.Payments;
using MatBiz.Payments.Models;

namespace MatBiz.Payments.Business;

/// <summary>Bookings as their events, the read contract and the pages say them.</summary>
internal static class PaymentMap
{
    /// <summary>A booking with its allocations and their items, for its event and <see cref="IReceivablesReader"/>.</summary>
    public static ReceivedPaymentDto ToEvent(Payment payment, Guid? reverses, Guid? origin) => new()
    {
        Id = payment.AppId,
        Kind = payment.Kind,
        Date = payment.PaymentDate,
        PaidOn = payment.PaidOn,
        Reason = payment.Reason,
        BookedAt = payment.CreateDate == default ? null : payment.CreateDate,
        Amount = payment.Amount,
        Fee = payment.Fee,
        NoticeId = payment.DunningNotice?.AppId,
        Currency = payment.Currency,
        Method = payment.Method,
        Reference = payment.Reference,
        ContactAppId = payment.ContactAppId,
        ContactNumber = payment.ContactNumber,
        ContactName = payment.ContactName,
        ReversesId = reverses,
        OriginId = origin,
        Allocations = Allocations(payment),
    };

    /// <summary>What a booking did, in the order it was booked.</summary>
    public static List<AllocationDto> Allocations(Payment payment) =>
    [
        .. payment.Allocations.Select(a => new AllocationDto(
            a.OpenItem.AppId, a.OpenItem.DocumentAppId, a.OpenItem.DocumentType, a.OpenItem.DocumentNumber, a.Kind, a.Amount, TaxParts.Read(a.Taxes))),
    ];
}
