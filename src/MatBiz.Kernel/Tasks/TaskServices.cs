using System.Net;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Tasks;

/// <summary>The registration of the tasks in MatDo (C-08).</summary>
internal static class TaskServices
{
    /// <summary>
    /// The settings, the right, the handlers of the four events of a point and of the modules going on and off in the kernel's manifest, the HTTP client (no redirect: the key
    /// would go along; no cookies; nothing in a log), the services, the entry "MatDo" of the settings and the worker.
    /// </summary>
    public static void AddTasks(IServiceCollection services)
    {
        foreach (var setting in TaskSettings.All)
        {
            services.AddKernelSetting(setting);
        }

        services.AddConnectionCheck(TaskBoardService.ConnectionId, perCompany: true);
        services.AddKernelRight(KernelRights.ConnectionsManage, "tasks.Right.Connections", RightLevel.Manager, "tasks.Right.Connections.Hint");
        services.DescribeKernel(kernel => kernel
            .On<TaskOnTodo>(TodoEvents.Created)
            .On<TaskOnTodo>(TodoEvents.Changed)
            .On<TaskOnTodo>(TodoEvents.Done)
            .On<TaskOnTodo>(TodoEvents.Removed)
            .On<TaskOnModule>(ModuleEvents.Enabled)
            .On<TaskOnModule>(ModuleEvents.Disabled));

        services.AddHttpClient(MatDoClient.HttpClientName, client =>
            {
                // every call has its own time
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.MaxResponseContentBufferSize = MatDoClient.MaxAnswerBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            })
            .RemoveAllLoggers();
        services.TryAddSingleton<ITaskBoard>(sp => new MatDoClient(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<MatDoClient>>()));
        services.TryAddSingleton<TaskTurns>();
        services.TryAddSingleton<TaskSignIns>();

        services.TryAddScoped(sp => new TaskStore(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<ISecretProtector>()));
        services.TryAddScoped(sp => new TaskSync(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<TaskStore>(), sp.GetRequiredService<ITaskBoard>(),
            sp.GetRequiredService<TaskTurns>(), sp.GetRequiredService<TodoService>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<IAccounts>(),
            sp.GetRequiredService<IPeopleReader>(), sp.GetRequiredService<IRightsResolver>(), sp.GetRequiredService<IKernelSettings>(), sp.GetRequiredService<ConnectionChecks>(),
            sp.GetRequiredService<ILogger<TaskSync>>()));
        services.TryAddScoped(sp => new TaskBoardService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<TaskStore>(), sp.GetRequiredService<TaskSync>(),
            sp.GetRequiredService<TaskSignIns>(), sp.GetRequiredService<ITaskBoard>(), sp.GetRequiredService<ConnectionChecks>(), sp.GetRequiredService<IAccounts>(), sp.GetRequiredService<IAuditLog>()));
        services.TryAddScoped(sp => new TaskOnTodo(sp.GetRequiredService<TaskSync>()));
        services.TryAddScoped(sp => new TaskOnModule(sp.GetRequiredService<TaskSync>()));

        services.AddSettingsEntry(new SettingsEntry(
            "matdo", "tasks.Title", "tasks.Entry.Text", "list-checks", TaskBoardService.Page, KernelRights.ConnectionsManage, SettingsGroup.Company, 49));
        services.TryAddSingleton<TaskWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<TaskWorker>());
    }
}

/// <summary>A point was made, changed, done or deleted: what its task needs is noted; the worker sends it.</summary>
internal sealed class TaskOnTodo(TaskSync sync) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return sync.PlanAsync([envelope.DataAs<TodoEvent>().Id], retry: true, ct);
    }
}

/// <summary>A module went on or off: its points are shown again or not any more.</summary>
internal sealed class TaskOnModule(TaskSync sync) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => sync.PlanAsync(null, retry: false, ct);
}
