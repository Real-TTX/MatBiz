using System.Text.Json.Serialization;

namespace MatBiz.Web.Configuration;

/// <summary>
/// The configuration of the installation (JSON, <c>{data}/config/app.json</c>): how it is deployed and what the administrator set up.
/// The sections <see cref="Database"/> and <see cref="Server"/> can be overridden by environment variables (<c>MATBIZ__Database__Host</c>);
/// the rest is edited on the administration pages. The settings of the modules are in <c>{data}/config/modules/{module}.json</c>.
/// </summary>
public sealed class AppConfig
{
    public DatabaseConfig Database { get; set; } = new();

    public ServerConfig Server { get; set; } = new();

    public SecurityConfig Security { get; set; } = new();

    public PluginConfig Plugins { get; set; } = new();

    public BackupConfig Backup { get; set; } = new();
}

public sealed class DatabaseConfig
{
    public string Host { get; set; } = "postgres";

    public int Port { get; set; } = 5432;

    public string Database { get; set; } = "matbiz";

    public string Username { get; set; } = "postgres";

    public string Password { get; set; } = "matbiz";
}

public sealed class ServerConfig
{
    /// <summary>The address people use, for the links that are handed on ("https://erp.example.de"). Empty: taken from the request.</summary>
    public string PublicUrl { get; set; } = "";

    /// <summary>"Europe/Berlin": the time zone of the installation, for dates and schedules.</summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>The cookie is always marked secure (behind a reverse proxy with TLS).</summary>
    public bool ForceSecureCookie { get; set; }
}

public sealed class SecurityConfig
{
    public int SessionDays { get; set; } = 14;

    /// <summary>Administrators have to set up an authenticator app before they can work.</summary>
    public bool RequireTotpForAdmins { get; set; }

    /// <summary>Everybody has to set up an authenticator app.</summary>
    public bool RequireTotpForAll { get; set; }

    /// <summary>Default life of a share link, in days.</summary>
    public int ShareLinkDays { get; set; } = 14;

    /// <summary>How long the audit log is kept, in days (0: for ever).</summary>
    public int AuditRetentionDays { get; set; } = 365;

    [JsonIgnore]
    public int MaxFailedLogins => 5;
}

public sealed class PluginConfig
{
    /// <summary>Plugins that run inside the application (assemblies) may be installed. Integration plugins (remote) are always allowed.</summary>
    public bool AllowAssemblyPlugins { get; set; } = true;
}

public sealed class BackupConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>The scratch folder of a backup; empty: {data}/tmp.</summary>
    public string TempDirectory { get; set; } = "";
}
