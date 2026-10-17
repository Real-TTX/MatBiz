using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;

namespace MatBiz.Web.Pages;

/// <summary>The global search: every module that is on and brings a search provider answers, each with its own rights.</summary>
[RequirePermission(PlatformCoreModule.Permissions.Search)]
public sealed class SearchModel(ModuleRegistry registry, IPlatformContext platform, IServiceProvider services, ILogger<SearchModel> logger) : PageModelBase
{
    public const int PerProvider = 10;

    public sealed record Group(string Title, IReadOnlyList<SearchHit> Hits);

    public string? Q { get; private set; }

    public List<Group> Groups { get; } = [];

    public async Task OnGetAsync(string? q, CancellationToken ct)
    {
        Head("Suche", "Über alle Module, für die du Rechte hast.");
        Q = q?.Trim();
        if (string.IsNullOrEmpty(Q) || Q.Length < 2)
        {
            return;
        }

        foreach (var module in registry.Modules.Where(m => registry.IsEnabled(m.Id, platform.TenantId)))
        {
            foreach (var type in module.Description.SearchProviders)
            {
                var provider = (ISearchProvider)services.GetRequiredService(type);
                if (provider.Permission is not null && !platform.Has(provider.Permission))
                {
                    continue;
                }

                try
                {
                    var hits = await provider.SearchAsync(Q, PerProvider, ct);
                    if (hits.Count > 0)
                    {
                        Groups.Add(new Group(provider.Title, hits));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The search provider {Provider} failed", type.Name);
                }
            }
        }
    }
}
