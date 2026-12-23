using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MimeKit;
using SmtpServer;
using SmtpServer.Authentication;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace MatBiz.Tests.Mail;

/// <summary>An SMTP receiver on a free port of this machine that wants <see cref="User"/> and <see cref="Secret"/>.</summary>
internal sealed class SmtpSink : IAsyncDisposable
{
    public const string User = "biz";
    public const string Secret = "geheim-1234";

    private readonly CancellationTokenSource _stop = new();
    private Task? _running;
    private bool _stopped;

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

    /// <summary>Stops it; a second call does nothing, so a test may stop it early.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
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
