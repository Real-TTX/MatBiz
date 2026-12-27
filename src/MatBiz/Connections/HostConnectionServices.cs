using MatBiz.Host.Connections.Ai;
using MatBiz.Host.Connections.Cards;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatPlatform;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Host.Connections;

/// <summary>Registering the connections of the standalone MatBiz (C-04).</summary>
internal static class HostConnectionServices
{
    /// <summary>The longest time a question to MatCloud may take: somebody waits on the page for it.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The longest time handing over a mail may take (C-05): up to 20 MB, and MatCloud answers only when its mail server has taken it. Giving up earlier
    /// would leave more mails nobody knows about.
    /// </summary>
    public static readonly TimeSpan MailTimeout = TimeSpan.FromMinutes(3);

    /// <summary>How long a backup waits for the word that MatCloud takes it (<see cref="CloudAnswers"/>); without one it goes out all the same.</summary>
    public static readonly TimeSpan ContinueTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The account of MatCloud as <see cref="ICloudAccount"/>: MatPlatform's <c>MatCloudConnection</c> as the app <c>matbiz</c> with its file in the data
    /// folder, the running sign-in, the card and its last check, the way of the mails through it (C-05). Its HTTP client follows no redirect (the key of the device would go along to
    /// another host), keeps no cookies, writes no header to a log and reads answers through <see cref="CloudAnswers"/>.
    /// </summary>
    public static IServiceCollection AddMatBizConnections(this IServiceCollection services, HostSettings host, IConfiguration configuration)
    {
        services.AddMatCloudConnection(o =>
        {
            o.App = "matbiz";
            o.AppName = "MatBiz";
            o.AppVersion = AppInfo.Version;
            o.DataDirectory = host.DataDirectory;
            o.PublicUrl = configuration[KernelSettings.PublicUrlVariable];

            // MatPlatform has one limit for a mail and for every other question: the others are held to theirs by CloudAnswers
            o.RequestTimeout = MailTimeout;
        });
        services.AddHttpClient(MatCloudConnection.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                Expect100ContinueTimeout = ContinueTimeout,
            })
            .AddHttpMessageHandler(() => new CloudAnswers(RequestTimeout))
            .RedactLoggedHeaders(_ => true);

        services.TryAddSingleton<CloudMemory>();
        services.TryAddSingleton<CloudSignIn>();
        services.TryAddScoped<ICloudAccount, MatCloudAccount>();
        services.AddScoped<IMailTransport, CloudMailTransport>();
        services.AddConnectionCheck(MatCloudAccount.ConnectionId);
        services.AddConnectionCard<MatCloudCard>();
        return services.AddCards();
    }

    /// <summary>
    /// The cards of what the core connects itself (C-10): MatIdentity, mail, NAS and the devices. The check of MatIdentity has an HTTP client of its own
    /// with the rules of the one of MatCloud: no redirect, no cookies, an answer in time and of a size. It logs nothing itself (an answer that is no HTTP would
    /// stand in the message of its exception); the check logs what came out in the words of MatBiz.
    /// </summary>
    private static IServiceCollection AddCards(this IServiceCollection services)
    {
        services.AddHttpClient(IdentityProbe.HttpClientName, c =>
            {
                c.Timeout = RequestTimeout;
                c.MaxResponseContentBufferSize = CloudAnswers.MaxBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            })
            .RemoveAllLoggers();
        services.TryAddScoped<IdentityProbe>();

        services.AddConnectionCheck(IdentityCard.ConnectionId);
        services.AddConnectionCard<IdentityCard>();
        services.AddConnectionCheck(MailCard.ConnectionId);
        services.AddConnectionCard<MailCard>();
        services.AddConnectionCheck(NasCard.ConnectionId);
        services.AddConnectionCard<NasCard>();
        services.AddConnectionCard<DevicesCard>();

        // the kernel has these connections itself, one per company (C-07, C-08); here are only their cards
        services.AddConnectionCard<MatPaperCard>();
        services.AddConnectionCard<MatDoCard>();
        return services.AddLanguageModel();
    }

    /// <summary>
    /// The way to the language model (C-06) and its card. The HTTP client has the rules of the one of MatIdentity; only the time is not its business, a model
    /// may think longer than a page waits elsewhere (<see cref="AiRequest.Timeout"/>).
    /// </summary>
    private static IServiceCollection AddLanguageModel(this IServiceCollection services)
    {
        services.AddHttpClient(MatAiGateway.HttpClientName, c =>
            {
                c.Timeout = Timeout.InfiniteTimeSpan;
                c.MaxResponseContentBufferSize = MatAiGateway.MaxAnswerBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            })
            .RemoveAllLoggers();
        services.AddScoped<IAiGateway, MatAiGateway>();
        services.AddConnectionCard<MatAiCard>();
        return services;
    }
}
