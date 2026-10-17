namespace MatBiz.Sdk.Contracts;

// ---------------------------------------------------------------------------------------------------------------------------------------------
// The services of the platform a module may use. They are registered by the host; a module asks for them in its constructors.
// ---------------------------------------------------------------------------------------------------------------------------------------------

/// <summary>Who acts, in which tenant, with which rights: the signed-in person of the request, an API key, or an explicit actor of background work.</summary>
public interface IPlatformContext
{
    long? UserId { get; }

    string? UserName { get; }

    /// <summary>The active tenant. Null outside a request and before a tenant was chosen.</summary>
    long? TenantId { get; }

    string? TenantName { get; }

    bool IsAuthenticated { get; }

    bool IsAdmin { get; }

    /// <summary>Whether the actor has a right (<c>crm.customers.write</c>). Administrators have all of them.</summary>
    bool Has(string permission);

    /// <summary>The id that ties the log lines, the audit entries and the error page of one request together.</summary>
    string CorrelationId { get; }

    string? IpAddress { get; }

    /// <summary>Acts as somebody else in a tenant until disposed (background services, event handlers, tests).</summary>
    IDisposable RunAs(long? userId, long? tenantId, string name, bool isAdmin = true);
}

/// <summary>The audit log of the platform: who did what, when, in which tenant. Changes of module data are written by <see cref="Data.ModuleDbContext"/> itself.</summary>
public interface IAuditLog
{
    Task WriteAsync(string action, string? entityType = null, long? entityId = null, string? summary = null, CancellationToken ct = default);
}

/// <summary>Names of users for display; a module keeps user ids, never copies of user data.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<long, string>> NamesAsync(IEnumerable<long> userIds, CancellationToken ct = default);

    /// <summary>The active people who may work in the active tenant (for a choice like "who looks after this customer"), by name.</summary>
    Task<IReadOnlyList<(long Id, string Name)>> MembersAsync(CancellationToken ct = default);
}

/// <summary>
/// The events the platform and its active modules publish (type, version, description): for modules that react to events of others they do not know
/// in advance, like the workflow rules of the module "tasks".
/// </summary>
public interface IEventCatalog
{
    IReadOnlyList<MatBiz.Sdk.Modules.EventDefinition> Events { get; }

    /// <summary>The name of a module for people ("Artikel & Produkte"), or its id when it is unknown.</summary>
    string ModuleName(string moduleId) => moduleId;
}

/// <summary>
/// The events that happened before a module was there, once more: for a read model that is built from the events of other modules. Only the types
/// the module subscribes to, only to its own handlers, only in the active tenant; the handlers must take an event twice without harm.
/// </summary>
public interface IEventReplay
{
    /// <summary>Delivers the stored events of <paramref name="eventTypes"/> again, oldest first; returns how many.</summary>
    Task<int> ReplayAsync(string moduleId, IReadOnlyCollection<string> eventTypes, CancellationToken ct = default);
}

/// <summary>The pages of the records of all modules (<see cref="MatBiz.Sdk.Modules.ModuleBuilder.RecordPage"/>) that are on in the active tenant.</summary>
public interface IRecordLinks
{
    MatBiz.Sdk.Modules.RecordPageDefinition? Find(string? type);

    /// <summary>The address of a record, or null when its kind is unknown or its module is off.</summary>
    string? Href(string? type, long? id) => id is { } value && Find(type) is { } page ? page.Href(value) : null;
}

/// <summary>Rights of somebody else than the actor (who may be told about something), in the active tenant.</summary>
public interface IPermissionDirectory
{
    /// <summary>Whether the user is active, works in the active tenant and has the right (administrators have all).</summary>
    Task<bool> HasAsync(long userId, string permission, CancellationToken ct = default);

    /// <summary>Whether the user may see what the events of a module are about: an administrator, or somebody with a reading right of it (<c>….read</c>).</summary>
    Task<bool> MaySeeEventsOfAsync(long userId, string moduleId, CancellationToken ct = default);
}

/// <summary>A count (or a dot) at a menu entry of the module, for the signed-in person: unread messages, tasks due today. Register it in <c>ConfigureServices</c>.</summary>
public interface IMenuBadge
{
    /// <summary>The menu entry it belongs to (its <c>Href</c>).</summary>
    string Href { get; }

    Task<MatBiz.Sdk.Ui.NavBadge?> GetAsync(CancellationToken ct);
}

/// <summary>The values of the settings a module declared (<see cref="SettingDefinition"/>): the tenant's value, else the global one, else the default.</summary>
public interface ISettings
{
    string? Get(string moduleId, string key);

    bool GetBool(string moduleId, string key) => bool.TryParse(Get(moduleId, key), out var value) && value;

    int GetInt(string moduleId, string key, int fallback = 0)
        => int.TryParse(Get(moduleId, key), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
}

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Settings
// ---------------------------------------------------------------------------------------------------------------------------------------------

public enum SettingType
{
    Text,
    Textarea,
    Number,
    Bool,
    Select,
    Url,
    Email,
    /// <summary>Kept encrypted, never sent back (the form shows "set" or "not set").</summary>
    Secret,
}

public enum SettingScope
{
    /// <summary>One value for the whole installation; only administrators change it.</summary>
    Global,
    /// <summary>A global default that each tenant can override.</summary>
    Tenant,
}

public sealed record SettingOption(string Value, string Label);

/// <summary>
/// A setting a module declares. The platform draws the form (labels, hints, dependent fields with <see cref="ShowIf"/>), checks the values on the server
/// (<see cref="Required"/>, <see cref="Min"/>, <see cref="Max"/>, <see cref="Pattern"/>, <see cref="Options"/>) and keeps them as JSON in
/// <c>/data/config/modules/{module}.json</c>; every change is written to the audit log.
/// </summary>
public sealed record SettingDefinition(string Key, string Label, SettingType Type)
{
    public string? Default { get; init; }

    public string? Hint { get; init; }

    public bool Required { get; init; }

    public IReadOnlyList<SettingOption> Options { get; init; } = [];

    /// <summary>The key of a bool or select setting this one depends on: it is shown (and required) only when that one has <see cref="ShowValue"/>.</summary>
    public string? ShowIf { get; init; }

    public string ShowValue { get; init; } = "true";

    /// <summary>A number: the smallest value; a text: the shortest length.</summary>
    public decimal? Min { get; init; }

    public decimal? Max { get; init; }

    /// <summary>A regular expression the value has to match.</summary>
    public string? Pattern { get; init; }

    public SettingScope Scope { get; init; } = SettingScope.Tenant;

    /// <summary>A heading the form groups the setting under.</summary>
    public string? Group { get; init; }

    /// <summary>Set by the platform: the module that declared it.</summary>
    public string ModuleId { get; init; } = string.Empty;
}

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Contributions of a module to the pages of the platform
// ---------------------------------------------------------------------------------------------------------------------------------------------

/// <summary>A tile of the dashboard. <see cref="GetAsync"/> runs in the request of the person who looks; return null to show nothing.</summary>
public interface IDashboardTile
{
    /// <summary>The right a person needs to see the tile; null: everybody who is signed in.</summary>
    string? Permission { get; }

    Task<DashboardTileValue?> GetAsync(CancellationToken ct);
}

/// <summary>What a tile shows. <see cref="Tone"/> <c>warn</c> or <c>error</c> colours the line below the number.</summary>
public sealed record DashboardTileValue(string Label, string Value, string? Note = null, string? Icon = null, string? Href = null, string? Tone = null, int Order = 100);

/// <summary>Answers the global search for one kind of thing (customers, articles ...).</summary>
public interface ISearchProvider
{
    string Title { get; }

    string? Permission { get; }

    Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct);
}

public sealed record SearchHit(string Title, string? Subtitle, string Href, string Icon);

/// <summary>
/// Makes one kind of record shareable by a link (the role "Anonym"): the platform keeps the link (token, expiry, optional password, revocation) and
/// calls <see cref="LoadAsync"/> when somebody opens it. The answer is drawn read-only by the platform; it must hold only what may be seen without an account.
/// </summary>
public interface IShareProvider
{
    /// <summary><c>crm.customer</c>: module id, a dot, the kind.</summary>
    string ResourceType { get; }

    string Label { get; }

    /// <summary>The right a person needs to create a link to such a record.</summary>
    string Permission { get; }

    /// <summary>Loads the record in the tenant of the link (the platform has switched to it). Null when it is gone.</summary>
    Task<SharedResource?> LoadAsync(long resourceId, CancellationToken ct);
}

public sealed record SharedResource(string Title, string? Subtitle, string Icon, IReadOnlyList<SharedSection> Sections);

/// <summary>A card of a shared page: key-value pairs, or a small table.</summary>
public sealed record SharedSection(string Title, IReadOnlyList<(string Key, string? Value)> Pairs)
{
    public IReadOnlyList<string> Columns { get; init; } = [];

    public IReadOnlyList<IReadOnlyList<string?>> Rows { get; init; } = [];
}
