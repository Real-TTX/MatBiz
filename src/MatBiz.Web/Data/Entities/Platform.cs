using MatBiz.Sdk.Data;
using MatBiz.Sdk.Security;

namespace MatBiz.Web.Data.Entities;

/// <summary>A module switched on or off for a tenant. Without a row the module is on (a new module is available everywhere at once).</summary>
public class ModuleState : AuditedEntity
{
    public long TenantId { get; set; }

    public string ModuleId { get; set; } = "";

    public bool IsEnabled { get; set; } = true;
}

/// <summary>A right given to or taken from a role, where it differs from the default the module declared.</summary>
public class RolePermission : AuditedEntity
{
    public PlatformRole Role { get; set; }

    public string Permission { get; set; } = "";

    public bool IsGranted { get; set; }
}

/// <summary>
/// A key for the REST API of one tenant with an explicit list of rights. Only the hash is kept; the key is shown once when it is made.
/// The first characters (<see cref="Prefix"/>) tell keys apart in the list.
/// </summary>
public class ApiKey : AuditedEntity, ITenantOwned
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public string Prefix { get; set; } = "";

    [NoAudit]
    public string KeyHash { get; set; } = "";

    public List<string> Permissions { get; set; } = [];

    public DateTime? ExpiresDate { get; set; }

    public DateTime? LastUsedDate { get; set; }

    public DateTime? RevokedDate { get; set; }

    /// <summary>The integration plugin this key belongs to (it is revoked with the plugin).</summary>
    public string? PluginId { get; set; }

    public bool IsActive(DateTime nowUtc) => RevokedDate is null && (ExpiresDate is null || ExpiresDate > nowUtc);
}

/// <summary>An address that gets the events of a tenant (all or some types), signed with a secret (HMAC-SHA256).</summary>
public class WebhookSubscription : AuditedEntity, ITenantOwned, ISoftDeletable
{
    public long TenantId { get; set; }

    public string Name { get; set; } = "";

    public string Url { get; set; } = "";

    /// <summary>Protected with the key ring of the application.</summary>
    [NoAudit]
    public string SecretProtected { get; set; } = "";

    /// <summary>The event types (<c>crm.customer.created</c>); empty: all.</summary>
    public List<string> EventTypes { get; set; } = [];

    public bool IsActive { get; set; } = true;

    public string? PluginId { get; set; }

    public DateTime? LastDeliveryDate { get; set; }

    public int? LastStatusCode { get; set; }

    public int FailedInRow { get; set; }

    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    public bool Wants(string eventType) => EventTypes.Count == 0 || EventTypes.Contains(eventType, StringComparer.Ordinal);
}

public enum DeliveryState
{
    Pending,
    Delivered,
    Failed,
}

/// <summary>One event for one webhook: tried until it is delivered or the attempts are used up.</summary>
public class WebhookDelivery : AuditedEntity, INotAudited
{
    public long SubscriptionId { get; set; }

    public WebhookSubscription? Subscription { get; set; }

    public long TenantId { get; set; }

    public Guid EventId { get; set; }

    public string EventType { get; set; } = "";

    public string Payload { get; set; } = "{}";

    public DeliveryState State { get; set; } = DeliveryState.Pending;

    public int Attempts { get; set; }

    public DateTime? NextAttemptDate { get; set; }

    public DateTime? DeliveredDate { get; set; }

    public int? LastStatusCode { get; set; }

    public string? LastError { get; set; }
}

/// <summary>
/// The role "Anonym": a link that shows one record read-only, for a limited time, optionally behind a password. The visitor has no account and
/// sees only what the module's share provider returns.
/// </summary>
public class ShareLink : AuditedEntity, ITenantOwned
{
    public long TenantId { get; set; }

    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary><c>crm.customer</c></summary>
    public string ResourceType { get; set; } = "";

    public long ResourceId { get; set; }

    public string Title { get; set; } = "";

    public string? Message { get; set; }

    public DateTime ExpiresDate { get; set; }

    [NoAudit]
    public string? PasswordHash { get; set; }

    public DateTime? RevokedDate { get; set; }

    public int ViewCount { get; set; }

    public DateTime? LastViewDate { get; set; }

    public bool IsActive(DateTime nowUtc) => RevokedDate is null && ExpiresDate > nowUtc;
}

/// <summary>The audit log: who did what to which record, in which tenant. Written by every module context and by the platform; never changed.</summary>
public class AuditLog : AuditedEntity, INotAudited
{
    public DateTime OccurredDate { get; set; }

    public long? TenantId { get; set; }

    public long? UserId { get; set; }

    public string? UserName { get; set; }

    /// <summary>The module (<c>crm</c>) or <c>platform</c>.</summary>
    public string Source { get; set; } = "";

    public string Action { get; set; } = "";

    public string? EntityType { get; set; }

    public long? EntityId { get; set; }

    public string? Summary { get; set; }

    /// <summary>The changed values as JSON (secrets and hashes are never in it).</summary>
    public string? Changes { get; set; }

    public string? IpAddress { get; set; }

    public string? CorrelationId { get; set; }
}

public enum PluginKind
{
    /// <summary>A .NET assembly built against MatBiz.Sdk, loaded into the application (pages, API, events, data).</summary>
    Assembly,
    /// <summary>A service of its own that MatBiz talks to over HTTP: webhooks to it, the REST API with its own key from it.</summary>
    Remote,
}

public enum PluginState
{
    Installed,
    Enabled,
    Disabled,
    Failed,
}

/// <summary>An installed plugin: its manifest, its state in the life cycle and the rights an administrator granted to it.</summary>
public class Plugin : AuditedEntity
{
    /// <summary>The id of the manifest (<c>acme-hello</c>); for an assembly plugin also its module id.</summary>
    public string PluginId { get; set; } = "";

    public string Name { get; set; } = "";

    public string Version { get; set; } = "";

    public PluginKind Kind { get; set; }

    public PluginState State { get; set; } = PluginState.Installed;

    public string? Author { get; set; }

    public string? Description { get; set; }

    /// <summary>The versions of the platform API the plugin works with (<c>&gt;=1.0 &lt;2.0</c>).</summary>
    public string PlatformRange { get; set; } = "";

    /// <summary>The SHA-256 of the installed package: checked again at every start.</summary>
    public string Sha256 { get; set; } = "";

    public List<string> RequestedPermissions { get; set; } = [];

    public List<string> GrantedPermissions { get; set; } = [];

    /// <summary>The version before the last update; its files are kept for a rollback.</summary>
    public string? PreviousVersion { get; set; }

    public string? LastError { get; set; }

    /// <summary>The manifest as it was uploaded.</summary>
    public string Manifest { get; set; } = "{}";

    /// <summary>A remote plugin: where its service is (its UI pages and its webhook address are below it).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>The tenant a remote plugin was connected to (its key and webhook live there).</summary>
    public long? TenantId { get; set; }

    public DateTime InstalledDate { get; set; }

    public DateTime? EnabledDate { get; set; }

    /// <summary>The change takes effect after a restart of the application (an assembly plugin was enabled, updated or switched off).</summary>
    public bool NeedsRestart { get; set; }
}

/// <summary>A value of a value list (<see cref="MatBiz.Sdk.Contracts.ILookups"/>) in a tenant: the key is stored in records, the label shown.</summary>
public class LookupEntry : TenantEntity
{
    public string ListKey { get; set; } = "";

    public string Key { get; set; } = "";

    public string Label { get; set; } = "";

    public int SortOrder { get; set; }

    public bool Active { get; set; } = true;

    public string? Color { get; set; }
}

/// <summary>A custom field of a kind of record in a tenant (<see cref="MatBiz.Sdk.Contracts.ICustomFields"/>).</summary>
public class CustomField : TenantEntity
{
    public string RecordType { get; set; } = "";

    public string Key { get; set; } = "";

    public string Label { get; set; } = "";

    public MatBiz.Sdk.Contracts.CustomFieldType Type { get; set; }

    public string? Section { get; set; }

    public int SortOrder { get; set; }

    public bool Required { get; set; }

    public string? LookupKey { get; set; }

    public string? ReferenceType { get; set; }

    public string? Hint { get; set; }

    public bool Active { get; set; } = true;
}
