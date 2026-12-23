namespace MatBiz.Contracts.Payments;

/// <summary>
/// The write contract of the module <c>payments</c> for modules money comes in through (bank E-06, till E-10). The rules and rights are those of a payment a
/// person records: the one who acts needs <c>payments.record</c>. <c>source</c> and <c>key</c> name the payment for good: a second call with the same pair in
/// the same company books nothing and answers with the first payment, also when both come at the same moment. While the module is off the kernel's empty
/// implementation answers: <see cref="Available"/> is false and every call is refused with <c>module_off</c>.
/// </summary>
public interface IPaymentBooking
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// What a payment would settle, cash discount included. Cash discount is only ever proposed: whoever books it shows it to a person first and passes the
    /// allocations on.
    /// </summary>
    Task<PaymentProposalDto> ProposeAsync(PaymentProposalQuery query, CancellationToken ct = default);

    /// <summary>Books a payment once.</summary>
    /// <param name="source">Who books it (<c>bank</c>, <c>pos</c>): at most 40 characters.</param>
    /// <param name="key">What it is there: at most 100 characters.</param>
    /// <param name="input">The payment.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">as for a payment a person records (<c>exceeds_open</c>, <c>period_locked</c>, <c>forbidden</c> …).</exception>
    Task<PaymentDto> RecordAsync(string source, string key, PaymentInput input, CancellationToken ct = default);

    /// <summary>
    /// Takes the payment of <paramref name="source"/> and <paramref name="key"/> back; one taken back already is answered as it is. The pair stays used: the
    /// payment that replaces it needs another key.
    /// </summary>
    /// <returns>The reversal.</returns>
    /// <exception cref="BizException"><c>not_found</c>: <paramref name="paymentId"/> is not the payment of that pair.</exception>
    Task<PaymentDto> ReverseAsync(string source, string key, Guid paymentId, string reason, CancellationToken ct = default);
}
