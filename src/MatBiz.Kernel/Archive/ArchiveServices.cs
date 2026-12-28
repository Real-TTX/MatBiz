using System.Net;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Archive;

/// <summary>The registration of filing in MatPaper and fetching from it (C-07).</summary>
internal static class ArchiveServices
{
    /// <summary>The menu entry of the fetched receipts, only while the company is connected.</summary>
    public static readonly KernelMenuEntry ReceiptsEntry = new("paper-receipts", "archive.Receipts.Title", PaperReceiptService.ListPage, "paperclip", KernelRights.ArchiveRead, MenuPlace.Top, 30)
    {
        Condition = typeof(PaperConnected),
    };

    /// <summary>
    /// The settings, the rights, the two events and the handler of the issue in the kernel's manifest, the HTTP client (no redirect: the key would go along; no cookies; nothing
    /// in a log), the services, the lists, the entry "MatPaper" of the settings, the menu entry with its count, and the worker.
    /// </summary>
    public static void AddArchive(IServiceCollection services)
    {
        foreach (var setting in PaperSettings.All)
        {
            services.AddKernelSetting(setting);
        }

        services.AddConnectionCheck(PaperConnectionService.ConnectionId, perCompany: true);
        services.AddKernelRight(KernelRights.ConnectionsManage, "archive.Right.Connections", RightLevel.Manager, "archive.Right.Connections.Hint");
        services.AddKernelRight(KernelRights.ArchiveRead, "archive.Right.Read", RightLevel.Manager, "archive.Right.Read.Hint");
        services.AddKernelRight(KernelRights.ArchiveManage, "archive.Right.Manage", RightLevel.Manager, "archive.Right.Manage.Hint");
        services.DescribeKernel(kernel => kernel
            .Event<ArchiveFiledEvent>(ArchiveEvents.Filed, ArchiveEvents.Version, "archive.Event.Filed", KernelRights.ArchiveRead)
            .Event<ArchiveReceiptEvent>(ArchiveEvents.ReceiptReceived, ArchiveEvents.Version, "archive.Event.ReceiptReceived", KernelRights.ArchiveRead)
            .On<ArchiveOnIssued>(InvoicingEvents.InvoiceIssued)
            .On<ArchiveOnIssued>(InvoicingEvents.CreditNoteIssued)
            .On<ReceiptOnDeleted>(DocumentEvents.Deleted));

        services.AddHttpClient(PaperClient.HttpClientName, client =>
            {
                // every question has its own time (a file takes longer than a page waits)
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.MaxResponseContentBufferSize = PaperClient.MaxAnswerBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            })
            .RemoveAllLoggers();
        services.TryAddSingleton<IPaperArchive>(sp => new PaperClient(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<PaperClient>>()));
        services.TryAddSingleton<PaperPulls>();
        services.AddContractFallback<IReceiptTaker, NullReceiptTaker>();

        services.TryAddScoped(sp => new PaperConnectionService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<IAuditLog>(), sp.GetRequiredService<IPaperArchive>(), sp.GetRequiredService<ConnectionChecks>()));
        services.TryAddScoped(sp => new ArchiveService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PaperConnectionService>(), sp.GetRequiredService<IPaperArchive>(),
            sp.GetRequiredService<IDocumentOutput>(), sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<IInvoiceReader>(), sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<IRecordLinks>(), sp.GetRequiredService<IAuditLog>(), sp.GetRequiredService<ILogger<ArchiveService>>()));
        services.TryAddScoped(sp => new PaperReceiptService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PaperConnectionService>(), sp.GetRequiredService<IPaperArchive>(),
            sp.GetRequiredService<FileService>(), sp.GetRequiredService<Files.FileOptions>(), sp.GetRequiredService<IReceiptTaker>(), sp.GetRequiredService<IRecordLinks>(),
            sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<PaperPulls>(), sp.GetRequiredService<ILogger<PaperReceiptService>>()));
        services.TryAddScoped<ArchiveStatusReader>();
        services.TryAddScoped(sp => new ArchiveOnIssued(sp.GetRequiredService<ArchiveService>()));
        services.TryAddScoped(sp => new ReceiptOnDeleted(sp.GetRequiredService<PaperReceiptService>()));

        services.AddSingleton(new ListSource(ArchiveService.ListId, ArchiveService.ListPage, (sp, ct) => DescribeAsync(sp, s => s.GetRequiredService<ArchiveService>().ListDefinition(), ct)));
        services.AddSingleton(new ListSource(PaperReceiptService.ListId, PaperReceiptService.ListPage, (sp, ct) => DescribeAsync(sp, s => s.GetRequiredService<PaperReceiptService>().ListDefinition(), ct)));
        services.AddSettingsEntry(new SettingsEntry(
            "matpaper", "archive.Title", "archive.Entry.Text", "file-text", PaperConnectionService.Page, KernelRights.ConnectionsManage, SettingsGroup.Company, 48));
        services.TryAddScoped<PaperConnected>();
        services.AddKernelMenuEntry(ReceiptsEntry);
        services.AddMenuBadge<ReceiptsBadge>();
        services.TryAddSingleton<ArchiveWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<ArchiveWorker>());
    }

    private static async Task<Contracts.Lists.ListDefinitionDto?> DescribeAsync(IServiceProvider services, Func<IServiceProvider, Contracts.Lists.ListDefinitionDto> describe, CancellationToken ct) =>
        services.GetRequiredService<IBizHost>().Actor.Has(KernelRights.ArchiveRead) && await services.GetRequiredService<PaperConnectionService>().IsConnectedAsync(ct) ? describe(services) : null;
}

/// <summary>An invoice or a credit note was issued: its files go on their way to MatPaper when the company files there.</summary>
internal sealed class ArchiveOnIssued(ArchiveService archive) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return archive.OnIssuedAsync(envelope.DataAs<InvoiceEvent>().AppId, ct);
    }
}

/// <summary>A draft was deleted: the receipt it was made of waits for a decision again.</summary>
internal sealed class ReceiptOnDeleted(PaperReceiptService receipts) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return receipts.OnDeletedAsync(envelope.DataAs<DocumentDeletedEvent>().AppId, ct);
    }
}

/// <summary>Whether the company is connected with MatPaper: without it no menu has its receipts.</summary>
internal sealed class PaperConnected(PaperConnectionService connection) : IMenuCondition
{
    public Task<bool> IsVisibleAsync(BizActor actor, CancellationToken ct) => connection.IsConnectedAsync(ct);
}

/// <summary>
/// The count at the menu entry (which only a connected company has): the receipts nobody has decided about. It is made for every page, also while the database answers
/// nobody, so it takes no service that reads settings when it is made.
/// </summary>
internal sealed class ReceiptsBadge(KernelDbContext db, IBizHost host) : IMenuBadge
{
    public string Href => ArchiveServices.ReceiptsEntry.Href;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct) =>
        host.Actor.CompanyId is not null && host.Actor.Has(KernelRights.ArchiveRead) && await PaperReceiptService.CountOpenAsync(db, ct) is > 0 and var open
            ? MenuBadge.Count(open, label: Text.In(host.Actor.Language, "archive.Badge.New")) : null;
}

/// <summary>How the connection stands for a client and for the pages (<see cref="ArchiveStatusDto"/>).</summary>
public sealed class ArchiveStatusReader(IBizHost host, PaperConnectionService connection, ArchiveService archive, PaperReceiptService receipts)
{
    /// <summary>The state; without a connection only that.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    public async Task<ArchiveStatusDto> GetAsync(CancellationToken ct = default)
    {
        host.Actor.Demand(KernelRights.ArchiveRead);
        if (await connection.BindingAsync(ct) is not { } binding)
        {
            return new ArchiveStatusDto(false, false, 0, 0, 0);
        }

        var (pending, failed) = await archive.CountAsync(ct);
        return new ArchiveStatusDto(true, binding.IsFiling, pending, failed, await receipts.OpenCountAsync(ct))
        {
            Person = await connection.PersonAsync(ct),
            CanWrite = binding.CanWrite,
            LastPull = await receipts.LastPullAsync(ct),
        };
    }

    /// <summary>Stops what makes no sense without a connection.</summary>
    /// <exception cref="Contracts.BizException"><see cref="ArchiveErrors.NotConnected"/>.</exception>
    public async Task RequireConnectionAsync(CancellationToken ct = default)
    {
        if (!await connection.IsConnectedAsync(ct))
        {
            throw new Contracts.BizException(ArchiveErrors.NotConnected, "archive.Error.NotConnected");
        }
    }
}
