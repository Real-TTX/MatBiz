using MatBiz.Contracts.Home;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Todos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Home;

/// <summary>The registration of "Heute" (K-18).</summary>
internal static class HomeServices
{
    /// <summary>
    /// <see cref="IHome"/>, <see cref="IHomeLayout"/>, the step of the section <c>home</c> of an industry and the kernel's own tile
    /// <see cref="TodosTile"/> (the card "Zu erledigen") in the kernel's manifest.
    /// </summary>
    public static void AddHome(IServiceCollection services)
    {
        services.DescribeKernel(kernel => kernel.Tile<TodosTile>());
        services.TryAddScoped(sp => new HomeTiles(sp.GetRequiredService<IModules>(), sp, sp.GetRequiredService<ILogger<HomeTiles>>()));
        services.TryAddScoped(sp => new HomeLayoutService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped<IHomeLayout>(sp => sp.GetRequiredService<HomeLayoutService>());
        services.TryAddScoped<IHome>(sp => new HomeService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<KernelDbContext>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<HomeTiles>(),
            sp.GetRequiredService<ITodos>(),
            sp.GetService<IPersonPreferences>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ILogger<HomeService>>()));
        services.TryAddScoped(sp => new TodosTile(sp.GetRequiredService<ITodos>()));
        services.AddEditionStep<HomeEditionStep>();
    }
}

/// <summary>
/// The kernel's tile <c>kernel.todos</c>: the card "Zu erledigen" with the count of the open points (its points are <see cref="HomeDto.Todos"/>).
/// Wide, after the key figures of the modules; a layout or an industry can move or hide it like any other tile.
/// </summary>
internal sealed class TodosTile(ITodos todos) : ITile
{
    /// <summary>The id of the card.</summary>
    public const string TileId = "kernel.todos";

    public string Id => TileId;

    public string? Permission => null;

    public TileSize Size => TileSize.Wide;

    public int Order => 200;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new TileDto(Id, TileKind.Todos, context.Text("home.Todos.Title"))
        {
            Icon = "list-checks",
            Href = "/Todos",
            MoreText = context.Text("home.Todos.All"),
            Todos = new TodoTile(await todos.OpenCountAsync(ct)),
        };
    }
}
