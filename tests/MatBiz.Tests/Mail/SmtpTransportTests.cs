using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using SmtpServer;
using SmtpServer.Authentication;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace MatBiz.Tests.Mail;

/// <summary>
/// The own server (<see cref="SmtpTransport"/> with MailKit) against an SMTP receiver inside the test process (the package SmtpServer, only
/// here): text, umlauts in the subject, an attachment, a blind copy, and a wrong password in words. No mail leaves the machine.
/// </summary>
public sealed class SmtpTransportTests : IClassFixture<MailFactory>, IAsyncLifetime
{
    private const string User = "biz";
    private const string Secret = "geheim-1234";

    private readonly MailFactory _app;
    private readonly SmtpSink _sink = new();

    public SmtpTransportTests(MailFactory app)
    {
        _app = app;

        // the way in memory steps aside: the own server of the settings is the way
        _app.Transport.IsAvailable = false;
    }

    public Task InitializeAsync() => _sink.StartAsync();

    public async Task DisposeAsync() => await _sink.DisposeAsync();

    [DatabaseFact]
    public async Task A_mail_goes_to_the_own_server_with_umlauts_an_attachment_and_a_blind_copy()
    {
        var company = await _app.CompanyAsync("SMTP", email: "info@smtp.test");
        await SetServerAsync(company.Id, Secret);
        await _app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<MailSettingsService>().SaveCompanyAsync(
            new MailCompanyInput(null, null, "archiv@smtp.test", null)));
        var status = await _app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IMail>().StatusAsync());
        Assert.Equal(new MailStatusDto(true, MailWay.Smtp, "rechnung@smtp.test", false), status);

        var subject = "Rechnung f\u00fcr M\u00fcller \u2013 Gr\u00f6\u00dfe " + MailFactory.Tag();
        byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];
        await _app.QueueAsync(TestActors.Person(company.Id), new MailRequest(
            "kunde@example.com", null, subject, "Gr\u00fc\u00dfe aus der Buchhaltung.", [new MailAttachment("Rechnung M\u00e4rz.pdf", "application/pdf", pdf)]));
        await _app.SendAllDueAsync();

        var row = Assert.Single(await _app.DeliveriesAsync(company.Id));
        Assert.Equal((MailDeliveryState.Sent, MailWay.Smtp, (string?)null), (row.State, row.Way, row.Error));
        var (envelope, message) = Assert.Single(_sink.Received, r => r.Message.Subject == subject);
        Assert.Equal(["kunde@example.com", "archiv@smtp.test"], envelope);
        Assert.Empty(message.Bcc);
        Assert.Equal("rechnung@smtp.test", Assert.Single(message.From.Mailboxes).Address);
        Assert.Equal("info@smtp.test", Assert.Single(message.ReplyTo.Mailboxes).Address);
        Assert.Equal("Gr\u00fc\u00dfe aus der Buchhaltung.", message.TextBody?.TrimEnd());
        var attachment = Assert.Single(message.Attachments.OfType<MimePart>());
        Assert.Equal("Rechnung M\u00e4rz.pdf", attachment.FileName);
        using var bytes = new MemoryStream();
        await attachment.Content!.DecodeToAsync(bytes);
        Assert.Equal(pdf, bytes.ToArray());
        Assert.Equal(User, _sink.SignedIn.Last());
    }

    [DatabaseFact]
    public async Task A_wrong_password_is_reported_in_words()
    {
        var company = await _app.CompanyAsync("Falsches Kennwort");
        await SetServerAsync(company.Id, "falsch");

        // the test mail answers at once
        var error = await _app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<IMail>().SendTestAsync("kunde@example.com"));
        Assert.Equal(Text.In("de", "mail.Error.AuthFailed"), error);

        // a queued mail says the same in its log and tries again later
        await _app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, "Kennwort " + MailFactory.Tag(), "Text"));
        await _app.SendAllDueAsync();
        var rows = await _app.DeliveriesAsync(company.Id);
        Assert.All(rows, r => Assert.Equal(Text.In("de", "mail.Error.AuthFailed"), r.Error));
        Assert.Equal([MailDeliveryState.Failed, MailDeliveryState.Pending], rows.Select(r => r.State));
        Assert.DoesNotContain(_sink.Received, r => (r.Message.Subject ?? string.Empty).StartsWith("Kennwort ", StringComparison.Ordinal));
    }

    private Task SetServerAsync(long companyId, string password) =>
        _app.AsAsync(TestActors.Admin(companyId), sp => sp.GetRequiredService<MailSettingsService>().SaveServerAsync(
            new MailServerInput(MailRoute.Smtp, "127.0.0.1", _sink.Port, MailSecurity.None, User, password, false, "rechnung@smtp.test")));

    /// <summary>An SMTP receiver on a free port of this machine that wants <see cref="User"/> and <see cref="Secret"/>.</summary>
    private sealed class SmtpSink : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private Task? _running;

        public int Port { get; } = FreePort();

        public ConcurrentQueue<(List<string> Envelope, MimeMessage Message)> Received { get; } = new();

        public ConcurrentQueue<string> SignedIn { get; } = new();

        public Task StartAsync()
        {
            var options = new SmtpServerOptionsBuilder()
                .ServerName("localhost")
                .Endpoint(e => e.Endpoint(new IPEndPoint(IPAddress.Loopback, Port)).AllowUnsecureAuthentication(true).AuthenticationRequired(true))
                .Build();
            var services = new SmtpServer.ComponentModel.ServiceProvider();
            services.Add(new Store(this));
            services.Add(new Authenticator(this));
            _running = new SmtpServer.SmtpServer(options, services).StartAsync(_stop.Token);
            return Task.CompletedTask;
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            try
            {
                if (_running is not null)
                {
                    await _running;
                }
            }
            catch (OperationCanceledException)
            {
                // stopped
            }

            _stop.Dispose();
        }

        private static int FreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private sealed class Store(SmtpSink sink) : MessageStore
        {
            public override async Task<SmtpResponse> SaveAsync(ISessionContext context, IMessageTransaction transaction, ReadOnlySequence<byte> buffer, CancellationToken cancellationToken)
            {
                using var stream = new MemoryStream(buffer.ToArray());
                var message = await MimeMessage.LoadAsync(stream, cancellationToken);
                sink.Received.Enqueue(([.. transaction.To.Select(m => m.User + "@" + m.Host)], message));
                return SmtpResponse.Ok;
            }
        }

        private sealed class Authenticator(SmtpSink sink) : UserAuthenticator
        {
            public override Task<bool> AuthenticateAsync(ISessionContext context, string user, string password, CancellationToken cancellationToken)
            {
                var ok = user == User && password == Secret;
                if (ok)
                {
                    sink.SignedIn.Enqueue(user);
                }

                return Task.FromResult(ok);
            }
        }
    }
}
