using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace MatBiz.Tests.Support;

/// <summary>A mail as MatCloud got it.</summary>
public sealed record FakeMail(
    IReadOnlyList<string> To, IReadOnlyList<string> Cc, IReadOnlyList<string> Bcc, string Subject, string Text, string? SenderName, string? ReplyTo,
    IReadOnlyList<(string FileName, string ContentType, byte[] Content)> Attachments);

/// <summary>A backup as MatCloud keeps it.</summary>
public sealed record FakeBackup(string Id, string Name, byte[] Content, DateTimeOffset CreatedAt, string DeviceName, bool Encrypted, bool OwnDevice)
{
    /// <summary>The checksum MatCloud says; a test may give a wrong one.</summary>
    public string Sha256 { get; init; } = Convert.ToHexStringLower(SHA256.HashData(Content));
}

/// <content>
/// Mail and backups (C-05), as MatCloud answers: German words with every refusal, 429 at the daily limit, 503 without a mail server, 507 with the field
/// <c>quota</c> when the space is full, and of the backups of a device the newest <c>keep</c>, whatever their names are.
/// </content>
public sealed partial class FakeMatCloud
{
    /// <summary>The address mails come from.</summary>
    public const string Sender = "post@cloud.test";

    /// <summary>The words of the refusal at the daily limit.</summary>
    public const string LimitWords = "Das Tageslimit von MatCloud ist erreicht (200 Mails).";

    /// <summary>The words of the refusal at the limit the administration of MatCloud set for 30 days.</summary>
    public const string MonthWords = "Das Limit von 500 Mails in 30 Tagen für dieses Konto ist erreicht.";

    /// <summary>The words of the refusal when the mails of the account are stopped.</summary>
    public const string StoppedWords = "Mails sind für dieses Konto gesperrt.";

    /// <summary>The words of the refusal when the space is full.</summary>
    public const string FullWords = "Der Speicher ist voll: 1 GB von 1 GB belegt.";

    private readonly Lock _gate = new();
    private readonly List<FakeBackup> _backups = [];
    private int _numbers;

    /// <summary>The mails that went out, also those whose answer got lost.</summary>
    public ConcurrentQueue<FakeMail> Mails { get; } = new();

    /// <summary>MatCloud has a mail server.</summary>
    public bool MailAvailable { get; set; } = true;

    /// <summary>How many mails a day MatCloud says it takes.</summary>
    public int DailyLimit { get; set; } = 200;

    /// <summary>How many mails went out today already.</summary>
    public int SentToday { get; set; }

    /// <summary>The most recipients of a mail.</summary>
    public int MaxRecipients { get; set; } = 50;

    /// <summary>The largest mail.</summary>
    public int MaxMessageBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>A limit is reached: every mail answers 429.</summary>
    public bool MailLimitReached { get; set; }

    /// <summary>The words that come with the 429.</summary>
    public string LimitSays { get; set; } = LimitWords;

    /// <summary>Called when somebody asks about the mails, before the answer.</summary>
    public Func<CancellationToken, Task>? AskingMail { get; set; }

    /// <summary>Called when a mail went out, before the answer.</summary>
    public Action? MailTaken { get; set; }

    /// <summary>The mails of the account are stopped: every mail answers 403, the rest goes on.</summary>
    public bool MailStopped { get; set; }

    /// <summary>The mail goes out and the line breaks before the answer.</summary>
    public bool LosesMailAnswer { get; set; }

    /// <summary>The space is full: every upload answers 507.</summary>
    public bool StorageFull { get; set; }

    /// <summary>The line breaks in the middle of an upload.</summary>
    public bool BreaksUploads { get; set; }

    /// <summary>An upload is stored and the line breaks before the answer.</summary>
    public bool LosesUploadAnswer { get; set; }

    /// <summary>Called when an upload arrives, before anything is stored.</summary>
    public Func<CancellationToken, Task>? Uploading { get; set; }

    /// <summary>The space of the account; null: no limit.</summary>
    public long? QuotaBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>What the other apps of the account need.</summary>
    public long OtherBytes { get; set; }

    /// <summary>The backups, the oldest first.</summary>
    public IReadOnlyList<FakeBackup> Backups
    {
        get
        {
            lock (_gate)
            {
                return [.. _backups];
            }
        }
    }

    /// <summary>The query of every upload (<c>?keep=10&amp;encrypted=true</c>).</summary>
    public ConcurrentQueue<string> Uploads { get; } = new();

    /// <summary>The mails with <paramref name="subject"/>.</summary>
    public IReadOnlyList<FakeMail> With(string subject) => [.. Mails.Where(m => m.Subject == subject)];

    /// <summary>Puts a backup there, by another device unless <paramref name="own"/>; returns it.</summary>
    public FakeBackup Put(string name, byte[] content, string device = "Alter Server", bool own = false, DateTimeOffset? at = null, string? sha256 = null)
    {
        lock (_gate)
        {
            var number = ++_numbers;
            var backup = new FakeBackup($"bk_{number}", name, content, at ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(number), own ? DeviceName ?? "MatBiz (test)" : device, Encrypted: true, own);
            backup = sha256 is null ? backup : backup with { Sha256 = sha256 };
            _backups.Add(backup);
            return backup;
        }
    }

    private void ResetServices()
    {
        lock (_gate)
        {
            _backups.Clear();
        }

        Mails.Clear();
        Uploads.Clear();
        MailAvailable = true;
        DailyLimit = 200;
        SentToday = 0;
        MaxRecipients = 50;
        MaxMessageBytes = 25 * 1024 * 1024;
        MailLimitReached = MailStopped = LosesMailAnswer = StorageFull = BreaksUploads = LosesUploadAnswer = false;
        LimitSays = LimitWords;
        Uploading = null;
        AskingMail = null;
        MailTaken = null;
        QuotaBytes = 1024L * 1024 * 1024;
        OtherBytes = 0;
    }

    private async Task<HttpResponseMessage> ServeAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        const string backups = "/api/v1/backups";
        switch (request.Method.Method, path)
        {
            case ("GET", "/api/v1/mail"):
                if (AskingMail is { } asking)
                {
                    await asking(ct);
                }

                return Json(new
                {
                    available = MailAvailable,
                    senderAddress = MailAvailable ? Sender : null,
                    maxRecipients = MaxRecipients,
                    maxMessageBytes = MaxMessageBytes,
                    dailyLimit = DailyLimit,
                    sentToday = SentToday,
                    sentMonth = SentToday,
                    note = MailAvailable ? null : "MatCloud hat keinen Mailserver.",
                });
            case ("POST", "/api/v1/mail/send"):
                return await MailAsync(request, ct);
            case ("GET", backups):
                return List();
            case ("PUT", _) when path.StartsWith(backups + "/", StringComparison.Ordinal):
                return await UploadAsync(request, Uri.UnescapeDataString(path[(backups.Length + 1)..]), ct);
            case ("GET", _) when Find(path, backups) is { } found:
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(found.Content) };
            case ("DELETE", _) when Find(path, backups) is { } gone:
                lock (_gate)
                {
                    _backups.Remove(gone);
                }

                return new HttpResponseMessage(HttpStatusCode.NoContent);
            default:
                return Refusal(HttpStatusCode.NotFound);
        }
    }

    private async Task<HttpResponseMessage> MailAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsByteArrayAsync(ct))!;
        if (MailStopped)
        {
            return Refusal(HttpStatusCode.Forbidden, StoppedWords);
        }

        if (!MailAvailable)
        {
            return Refusal(HttpStatusCode.ServiceUnavailable, "MatCloud hat keinen Mailserver.");
        }

        if (MailLimitReached || SentToday >= DailyLimit)
        {
            return Refusal(HttpStatusCode.TooManyRequests, LimitSays);
        }

        Mails.Enqueue(new FakeMail(
            Texts(body["to"]), Texts(body["cc"]), Texts(body["bcc"]), (string)body["subject"]!, (string)body["text"]!, (string?)body["senderName"], (string?)body["replyTo"],
            [.. (body["attachments"] as JsonArray ?? []).Select(a => ((string)a!["fileName"]!, (string)a["contentType"]!, Convert.FromBase64String((string)a["content"]!)))]));
        SentToday++;
        MailTaken?.Invoke();
        if (LosesMailAnswer)
        {
            throw new HttpRequestException("The response ended prematurely.");
        }

        return Json(new { id = ++_numbers, sentAt = "2026-06-15T08:00:00+00:00" });
    }

    private HttpResponseMessage List()
    {
        lock (_gate)
        {
            return Json(new
            {
                items = _backups.AsEnumerable().Reverse().Select(b => (object)Info(b)).ToList(),
                usedBytes = OtherBytes + _backups.Sum(b => b.Content.LongLength),
                quotaBytes = QuotaBytes,
                keep = 10,
            });
        }
    }

    private async Task<HttpResponseMessage> UploadAsync(HttpRequestMessage request, string name, CancellationToken ct)
    {
        Uploads.Enqueue(request.RequestUri!.Query);
        if (Uploading is { } wait)
        {
            await wait(ct);
        }

        if (StorageFull)
        {
            return Json(new { message = FullWords, field = "quota" }, HttpStatusCode.InsufficientStorage);
        }

        if (BreaksUploads)
        {
            await using var body = await request.Content!.ReadAsStreamAsync(ct);
            await body.ReadExactlyAsync(new byte[100], ct);
            throw new HttpRequestException("The connection was closed.");
        }

        var stored = Put(name, await request.Content!.ReadAsByteArrayAsync(ct), own: true);
        var keep = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["keep"]!, System.Globalization.CultureInfo.InvariantCulture);
        lock (_gate)
        {
            foreach (var old in _backups.Where(b => b.OwnDevice).Reverse().Skip(keep).ToList())
            {
                _backups.Remove(old);
            }
        }

        if (LosesUploadAnswer)
        {
            throw new HttpRequestException("The response ended prematurely.");
        }

        return Json(Info(stored), HttpStatusCode.Created);
    }

    private FakeBackup? Find(string path, string backups) =>
        path.StartsWith(backups + "/", StringComparison.Ordinal) ? Backups.FirstOrDefault(b => b.Id == path[(backups.Length + 1)..]) : null;

    private static object Info(FakeBackup b) => new
    {
        id = b.Id, name = b.Name, size = b.Content.LongLength, createdAt = b.CreatedAt, deviceName = b.DeviceName, encrypted = b.Encrypted, sha256 = b.Sha256, ownDevice = b.OwnDevice,
    };

    private static List<string> Texts(JsonNode? list) => [.. (list as JsonArray ?? []).Select(t => (string)t!)];
}
