using System.Text.RegularExpressions;
using MatBiz.Core.Versioning;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sdk.Modules;

/// <summary>The version of the contract between the platform and its modules and plugins (semantic versioning). A plugin names the range it needs.</summary>
public static class PlatformInfo
{
    public const string ApiVersionText = "1.0.0";

    public static SemVersion ApiVersion { get; } = SemVersion.Parse(ApiVersionText);
}

/// <summary>
/// A module of MatBiz: a functional area with its own data (a schema of its own), its own pages (the Razor Pages area of its id, <c>/{id}/...</c>)
/// and its own API (<c>/api/v1/{id}/...</c>). The platform finds it, asks it to describe itself, registers what it describes and migrates its database.
/// A module knows the SDK and nothing else: not the host, not another module. What it needs from another module comes through events or contracts.
/// </summary>
public interface IMatBizModule
{
    /// <summary>Lower case letters, digits and dashes (<c>crm</c>). It is the area of the pages, the segment of the API and the prefix of rights and events.</summary>
    string Id { get; }

    string Name { get; }

    string Description { get; }

    /// <summary>The version of the module itself (semantic versioning).</summary>
    string Version { get; }

    /// <summary>An icon of the MatUi sprite.</summary>
    string Icon { get; }

    /// <summary>The ids of the modules this one needs; it is started after them and cannot be switched on without them.</summary>
    IReadOnlyList<string> DependsOn { get; }

    /// <summary>What the module brings: rights, events, settings, menu, database, tiles, search, shares, event handlers.</summary>
    void Describe(ModuleBuilder module);

    /// <summary>The services of the module (scoped services, options). The database of <see cref="ModuleBuilder.Database{TContext}"/> is registered by the platform.</summary>
    void ConfigureServices(IServiceCollection services, ModuleContext context);

    /// <summary>The REST endpoints of the module; <paramref name="api"/> is already the group <c>/api/v1/{id}</c>.</summary>
    void MapApi(IEndpointRouteBuilder api);
}

/// <summary>The base class with empty defaults: a module overrides what it brings.</summary>
public abstract class MatBizModule : IMatBizModule
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    public virtual string Description => string.Empty;

    public virtual string Version => "1.0.0";

    public virtual string Icon => "layers";

    public virtual IReadOnlyList<string> DependsOn => [];

    public virtual void Describe(ModuleBuilder module)
    {
    }

    public virtual void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
    }

    public virtual void MapApi(IEndpointRouteBuilder api)
    {
    }
}

/// <summary>What the platform tells a module when it registers its services.</summary>
public sealed record ModuleContext(string ModuleId, string ConnectionString, string DataDirectory, IConfiguration Configuration);

/// <summary>A right that a module declares (<c>crm.customers.write</c>). Administrators have every right; <see cref="DefaultRoles"/> says who else has it by default.</summary>
public sealed record PermissionDefinition(string Key, string Label, string? Description, IReadOnlyList<PlatformRole> DefaultRoles, string ModuleId);

/// <summary>An event a module publishes. The payload is JSON; <see cref="PayloadType"/> documents its shape (the event catalogue and its contract test).</summary>
public sealed record EventDefinition(string Type, int Version, string Description, Type PayloadType, string ModuleId);

/// <summary>An entry of the main menu. <see cref="Permission"/> hides it from people without that right.</summary>
public sealed record MenuEntry(string Title, string Href, string Icon, string? Permission = null, IReadOnlyList<MenuEntry>? Children = null);

/// <summary>A group of the main menu, contributed by a module. <see cref="Order"/> sorts the groups of all modules.</summary>
public sealed record MenuGroupDefinition(string Title, IReadOnlyList<MenuEntry> Entries, int Order, string ModuleId);

/// <summary>A database of a module: its context type and its schema.</summary>
public sealed record DatabaseDefinition(Type ContextType, string Schema);

/// <summary>
/// The page of one kind of record of a module (<c>crm.customer</c> → <c>/crm/Customers/Details?id={id}</c>): other modules link to a record by its type and
/// id without knowing the module (tasks about a customer, a notification about a new article).
/// </summary>
public sealed record RecordPageDefinition(string Type, string Label, string Icon, string HrefTemplate, string ModuleId)
{
    public string Href(long id) => HrefTemplate.Replace("{id}", id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>An event handler of a module and the event types it receives (<c>*</c> for every type).</summary>
public sealed record EventSubscription(Type HandlerType, string EventType, string ModuleId);

/// <summary>
/// The description of a module, filled in <see cref="IMatBizModule.Describe"/>. The platform checks it (ids, prefixes, duplicates) before anything is
/// registered: a module that describes itself wrongly does not start, and the error says why.
/// </summary>
public sealed partial class ModuleBuilder(IMatBizModule module)
{
    private readonly List<PermissionDefinition> _permissions = [];
    private readonly List<EventDefinition> _events = [];
    private readonly List<SettingDefinition> _settings = [];
    private readonly List<MenuGroupDefinition> _menu = [];
    private readonly List<DatabaseDefinition> _databases = [];
    private readonly List<Type> _tiles = [];
    private readonly List<Type> _search = [];
    private readonly List<Type> _shares = [];
    private readonly List<EventSubscription> _subscriptions = [];
    private readonly List<RecordPageDefinition> _recordPages = [];
    private readonly List<LookupDefinition> _lookups = [];
    private readonly List<FieldTargetDefinition> _fieldTargets = [];

    public string ModuleId => module.Id;

    public IReadOnlyList<PermissionDefinition> Permissions => _permissions;

    public IReadOnlyList<EventDefinition> Events => _events;

    public IReadOnlyList<SettingDefinition> Settings => _settings;

    public IReadOnlyList<MenuGroupDefinition> MenuGroups => _menu;

    public IReadOnlyList<DatabaseDefinition> Databases => _databases;

    public IReadOnlyList<Type> DashboardTiles => _tiles;

    public IReadOnlyList<Type> SearchProviders => _search;

    public IReadOnlyList<Type> ShareProviders => _shares;

    public IReadOnlyList<EventSubscription> Subscriptions => _subscriptions;

    public IReadOnlyList<RecordPageDefinition> RecordPages => _recordPages;

    public IReadOnlyList<LookupDefinition> Lookups => _lookups;

    public IReadOnlyList<FieldTargetDefinition> FieldTargets => _fieldTargets;

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    public static partial Regex IdPattern();

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z][a-z0-9-]*)+$")]
    private static partial Regex DottedPattern();

    public ModuleBuilder Permission(string key, string label, string? description = null, params PlatformRole[] defaultRoles)
    {
        RequirePrefix(key, "Das Recht");
        _permissions.Add(new PermissionDefinition(key, label, description, defaultRoles, module.Id));
        return this;
    }

    public ModuleBuilder Event<TPayload>(string type, int version, string description)
    {
        RequirePrefix(type, "Das Ereignis");
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "Die Version eines Ereignisses beginnt bei 1.");
        }

        _events.Add(new EventDefinition(type, version, description, typeof(TPayload), module.Id));
        return this;
    }

    public ModuleBuilder Setting(SettingDefinition setting)
    {
        _settings.Add(setting with { ModuleId = module.Id });
        return this;
    }

    public ModuleBuilder Menu(string title, int order, params MenuEntry[] entries)
    {
        _menu.Add(new MenuGroupDefinition(title, entries, order, module.Id));
        return this;
    }

    /// <summary>The database of the module: the platform registers the context (Npgsql, migrations history in <paramref name="schema"/>) and migrates it at start.</summary>
    public ModuleBuilder Database<TContext>(string schema) where TContext : ModuleDbContext
    {
        _databases.Add(new DatabaseDefinition(typeof(TContext), schema));
        return this;
    }

    public ModuleBuilder DashboardTile<T>() where T : class, IDashboardTile
    {
        _tiles.Add(typeof(T));
        return this;
    }

    public ModuleBuilder Search<T>() where T : class, ISearchProvider
    {
        _search.Add(typeof(T));
        return this;
    }

    public ModuleBuilder Share<T>() where T : class, IShareProvider
    {
        _shares.Add(typeof(T));
        return this;
    }

    /// <summary>The page of one kind of record of this module; <paramref name="hrefTemplate"/> has <c>{id}</c> where the id of the record goes.</summary>
    public ModuleBuilder RecordPage(string type, string label, string icon, string hrefTemplate)
    {
        RequirePrefix(type, "Die Datensatzart");
        if (!hrefTemplate.StartsWith('/') || !hrefTemplate.Contains("{id}", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Die Seite von {type} muss mit / beginnen und {{id}} enthalten.", nameof(hrefTemplate));
        }

        _recordPages.Add(new RecordPageDefinition(type, label, icon, hrefTemplate, module.Id));
        return this;
    }

    /// <summary>A value list of this module (<c>crm.industry</c>) and the values a tenant starts with; the administration extends it.</summary>
    public ModuleBuilder Lookup(string key, string label, params (string Key, string Label)[] defaults)
    {
        RequirePrefix(key, "Die Werteliste");
        _lookups.Add(new LookupDefinition(key, label, [.. defaults.Select(d => new LookupSeed(d.Key, d.Label))], module.Id));
        return this;
    }

    /// <summary>A kind of record of this module that carries custom fields; the module stores their values (see <see cref="ICustomFields"/>).</summary>
    public ModuleBuilder CustomFields(string type, string label)
    {
        RequirePrefix(type, "Die Datensatzart");
        _fieldTargets.Add(new FieldTargetDefinition(type, label, module.Id));
        return this;
    }

    /// <summary>Receives events of any module (or of the platform) after they were stored; <paramref name="eventType"/> <c>*</c> receives all.</summary>
    public ModuleBuilder On<THandler>(string eventType) where THandler : class, IEventHandler
    {
        _subscriptions.Add(new EventSubscription(typeof(THandler), eventType, module.Id));
        return this;
    }

    private void RequirePrefix(string key, string what)
    {
        if (!DottedPattern().IsMatch(key) || !key.StartsWith(module.Id + ".", StringComparison.Ordinal))
        {
            throw new ArgumentException($"{what} '{key}' muss mit '{module.Id}.' beginnen und aus Kleinbuchstaben bestehen (z. B. {module.Id}.kunden.lesen).");
        }
    }
}
