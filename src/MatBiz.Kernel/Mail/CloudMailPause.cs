using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// Until when MatCloud takes no mail (C-05): its daily limit is reached, it stopped the mails of the account, or it did not answer. There is one pause
/// for the installation, because every company sends through the same account: the first mail that hears it stops the others, and every company sees why its
/// mails wait. Kept in the database (<see cref="MailSettings.CloudPausedUntil"/>), so a restart does not ask again. It holds the reason as a code, never the
/// words of MatCloud: those stay in the log of the company whose mail heard them.
/// </summary>
public sealed class CloudMailPause
{
    /// <summary>The pause after "the limit is reached", "not allowed" and "no mail at the moment".</summary>
    public static readonly TimeSpan Long = TimeSpan.FromHours(1);

    /// <summary>The pause after a mail nobody answered: the next ones would get lost in the same way.</summary>
    public static readonly TimeSpan Short = TimeSpan.FromMinutes(10);

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly IKernelSettings _settings;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal CloudMailPause(IBizHost host, KernelDbContext db, SettingsStore store, IKernelSettings settings)
    {
        _host = host;
        _db = db;
        _store = store;
        _settings = settings;
    }

    /// <summary>Until when no mail goes through MatCloud; null when it takes them.</summary>
    public DateTimeOffset? Until =>
        DateTimeOffset.TryParseExact(_settings.Get(MailSettings.CloudPausedUntil), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)
        && until > _host.Clock.GetUtcNow()
            ? until
            : null;

    /// <summary>The text key of the reason, in the words of MatBiz.</summary>
    public string MessageKey => _settings.Get(MailSettings.CloudPausedWhy) switch
    {
        CloudErrors.MailLimit => "mail.Cloud.Limit",
        CloudErrors.MailUnknown => "mail.Cloud.Silent",
        _ => "mail.Cloud.Stopped",
    };

    /// <summary>MatCloud takes no mail for <paramref name="length"/>, because of <paramref name="code"/> (<see cref="CloudErrors"/>). Returns until when.</summary>
    internal async Task<DateTimeOffset> BeginAsync(string code, TimeSpan length, CancellationToken ct)
    {
        var until = _host.Clock.GetUtcNow() + length;
        await WriteAsync(until.ToString("O", CultureInfo.InvariantCulture), code, ct);
        return until;
    }

    /// <summary>MatCloud takes mails again: one went out, or MatBiz was connected anew.</summary>
    public async Task EndAsync(CancellationToken ct = default)
    {
        if (_settings.Get(MailSettings.CloudPausedUntil) is not null)
        {
            await WriteAsync(null, null, ct);
        }
    }

    private Task WriteAsync(string? until, string? why, CancellationToken ct) => StateSettings.WriteAsync(
        _db, _store, new Dictionary<string, string?>(StringComparer.Ordinal) { [MailSettings.CloudPausedUntil] = until, [MailSettings.CloudPausedWhy] = why }, ct);
}
