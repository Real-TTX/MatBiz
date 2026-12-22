using MatBiz.Contracts.People;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace MatBiz.Kernel.Todos;

/// <summary>The registration of "Zu erledigen" (K-17).</summary>
internal static class TodoServices
{
    /// <summary>The entry "Aufgaben" above the areas, after "Heute".</summary>
    public static readonly KernelMenuEntry MenuEntry = new("todos", "todos.Menu", "/Todos/Index", "list-checks", null, MenuPlace.Top, 20);

    /// <summary>
    /// The four events <c>kernel.todo.*</c> and the record type <c>kernel.todo</c> in the kernel's manifest, <see cref="ITodos"/> and
    /// <see cref="ITodoSink"/>, the menu entry with its count of due points, the points in the client's stream (K-16) and the background
    /// service <see cref="TodoRefresher"/>; for the platform (C-01) the tile <c>openTodos</c> and the widget <c>todos</c>.
    /// </summary>
    public static void AddTodos(IServiceCollection services)
    {
        services.DescribeKernel(kernel => kernel
            .Event<TodoEvent>(TodoEvents.Created, TodoEvents.Version, "todos.Event.Created")
            .Event<TodoEvent>(TodoEvents.Changed, TodoEvents.Version, "todos.Event.Changed")
            .Event<TodoEvent>(TodoEvents.Done, TodoEvents.Version, "todos.Event.Done")
            .Event<TodoEvent>(TodoEvents.Removed, TodoEvents.Version, "todos.Event.Removed")
            .RecordType(TodoService.RecordType, "todos.Record", "list-checks", "/Todos/Edit?id={id}")
            .RecordSource<TodoRecordSource>());

        services.TryAddScoped(sp => new TodoService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IAccounts>(), sp.GetRequiredService<IPeopleReader>(), sp.GetRequiredService<ICompanyClock>()));
        services.TryAddScoped<ITodos>(sp => sp.GetRequiredService<TodoService>());
        services.TryAddScoped<ITodoSink>(sp => sp.GetRequiredService<TodoService>());
        services.AddKernelMenuEntry(MenuEntry);
        services.AddMenuBadge<TodoBadge>();
        services.AddChangeRecords<TodoChangeRecords>();
        services.AddPlatformStateSource<TodoPlatformValues>();
        services.AddPlatformListSource<TodoPlatformValues>();
        services.TryAddSingleton<TodoRefresher>();
        services.AddHostedService(sp => sp.GetRequiredService<TodoRefresher>());
    }
}

/// <summary>The count at "Aufgaben": the open points that are due today or earlier, for the one who acts.</summary>
internal sealed class TodoBadge(ITodos todos, IBizHost host) : IMenuBadge
{
    public string Href => TodoServices.MenuEntry.Href;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        var due = await todos.DueCountAsync(ct);
        return due == 0 ? null : MenuBadge.Count(due, MenuBadgeTone.Warn, Texts.Text.In(host.Actor.Language, "todos.Badge.Due"));
    }
}

/// <summary>The points in <c>GET changes</c> (K-16): as <c>GET todos/{id}</c> answers them, only those the one who asks sees.</summary>
internal sealed class TodoChangeRecords(TodoService todos) : IChangeRecords
{
    public string RecordType => TodoService.RecordType;

    public string? ReadPermission => null;

    public Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => todos.ReadAsync(ids, ct);
}
