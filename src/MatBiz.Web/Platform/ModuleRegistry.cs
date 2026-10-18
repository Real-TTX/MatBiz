using System.Collections.Concurrent;
using System.Reflection;
using MatBiz.Core.Versioning;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>A module the platform runs: the module, what it described, where it came from.</summary>
public sealed record RegisteredModule(IMatBizModule Module, ModuleBuilder Description, Assembly Assembly, bool IsCore, string? PluginId)
{
    public string Id => Module.Id;

    public bool IsPlugin => PluginId is not null;
}

/// <summary>A module that could not be started (a plugin): it is left out, the rest of the application runs.</summary>
public sealed record ModuleFailure(string Id, string? PluginId, string Message);

/// <summary>
/// The registry of the modules: built once at start from the built-in modules (every <c>MatBiz.Modules.*.dll</c> next to the application) and the
/// enabled assembly plugins. It checks what the modules describe (ids, prefixes, duplicates, dependencies, the platform version), orders them by their
/// dependencies, registers their services and databases, maps their APIs, migrates their schemas and knows which module is on in which tenant.
/// </summary>
public sealed class ModuleRegistry
{
    /// <summary>Ids a module may not have: they are addresses of the platform itself.</summary>
    public static readonly IReadOnlySet<string> ReservedIds = new HashSet<string>(StringComparer.Ordinal)
    {
        "platform", "api", "admin", "account", "share", "s", "search", "error", "health", "openapi", "ui", "css", "js", "plugins", "m",
    };

    private readonly List<RegisteredModule> _modules = [];
    private readonly List<ModuleFailure> _failures = [];
    private readonly Dictionary<string, PermissionDefinition> _permissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EventDefinition> _events = new(StringComparer.Ordinal);
    private ConcurrentDictionary<(long, string), bool> _states = new();

    public ModuleRegistry(IEnumerable<(IMatBizModule Module, bool IsCore, string? PluginId)> candidates)
    {
        var described = new List<RegisteredModule>();
        foreach (var (module, isCore, pluginId) in candidates)
        {
            try
            {
                described.Add(Describe(module, isCore, pluginId));
            }
            catch (Exception ex) when (pluginId is not null)
            {
                _failures.Add(new ModuleFailure(SafeId(module), pluginId, ex.Message));
            }
        }

        foreach (var module in Order(described))
        {
            try
            {
                Admit(module);
                _modules.Add(module);
            }
            catch (Exception ex) when (module.IsPlugin)
            {
                _failures.Add(new ModuleFailure(module.Id, module.PluginId, ex.Message));
            }
        }
    }

    public IReadOnlyList<RegisteredModule> Modules => _modules;

    public IReadOnlyList<ModuleFailure> Failures => _failures;

    public IEnumerable<PermissionDefinition> Permissions => _permissions.Values;

    public IEnumerable<EventDefinition> Events => _events.Values.OrderBy(e => e.Type, StringComparer.Ordinal);

    public RegisteredModule? Find(string? id) => id is null ? null : _modules.FirstOrDefault(m => m.Id == id);

    public PermissionDefinition? Permission(string key) => _permissions.GetValueOrDefault(key);

    public EventDefinition? Event(string type) => _events.GetValueOrDefault(type);

    /// <summary>The page of a kind of record (<c>crm.customer</c>), whatever the tenant.</summary>
    public RecordPageDefinition? RecordPage(string? type)
        => type is null ? null : _modules.SelectMany(m => m.Description.RecordPages).FirstOrDefault(p => p.Type == type);

    /// <summary>A value list a module declared (<c>crm.industry</c>).</summary>
    public LookupDefinition? Lookup(string? key)
        => key is null ? null : _modules.SelectMany(m => m.Description.Lookups).FirstOrDefault(l => l.Key == key);

    public IEnumerable<LookupDefinition> Lookups => _modules.SelectMany(m => m.Description.Lookups);

    /// <summary>A kind of record that carries custom fields (<c>crm.customer</c>).</summary>
    public FieldTargetDefinition? FieldTarget(string? type)
        => type is null ? null : _modules.SelectMany(m => m.Description.FieldTargets).FirstOrDefault(t => t.Type == type);

    public IEnumerable<FieldTargetDefinition> FieldTargets => _modules.SelectMany(m => m.Description.FieldTargets);

    /// <summary>Every database of every module, the platform's first.</summary>
    public IEnumerable<DatabaseDefinition> Databases => _modules.SelectMany(m => m.Description.Databases);

    /// <summary>The built-in modules: every type implementing <see cref="IMatBizModule"/> in a <c>MatBiz.Modules.*.dll</c> of the application folder.</summary>
    public static IEnumerable<IMatBizModule> DiscoverBuiltIn(string baseDirectory)
    {
        foreach (var file in Directory.EnumerateFiles(baseDirectory, "MatBiz.Modules.*.dll").Order(StringComparer.Ordinal))
        {
            var assembly = Assembly.Load(AssemblyName.GetAssemblyName(file));
            foreach (var module in Instantiate(assembly))
            {
                yield return module;
            }
        }
    }

    /// <summary>The modules of an assembly: its public, non-abstract types implementing <see cref="IMatBizModule"/> with a public constructor without parameters.</summary>
    public static IEnumerable<IMatBizModule> Instantiate(Assembly assembly)
        => assembly.GetExportedTypes()
            .Where(t => typeof(IMatBizModule).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (IMatBizModule)Activator.CreateInstance(t)!);

    // -------------------------------------------------------------------------------------------------------------------------------------
    // State per tenant
    // -------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Whether a module is on in a tenant. The platform is always on; a module needs a tenant and is on unless switched off there.</summary>
    public bool IsEnabled(string moduleId, long? tenantId)
    {
        var module = Find(moduleId);
        if (module is null)
        {
            return false;
        }

        if (module.IsCore)
        {
            return true;
        }

        if (tenantId is not { } tenant)
        {
            return false;
        }

        if (_states.TryGetValue((tenant, moduleId), out var enabled) && !enabled)
        {
            return false;
        }

        // A module whose dependency is off is off as well.
        return module.Module.DependsOn.All(d => IsEnabled(d, tenantId));
    }

    public async Task LoadStatesAsync(IDbContextFactory<PlatformDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.ModuleState.AsNoTracking().ToListAsync(ct);
        _states = new ConcurrentDictionary<(long, string), bool>(rows.ToDictionary(r => (r.TenantId, r.ModuleId), r => r.IsEnabled));
    }

    /// <summary>Switches a module on or off for a tenant. Returns a message for the person when it cannot be done.</summary>
    public async Task<string?> SetEnabledAsync(IDbContextFactory<PlatformDbContext> factory, long tenantId, string moduleId, bool enabled, CancellationToken ct = default)
    {
        var module = Find(moduleId);
        if (module is null)
        {
            return "Dieses Modul gibt es nicht.";
        }

        if (module.IsCore)
        {
            return "Der Plattformkern kann nicht ausgeschaltet werden.";
        }

        if (enabled)
        {
            var missing = module.Module.DependsOn.FirstOrDefault(d => !IsEnabled(d, tenantId));
            if (missing is not null)
            {
                return $"{module.Module.Name} braucht das Modul {Find(missing)?.Module.Name ?? missing}; schalte es zuerst ein.";
            }
        }
        else
        {
            var dependent = _modules.FirstOrDefault(m => m.Module.DependsOn.Contains(moduleId) && IsEnabled(m.Id, tenantId));
            if (dependent is not null)
            {
                return $"{dependent.Module.Name} braucht {module.Module.Name}; schalte zuerst {dependent.Module.Name} aus.";
            }
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.ModuleState.FirstOrDefaultAsync(s => s.TenantId == tenantId && s.ModuleId == moduleId, ct);
        if (row is null)
        {
            db.ModuleState.Add(new ModuleState { TenantId = tenantId, ModuleId = moduleId, IsEnabled = enabled });
        }
        else
        {
            row.IsEnabled = enabled;
        }

        await db.SaveChangesAsync(ct);
        _states[(tenantId, moduleId)] = enabled;
        return null;
    }

    // -------------------------------------------------------------------------------------------------------------------------------------
    // Registration
    // -------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Registers the services and databases of every module. A plugin that fails here is left out (see <see cref="Failures"/>).</summary>
    public void RegisterServices(IServiceCollection services, string connectionString, string dataDirectory, IConfiguration configuration)
    {
        foreach (var module in _modules.ToList())
        {
            try
            {
                foreach (var database in module.Description.Databases)
                {
                    AddDatabaseMethod.MakeGenericMethod(database.ContextType).Invoke(null, [services, connectionString, database.Schema]);
                }

                var types = module.Description.DashboardTiles
                    .Concat(module.Description.SearchProviders)
                    .Concat(module.Description.ShareProviders)
                    .Concat(module.Description.Subscriptions.Select(s => s.HandlerType))
                    .Distinct();
                foreach (var type in types)
                {
                    services.AddScoped(type);
                }

                var folder = Path.Combine(dataDirectory, "modules", module.Id);
                module.Module.ConfigureServices(services, new ModuleContext(module.Id, connectionString, folder, configuration));
            }
            catch (Exception ex) when (module.IsPlugin)
            {
                _modules.Remove(module);
                _failures.Add(new ModuleFailure(module.Id, module.PluginId, "Registrierung fehlgeschlagen: " + ex.Message));
            }
        }
    }

    private static readonly MethodInfo AddDatabaseMethod = typeof(ModuleRegistry).GetMethod(nameof(AddDatabase), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void AddDatabase<TContext>(IServiceCollection services, string connectionString, string schema) where TContext : ModuleDbContext
        => services.AddDbContext<TContext>(options => options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", schema)));

    /// <summary>Maps the REST API of every module below <c>/api/v1/{id}</c>, tagged with the module (the platform switches it off per tenant).</summary>
    public void MapApis(IEndpointRouteBuilder app)
    {
        foreach (var module in _modules)
        {
            var group = app.MapGroup("/api/v1/" + module.Id)
                .WithMetadata(new ModuleEndpointMetadata(module.Id))
                .WithTags(module.Module.Name)
                .RequireAuthorization(PlatformPolicies.Api);
            module.Module.MapApi(group);
        }
    }

    /// <summary>Migrates the schema of every module in the order of their dependencies. A plugin whose migration fails is reported, a built-in module stops the start.</summary>
    public async Task MigrateAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        foreach (var module in _modules.ToList())
        {
            foreach (var database in module.Description.Databases)
            {
                try
                {
                    using var scope = services.CreateScope();
                    var db = (DbContext)scope.ServiceProvider.GetRequiredService(database.ContextType);
                    await db.Database.MigrateAsync(ct);
                    logger.LogInformation("Module {Module}: schema {Schema} is up to date", module.Id, database.Schema);
                }
                catch (Exception ex) when (module.IsPlugin)
                {
                    logger.LogError(ex, "Plugin {Plugin}: migration of schema {Schema} failed", module.PluginId, database.Schema);
                    _modules.Remove(module);
                    _failures.Add(new ModuleFailure(module.Id, module.PluginId, "Migration fehlgeschlagen: " + ex.Message));
                }
            }
        }
    }

    // -------------------------------------------------------------------------------------------------------------------------------------
    // Checks
    // -------------------------------------------------------------------------------------------------------------------------------------

    private static RegisteredModule Describe(IMatBizModule module, bool isCore, string? pluginId)
    {
        if (!ModuleBuilder.IdPattern().IsMatch(module.Id ?? string.Empty))
        {
            throw new InvalidOperationException($"Die Modul-Id '{module.Id}' ist ungültig (Kleinbuchstaben, Ziffern und Bindestriche, z. B. crm).");
        }

        if (!isCore && ReservedIds.Contains(module.Id ?? string.Empty))
        {
            throw new InvalidOperationException($"Die Modul-Id '{module.Id}' ist für die Plattform reserviert.");
        }

        if (!SemVersion.TryParse(module.Version, out _))
        {
            throw new InvalidOperationException($"Das Modul {module.Id} hat keine gültige Version ('{module.Version}').");
        }

        var builder = new ModuleBuilder(module);
        module.Describe(builder);

        foreach (var database in builder.Databases)
        {
            if (!ModuleBuilder.IdPattern().IsMatch(database.Schema.Replace('_', '-')))
            {
                throw new InvalidOperationException($"Das Schema '{database.Schema}' des Moduls {module.Id} ist ungültig.");
            }
        }

        foreach (var entry in builder.MenuGroups.SelectMany(g => g.Entries).SelectMany(e => e.Children?.Prepend(e) ?? [e]))
        {
            if (!entry.Href.StartsWith("/" + module.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Der Menüeintrag '{entry.Title}' des Moduls {module.Id} muss auf eine Seite unter /{module.Id} zeigen.");
            }
        }

        var keys = builder.Settings.Select(s => s.Key).ToList();
        if (keys.Count != keys.Distinct(StringComparer.Ordinal).Count())
        {
            throw new InvalidOperationException($"Das Modul {module.Id} deklariert eine Einstellung doppelt.");
        }

        foreach (var setting in builder.Settings.Where(s => s.ShowIf is not null))
        {
            if (!keys.Contains(setting.ShowIf!))
            {
                throw new InvalidOperationException($"Die Einstellung {setting.Key} hängt von '{setting.ShowIf}' ab, die es nicht gibt.");
            }
        }

        return new RegisteredModule(module, builder, module.GetType().Assembly, isCore, pluginId);
    }

    /// <summary>Takes the rights and events of a module into the registry; a duplicate key or schema is refused.</summary>
    private void Admit(RegisteredModule module)
    {
        if (_modules.Any(m => m.Id == module.Id))
        {
            throw new InvalidOperationException($"Es gibt schon ein Modul mit der Id {module.Id}.");
        }

        var schemas = _modules.SelectMany(m => m.Description.Databases).Select(d => d.Schema).ToHashSet(StringComparer.Ordinal);
        var clash = module.Description.Databases.FirstOrDefault(d => schemas.Contains(d.Schema));
        if (clash is not null)
        {
            throw new InvalidOperationException($"Das Schema {clash.Schema} gehört schon einem anderen Modul.");
        }

        var missing = module.Module.DependsOn.FirstOrDefault(d => _modules.All(m => m.Id != d));
        if (missing is not null)
        {
            throw new InvalidOperationException($"Das Modul {module.Id} braucht das Modul {missing}, das nicht installiert ist.");
        }

        // Everything is checked before anything is taken: a module that is refused leaves no right or event behind.
        var keys = module.Description.Permissions.Select(p => p.Key).ToList();
        var duplicate = keys.GroupBy(k => k).FirstOrDefault(g => g.Count() > 1)?.Key ?? keys.FirstOrDefault(_permissions.ContainsKey);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Das Recht {duplicate} ist doppelt deklariert.");
        }

        var types = module.Description.Events.Select(e => e.Type).ToList();
        var duplicateEvent = types.GroupBy(t => t).FirstOrDefault(g => g.Count() > 1)?.Key ?? types.FirstOrDefault(_events.ContainsKey);
        if (duplicateEvent is not null)
        {
            throw new InvalidOperationException($"Das Ereignis {duplicateEvent} ist doppelt deklariert.");
        }

        var pages = module.Description.RecordPages.Select(p => p.Type).ToList();
        var duplicatePage = pages.GroupBy(t => t).FirstOrDefault(g => g.Count() > 1)?.Key ?? pages.FirstOrDefault(t => RecordPage(t) is not null);
        if (duplicatePage is not null)
        {
            throw new InvalidOperationException($"Die Datensatzart {duplicatePage} ist doppelt deklariert.");
        }

        var lists = module.Description.Lookups.Select(l => l.Key).ToList();
        var duplicateList = lists.GroupBy(k => k).FirstOrDefault(g => g.Count() > 1)?.Key ?? lists.FirstOrDefault(k => Lookup(k) is not null);
        if (duplicateList is not null)
        {
            throw new InvalidOperationException($"Die Werteliste {duplicateList} ist doppelt deklariert.");
        }

        foreach (var permission in module.Description.Permissions)
        {
            _permissions[permission.Key] = permission;
        }

        foreach (var definition in module.Description.Events)
        {
            _events[definition.Type] = definition;
        }
    }

    /// <summary>Orders the modules so that every module comes after the ones it depends on (the core first); a cycle keeps the rest in their order.</summary>
    private static List<RegisteredModule> Order(List<RegisteredModule> modules)
    {
        var result = new List<RegisteredModule>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var rest = modules.OrderByDescending(m => m.IsCore).ThenBy(m => m.IsPlugin).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        while (rest.Count > 0)
        {
            var ready = rest.Where(m => m.Module.DependsOn.All(d => done.Contains(d) || modules.All(o => o.Id != d))).ToList();
            if (ready.Count == 0)
            {
                ready = [rest[0]];
            }

            foreach (var module in ready)
            {
                result.Add(module);
                done.Add(module.Id);
                rest.Remove(module);
            }
        }

        return result;
    }

    private static string SafeId(IMatBizModule module)
    {
        try
        {
            return module.Id;
        }
        catch (Exception)
        {
            return module.GetType().Name;
        }
    }
}

/// <summary>Marks every Razor page of a module's area (<c>Areas/{module}/Pages</c>) with its module, so that the platform switches it off per tenant.</summary>
public sealed class ModulePageConvention(ModuleRegistry registry) : IPageApplicationModelConvention
{
    public void Apply(PageApplicationModel model)
    {
        if (model.AreaName is { } area && registry.Find(area.ToLowerInvariant()) is { } module)
        {
            model.EndpointMetadata.Add(new ModuleEndpointMetadata(module.Id));
        }
    }
}

/// <summary>The names of the authorization policies of the platform.</summary>
public static class PlatformPolicies
{
    public const string Admin = "Admin";

    public const string SignedIn = "SignedIn";

    /// <summary>The REST API: a person (cookie) or an API key.</summary>
    public const string Api = "Api";
}
