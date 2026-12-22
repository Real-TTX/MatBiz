namespace MatBiz.Domain.Mail;

/// <summary>
/// The limits of one mail on every way (K-20): those of MatCloud (research/04, section 1), so that a change of the way never lets a mail fail
/// that went before.
/// </summary>
public static class MailLimits
{
    /// <summary>The most recipients of one mail: to, copy and blind copy together.</summary>
    public const int MaxRecipients = 50;

    /// <summary>The most attachments of one mail.</summary>
    public const int MaxAttachments = 20;

    /// <summary>The largest mail: subject, text and attachments together, in bytes (20 MB).</summary>
    public const long MaxBytes = 20L * 1024 * 1024;

    /// <summary>The longest subject.</summary>
    public const int SubjectLength = 300;

    /// <summary>Whether a mail with these numbers stays within the limits.</summary>
    public static bool Fits(int recipients, int attachments, long bytes) =>
        recipients <= MaxRecipients && attachments <= MaxAttachments && bytes <= MaxBytes;

    /// <summary>The addresses of a field as people write them: separated by comma or semicolon, blanks around them removed, empty ones dropped.</summary>
    public static IReadOnlyList<string> Split(string? addresses) =>
        string.IsNullOrWhiteSpace(addresses)
            ? []
            : addresses.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
