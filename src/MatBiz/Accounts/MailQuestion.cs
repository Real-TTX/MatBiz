using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;

namespace MatBiz.Host.Accounts;

/// <summary>
/// Asks whether mails can go out, beside a page that does not wait for the answer (C-05): the way through MatCloud has to ask there, and signing in depends
/// on no other server. One question at a time and at most one in <see cref="Interval"/>, however many people open the page.
/// </summary>
internal sealed class MailQuestion(IServiceScopeFactory scopes, TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<MailQuestion> logger)
{
    /// <summary>The shortest time between two questions.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private DateTimeOffset? _asked;

    /// <summary>The question that runs, or the last one; it never fails.</summary>
    public Task Last { get; private set; } = Task.CompletedTask;

    /// <summary>Asks unless a question runs or was asked a moment ago; comes back at once.</summary>
    public void Ask()
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            if (!Last.IsCompleted || (_asked is { } asked && now - asked < Interval))
            {
                return;
            }

            _asked = now;

            // it outlives the request: it takes nothing of its flow along (the request, its actor, its language)
            using (ExecutionContext.SuppressFlow())
            {
                Last = Task.Run(AskAsync, CancellationToken.None);
            }
        }
    }

    private async Task AskAsync()
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                await scope.ServiceProvider.GetRequiredService<IMail>().StatusAsync(lifetime.ApplicationStopping);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Whether mails can go out could not be asked.");
        }
        catch (OperationCanceledException)
        {
            // the application is stopping
        }
    }
}
