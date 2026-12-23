namespace MatBiz.Kernel.Mail;

/// <summary>
/// Whether a mail may still go out (V-11): asked for the mails of one kind of record before every attempt, also one by hand, because the record can change while its mail
/// waits. Registered with <c>services.AddScoped&lt;IMailCheck, …&gt;()</c>.
/// </summary>
public interface IMailCheck
{
    /// <summary>The kind of record (<c>MailRequest.Record</c>) whose mails it is asked for.</summary>
    string RecordType { get; }

    /// <summary>The text key of one sentence why the mail must not go out any more, and then it fails for good; null when it may. A mail that is not its own may.</summary>
    /// <param name="delivery">The mail (<c>MailDeliveryDto.Id</c>).</param>
    /// <param name="record">The record it belongs to.</param>
    /// <param name="ct">Stops the call.</param>
    Task<string?> RefuseAsync(Guid delivery, Guid record, CancellationToken ct);
}
