using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Core.Versioning;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>A page of a remote plugin: shown in a sandboxed frame below the menu group "Erweiterungen".</summary>
public sealed record PluginUiPage(string Title, string Path, string Icon = "puzzle");

/// <summary>
/// The manifest of a plugin (<c>plugin.json</c> at the root of the package). An assembly plugin brings its DLLs next to it; a remote plugin is
/// only the manifest (a package or the plain JSON file).
/// </summary>
public sealed class PluginManifest
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        WriteIndented = true,
    };

    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string Version { get; set; } = "";

    public PluginKind Kind { get; set; } = PluginKind.Assembly;

    public string? Author { get; set; }

    public string? Description { get; set; }

    /// <summary>The versions of the platform API the plugin works with: <c>"&gt;=1.0 &lt;2.0"</c> or <c>"^1.0"</c>.</summary>
    public string Platform { get; set; } = "";

    /// <summary>Assembly: the DLL with the module (<c>Acme.Hello.dll</c>).</summary>
    public string? EntryAssembly { get; set; }

    /// <summary>The rights the plugin needs. An administrator grants them when switching it on; a remote plugin's API key has exactly these.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>Remote: the events sent to its webhook. Empty: none.</summary>
    public List<string> Events { get; set; } = [];

    /// <summary>Remote: where the service is (<c>https://hello.example.com</c>).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Remote: the path of the webhook below <see cref="BaseUrl"/>.</summary>
    public string WebhookPath { get; set; } = "/webhook";

    /// <summary>Remote: pages of its own, shown in a sandboxed frame.</summary>
    public List<PluginUiPage> Ui { get; set; } = [];

    public static PluginManifest Parse(string json)
        => JsonSerializer.Deserialize<PluginManifest>(json, Json) ?? throw new InvalidDataException("Das Manifest ist leer.");

    /// <summary>The checks of the manifest itself; what needs the registry (rights, events) is checked by <see cref="PluginService"/>.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!ModuleBuilder.IdPattern().IsMatch(Id))
        {
            errors.Add($"Die Id '{Id}' ist ungültig (Kleinbuchstaben, Ziffern, Bindestriche).");
        }
        else if (ModuleRegistry.ReservedIds.Contains(Id))
        {
            errors.Add($"Die Id '{Id}' ist für die Plattform reserviert.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Der Name fehlt.");
        }

        if (!SemVersion.TryParse(Version, out _))
        {
            errors.Add($"Die Version '{Version}' ist keine semantische Version (1.2.3).");
        }

        if (!VersionRange.TryParse(Platform, out var range))
        {
            errors.Add($"Der Plattform-Bereich '{Platform}' ist ungültig (z. B. \">=1.0 <2.0\").");
        }
        else if (!range.Contains(PlatformInfo.ApiVersion))
        {
            errors.Add($"Das Plugin braucht die Plattform {Platform}; diese Installation hat die Plattform-API {PlatformInfo.ApiVersionText}.");
        }

        if (Kind == PluginKind.Assembly && (string.IsNullOrWhiteSpace(EntryAssembly) || !EntryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || EntryAssembly.Contains('/', StringComparison.Ordinal) || EntryAssembly.Contains('\\', StringComparison.Ordinal)))
        {
            errors.Add("Ein Assembly-Plugin nennt seine DLL in entryAssembly (ohne Pfad).");
        }

        if (Kind == PluginKind.Remote)
        {
            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            {
                errors.Add("Ein Integrations-Plugin nennt seine Adresse in baseUrl (https://…).");
            }

            if (!WebhookPath.StartsWith('/'))
            {
                errors.Add("webhookPath muss mit / beginnen.");
            }

            errors.AddRange(Ui.Where(p => !p.Path.StartsWith('/')).Select(p => $"Die Seite '{p.Title}' braucht einen Pfad, der mit / beginnt."));
        }

        return errors;
    }
}

/// <summary>
/// The static check of an assembly plugin before it is installed (the "sandbox" of in-process code that .NET can offer): every DLL must be a managed
/// assembly; it may reference only the framework, the SDK of MatBiz and its own DLLs (never the host or another module); and it must not use what
/// would leave the platform's control: starting processes, native code (P/Invoke), emitting code, loading assemblies, ending the process.
/// The check reads the metadata only; nothing of the plugin runs.
/// </summary>
public static class PluginInspector
{
    private static readonly string[] AllowedReferencePrefixes =
        ["System", "Microsoft.", "netstandard", "mscorlib", "MatBiz.Sdk", "MatBiz.Core", "Npgsql"];

    private static readonly string[] ForbiddenReferences = ["MatBiz.Web"];

    private static readonly (string Namespace, string Name)[] ForbiddenTypes =
    [
        ("System.Diagnostics", "Process"),
        ("System.Diagnostics", "ProcessStartInfo"),
        ("System.Runtime.Loader", "AssemblyLoadContext"),
        ("System.Runtime.InteropServices", "DllImportAttribute"),
        ("System.Runtime.InteropServices", "NativeLibrary"),
        ("System.Runtime.InteropServices", "Marshal"),
    ];

    private static readonly string[] ForbiddenNamespaces = ["System.Reflection.Emit"];

    private static readonly (string Type, string Member)[] ForbiddenMembers = [("Environment", "Exit"), ("Environment", "FailFast"), ("Assembly", "LoadFrom"), ("Assembly", "LoadFile"), ("Assembly", "Load")];

    public static List<string> Inspect(IReadOnlyDictionary<string, byte[]> dlls)
    {
        var problems = new List<string>();
        var own = dlls.Keys.Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in dlls)
        {
            try
            {
                using var pe = new PEReader(new MemoryStream(bytes));
                if (!pe.HasMetadata)
                {
                    problems.Add($"{name}: keine .NET-Assembly (native DLLs sind nicht erlaubt).");
                    continue;
                }

                var md = pe.GetMetadataReader();
                foreach (var handle in md.AssemblyReferences)
                {
                    var reference = md.GetString(md.GetAssemblyReference(handle).Name);
                    if (own.Contains(reference))
                    {
                        continue;
                    }

                    if (ForbiddenReferences.Any(f => reference.Equals(f, StringComparison.OrdinalIgnoreCase)) || reference.StartsWith("MatBiz.Modules.", StringComparison.OrdinalIgnoreCase))
                    {
                        problems.Add($"{name}: verweist auf {reference}. Ein Plugin darf nur das SDK (MatBiz.Sdk) kennen, nicht den Host oder andere Module.");
                    }
                    else if (!AllowedReferencePrefixes.Any(p => reference.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    {
                        problems.Add($"{name}: verweist auf {reference}, das nicht im Paket liegt und nicht zum Framework gehört.");
                    }
                }

                foreach (var handle in md.TypeReferences)
                {
                    var type = md.GetTypeReference(handle);
                    var ns = md.GetString(type.Namespace);
                    var typeName = md.GetString(type.Name);
                    if (ForbiddenTypes.Any(f => f.Namespace == ns && f.Name == typeName) || ForbiddenNamespaces.Any(f => ns.StartsWith(f, StringComparison.Ordinal)))
                    {
                        problems.Add($"{name}: benutzt {ns}.{typeName}, das in Plugins nicht erlaubt ist.");
                    }
                }

                foreach (var handle in md.MemberReferences)
                {
                    var member = md.GetMemberReference(handle);
                    if (member.Parent.Kind != HandleKind.TypeReference)
                    {
                        continue;
                    }

                    var parent = md.GetString(md.GetTypeReference((TypeReferenceHandle)member.Parent).Name);
                    var memberName = md.GetString(member.Name);
                    if (ForbiddenMembers.Any(f => f.Type == parent && f.Member == memberName))
                    {
                        problems.Add($"{name}: ruft {parent}.{memberName} auf, das in Plugins nicht erlaubt ist.");
                    }
                }

                foreach (var handle in md.MethodDefinitions)
                {
                    if ((md.GetMethodDefinition(handle).Attributes & MethodAttributes.PinvokeImpl) != 0)
                    {
                        problems.Add($"{name}: enthält native Aufrufe (P/Invoke), die in Plugins nicht erlaubt sind.");
                        break;
                    }
                }
            }
            catch (BadImageFormatException)
            {
                problems.Add($"{name}: keine gültige .NET-Assembly.");
            }
        }

        return [.. problems.Distinct()];
    }
}

/// <summary>Where the plugins live: <c>{data}/plugins/{id}/{version}/</c> with the files, and <c>{data}/plugins/enabled.json</c> with what is loaded at start.</summary>
public sealed class PluginPaths(string dataDirectory)
{
    public string Root { get; } = Path.Combine(dataDirectory, "plugins");

    public string Folder(string id, string version) => Path.Combine(Root, id, version);

    public string EnabledFile => Path.Combine(Root, "enabled.json");
}

/// <summary>An assembly plugin that is to be loaded at start: written whenever the life cycle changes, read before the database is there.</summary>
public sealed record EnabledPlugin(string Id, string Version, string EntryAssembly, string Sha256);

/// <summary>What happened to an enabled plugin at start.</summary>
public sealed record PluginLoadResult(string Id, string Version, Assembly? Assembly, IReadOnlyList<IMatBizModule> Modules, string? Error);

/// <summary>
/// Loads the enabled assembly plugins at start, each into a load context of its own: the framework, the SDK and the database driver come from the
/// application (shared types), everything else from the plugin's folder. The files are checked against the hash of the installation first; a plugin
/// that does not load is reported and left out, the application starts anyway.
/// </summary>
public static class PluginLoader
{
    private sealed class PluginLoadContext(string folder, string name) : AssemblyLoadContext("plugin:" + name)
    {
        private static readonly string[] Shared = ["System", "Microsoft.", "netstandard", "mscorlib", "MatBiz.", "Npgsql"];

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simple = assemblyName.Name ?? string.Empty;
            if (Shared.Any(s => simple.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            var path = Path.Combine(folder, simple + ".dll");
            return File.Exists(path) ? LoadFromBytes(path) : null;
        }

        /// <summary>Loads from a copy in memory: the file is not locked, so an update or an uninstall can replace or delete the folder (also on Windows).</summary>
        public Assembly LoadFromBytes(string path)
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            return LoadFromStream(stream);
        }
    }

    public static List<EnabledPlugin> ReadEnabled(PluginPaths paths)
    {
        if (!File.Exists(paths.EnabledFile))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<EnabledPlugin>>(File.ReadAllText(paths.EnabledFile), PluginManifest.Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static IReadOnlyList<PluginLoadResult> LoadEnabled(PluginPaths paths, bool allowed, ILogger logger)
    {
        var results = new List<PluginLoadResult>();
        foreach (var plugin in ReadEnabled(paths))
        {
            if (!allowed)
            {
                results.Add(new PluginLoadResult(plugin.Id, plugin.Version, null, [], "Assembly-Plugins sind in dieser Installation abgeschaltet."));
                continue;
            }

            try
            {
                var folder = paths.Folder(plugin.Id, plugin.Version);
                var hash = PluginService.HashFolder(folder);
                if (!string.Equals(hash, plugin.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Die Dateien des Plugins wurden nach der Installation verändert (Hash stimmt nicht).");
                }

                var context = new PluginLoadContext(folder, plugin.Id);
                var assembly = context.LoadFromBytes(Path.Combine(folder, plugin.EntryAssembly));
                var modules = ModuleRegistry.Instantiate(assembly).ToList();
                if (modules.Count != 1 || modules[0].Id != plugin.Id)
                {
                    throw new InvalidOperationException($"Das Plugin muss genau ein Modul mit der Id {plugin.Id} enthalten (gefunden: {string.Join(", ", modules.Select(m => m.Id))}).");
                }

                results.Add(new PluginLoadResult(plugin.Id, plugin.Version, assembly, modules, null));
                logger.LogInformation("Plugin {Plugin} {Version} loaded", plugin.Id, plugin.Version);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Plugin {Plugin} {Version} could not be loaded", plugin.Id, plugin.Version);
                results.Add(new PluginLoadResult(plugin.Id, plugin.Version, null, [], ex.Message));
            }
        }

        return results;
    }
}

/// <summary>The answer of an installation: the plugin, or what is wrong with the package.</summary>
public sealed record PluginInstallResult(Plugin? Plugin, IReadOnlyList<string> Errors, bool IsUpdate);

/// <summary>What an administrator gets once when a remote plugin is switched on: its API key and the secret of its webhook.</summary>
public sealed record PluginSecrets(string ApiKey, string WebhookSecret);

/// <summary>
/// The life cycle of plugins: install (check, store), enable (grant rights; an assembly plugin is loaded at the next start, a remote plugin gets its
/// API key and webhook at once), update (a higher version; the old files stay for a rollback), disable and uninstall. Every step is in the audit log
/// and published as <c>platform.plugin.changed</c>.
/// </summary>
public sealed class PluginService(
    PlatformDbContext db,
    ModuleRegistry registry,
    PluginPaths paths,
    ConfigStore config,
    ApiKeyService apiKeys,
    SecretProtector secrets,
    IAuditLog audit,
    TimeProvider clock,
    PluginStartup startup)
{
    public const long MaxPackageBytes = 50L * 1024 * 1024;

    public Task<List<Plugin>> ListAsync(CancellationToken ct = default) => db.Plugin.OrderBy(p => p.Name).ToListAsync(ct);

    public Task<Plugin?> FindAsync(string pluginId, CancellationToken ct = default) => db.Plugin.FirstOrDefaultAsync(p => p.PluginId == pluginId, ct);

    /// <summary>Whether the plugin runs in this process now (it was loaded at start).</summary>
    public bool IsLoaded(string pluginId) => registry.Modules.Any(m => m.PluginId == pluginId);

    public string? LoadError(string pluginId) => startup.Results.FirstOrDefault(r => r.Id == pluginId)?.Error
        ?? registry.Failures.FirstOrDefault(f => f.PluginId == pluginId)?.Message;

    public async Task<PluginInstallResult> InstallAsync(Stream upload, string fileName, CancellationToken ct = default)
    {
        byte[] package;
        using (var buffer = new MemoryStream())
        {
            await upload.CopyToAsync(buffer, ct);
            package = buffer.ToArray();
        }

        if (package.LongLength > MaxPackageBytes)
        {
            return Fail("Das Paket ist größer als 50 MB.");
        }

        Dictionary<string, byte[]> files;
        try
        {
            files = fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { ["plugin.json"] = package }
                : ReadZip(package);
        }
        catch (InvalidDataException ex)
        {
            return Fail("Das Paket ist kein gültiges ZIP-Archiv: " + ex.Message);
        }

        if (!files.TryGetValue("plugin.json", out var manifestBytes))
        {
            return Fail("Im Paket fehlt plugin.json (im Wurzelverzeichnis).");
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifest.Parse(Text(manifestBytes));
        }
        catch (JsonException ex)
        {
            return Fail("plugin.json ist kein gültiges JSON: " + ex.Message);
        }

        var errors = manifest.Validate();
        errors.AddRange(CheckAgainstRegistry(manifest));

        var existing = await FindAsync(manifest.Id, ct);
        if (existing is not null)
        {
            if (existing.Kind != manifest.Kind)
            {
                errors.Add("Ein Update darf die Art des Plugins nicht ändern.");
            }
            else if (SemVersion.TryParse(manifest.Version, out var next) && SemVersion.TryParse(existing.Version, out var current) && next <= current)
            {
                errors.Add($"Installiert ist {existing.Version}; ein Update braucht eine höhere Version (hochgeladen: {manifest.Version}).");
            }
        }

        if (manifest.Kind == PluginKind.Assembly)
        {
            if (!config.Current.Plugins.AllowAssemblyPlugins)
            {
                errors.Add("Assembly-Plugins sind in dieser Installation abgeschaltet (Einstellungen > Sicherheit). Integrations-Plugins sind möglich.");
            }

            var dlls = files.Where(f => f.Key.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToDictionary(f => Path.GetFileName(f.Key), f => f.Value, StringComparer.OrdinalIgnoreCase);
            if (manifest.EntryAssembly is not null && !dlls.ContainsKey(manifest.EntryAssembly))
            {
                errors.Add($"Die DLL {manifest.EntryAssembly} fehlt im Paket.");
            }

            // The SDK and the framework come from the application; copies of them in the package would be ignored, so they are not stored.
            foreach (var shared in dlls.Keys.Where(k => k.StartsWith("MatBiz.Sdk", StringComparison.OrdinalIgnoreCase) || k.StartsWith("MatBiz.Core", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                dlls.Remove(shared);
                files.Remove(shared);
            }

            errors.AddRange(PluginInspector.Inspect(dlls));
        }

        if (errors.Count > 0)
        {
            return new PluginInstallResult(null, errors, existing is not null);
        }

        // Store the files: a folder per version; an existing folder of the same version is replaced (a failed earlier attempt).
        var folder = paths.Folder(manifest.Id, manifest.Version);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        foreach (var (name, bytes) in files)
        {
            var target = Path.GetFullPath(Path.Combine(folder, name));
            if (!target.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, bytes, ct);
        }

        var hash = HashFolder(folder);
        var now = clock.GetUtcNow().UtcDateTime;
        var plugin = existing ?? new Plugin { PluginId = manifest.Id, InstalledDate = now, Kind = manifest.Kind };
        var isUpdate = existing is not null;
        if (isUpdate)
        {
            plugin.PreviousVersion = plugin.Version;
        }

        plugin.Name = manifest.Name;
        plugin.Version = manifest.Version;
        plugin.Author = manifest.Author;
        plugin.Description = manifest.Description;
        plugin.PlatformRange = manifest.Platform;
        plugin.Sha256 = hash;
        plugin.RequestedPermissions = [.. manifest.Permissions.Distinct(StringComparer.Ordinal)];
        plugin.Manifest = Text(manifestBytes);
        plugin.BaseUrl = manifest.BaseUrl?.TrimEnd('/');
        plugin.LastError = null;

        // Rights that the new version asks for and that were not granted: the plugin has to be confirmed again.
        var newRights = plugin.RequestedPermissions.Except(plugin.GrantedPermissions, StringComparer.Ordinal).Any();
        if (isUpdate && plugin.State == PluginState.Enabled && newRights)
        {
            plugin.State = PluginState.Disabled;
            plugin.LastError = "Die neue Version braucht weitere Rechte: bitte prüfen und wieder aktivieren.";
            await DisconnectRemoteAsync(plugin, ct);
        }

        if (existing is null)
        {
            db.Plugin.Add(plugin);
        }

        if (plugin.Kind == PluginKind.Assembly && plugin.State == PluginState.Enabled)
        {
            plugin.NeedsRestart = true;
        }

        if (plugin.Kind == PluginKind.Remote && plugin.State == PluginState.Enabled)
        {
            await SyncRemoteAsync(plugin, manifest, ct);
        }

        await db.SaveChangesAsync(ct);
        await WriteEnabledAsync(ct);
        await ChangedAsync(plugin, isUpdate ? "updated" : "installed", ct);
        return new PluginInstallResult(plugin, [], isUpdate);

        PluginInstallResult Fail(string message) => new(null, [message], false);
    }

    /// <summary>Switches a plugin on with the rights an administrator confirmed (all the plugin asks for). Returns the secrets of a remote plugin, once.</summary>
    public async Task<(string? Error, PluginSecrets? Secrets)> EnableAsync(string pluginId, IReadOnlyCollection<string> confirmed, long? tenantId, CancellationToken ct = default)
    {
        var plugin = await FindAsync(pluginId, ct);
        if (plugin is null)
        {
            return ("Dieses Plugin ist nicht installiert.", null);
        }

        var missing = plugin.RequestedPermissions.Except(confirmed, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            return ($"Bitte bestätige alle Rechte, die das Plugin braucht (fehlt: {string.Join(", ", missing)}).", null);
        }

        var manifest = PluginManifest.Parse(plugin.Manifest);
        var problems = CheckAgainstRegistry(manifest);
        if (problems.Count > 0)
        {
            return (string.Join(" ", problems), null);
        }

        plugin.GrantedPermissions = [.. plugin.RequestedPermissions];
        plugin.State = PluginState.Enabled;
        plugin.EnabledDate = clock.GetUtcNow().UtcDateTime;
        plugin.LastError = null;

        PluginSecrets? result = null;
        if (plugin.Kind == PluginKind.Assembly)
        {
            plugin.NeedsRestart = !IsLoaded(plugin.PluginId);
        }
        else
        {
            if (tenantId is null)
            {
                return ("Ein Integrations-Plugin wird mit einem Mandanten verbunden: bitte zuerst einen Mandanten wählen.", null);
            }

            plugin.TenantId = tenantId;
            result = await ConnectRemoteAsync(plugin, manifest, ct);
        }

        await db.SaveChangesAsync(ct);
        await WriteEnabledAsync(ct);
        await ChangedAsync(plugin, "enabled", ct);
        return (null, result);
    }

    public async Task<string?> DisableAsync(string pluginId, CancellationToken ct = default)
    {
        var plugin = await FindAsync(pluginId, ct);
        if (plugin is null)
        {
            return "Dieses Plugin ist nicht installiert.";
        }

        plugin.State = PluginState.Disabled;
        if (plugin.Kind == PluginKind.Assembly)
        {
            plugin.NeedsRestart = IsLoaded(plugin.PluginId);
        }
        else
        {
            await DisconnectRemoteAsync(plugin, ct);
        }

        await db.SaveChangesAsync(ct);
        await WriteEnabledAsync(ct);
        await ChangedAsync(plugin, "disabled", ct);
        return null;
    }

    /// <summary>Goes back to the version before the last update (its files are still there). The plugin stays in its state.</summary>
    public async Task<string?> RollbackAsync(string pluginId, CancellationToken ct = default)
    {
        var plugin = await FindAsync(pluginId, ct);
        if (plugin?.PreviousVersion is not { } previous)
        {
            return "Es gibt keine frühere Version.";
        }

        var folder = paths.Folder(plugin.PluginId, previous);
        var manifestPath = Path.Combine(folder, "plugin.json");
        if (!File.Exists(manifestPath))
        {
            return "Die Dateien der früheren Version sind nicht mehr da.";
        }

        var manifestText = await File.ReadAllTextAsync(manifestPath, ct);
        var manifest = PluginManifest.Parse(manifestText);
        plugin.PreviousVersion = plugin.Version;
        plugin.Version = previous;
        plugin.Manifest = manifestText;
        plugin.Sha256 = HashFolder(folder);
        plugin.RequestedPermissions = [.. manifest.Permissions];
        plugin.NeedsRestart = plugin.Kind == PluginKind.Assembly && plugin.State == PluginState.Enabled;
        if (plugin.Kind == PluginKind.Remote && plugin.State == PluginState.Enabled)
        {
            await SyncRemoteAsync(plugin, manifest, ct);
        }

        await db.SaveChangesAsync(ct);
        await WriteEnabledAsync(ct);
        await ChangedAsync(plugin, "rolled-back", ct);
        return null;
    }

    /// <summary>Removes a plugin that is switched off: its files, and with <paramref name="dropData"/> the schemas it created.</summary>
    public async Task<string?> UninstallAsync(string pluginId, bool dropData, CancellationToken ct = default)
    {
        var plugin = await FindAsync(pluginId, ct);
        if (plugin is null)
        {
            return "Dieses Plugin ist nicht installiert.";
        }

        if (plugin.State == PluginState.Enabled)
        {
            return "Bitte deaktiviere das Plugin zuerst.";
        }

        if (IsLoaded(plugin.PluginId))
        {
            return "Das Plugin läuft noch: bitte die Anwendung neu starten und dann entfernen.";
        }

        await DisconnectRemoteAsync(plugin, ct);
        if (dropData)
        {
            var schemas = PluginSchemas(plugin);
            // A schema name cannot be a parameter: it is checked against the pattern of schemas (letters, digits, underscores) before it goes into the statement.
            foreach (var schema in schemas.Where(s => ModuleBuilder.IdPattern().IsMatch(s.Replace('_', '-'))))
            {
                var sql = "DROP SCHEMA IF EXISTS \"" + schema + "\" CASCADE";
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            }
        }

        db.Plugin.Remove(plugin);
        await db.SaveChangesAsync(ct);
        var folder = Path.Combine(paths.Root, plugin.PluginId);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        await WriteEnabledAsync(ct);
        await ChangedAsync(plugin, dropData ? "uninstalled-with-data" : "uninstalled", ct);
        return null;
    }

    /// <summary>The schemas an assembly plugin declared (known from the start that loaded it, or by its id).</summary>
    public IReadOnlyList<string> PluginSchemas(Plugin plugin)
    {
        var loaded = registry.Modules.FirstOrDefault(m => m.PluginId == plugin.PluginId)?.Description.Databases.Select(d => d.Schema).ToList();
        if (loaded is { Count: > 0 })
        {
            return loaded;
        }

        return plugin.Kind == PluginKind.Assembly ? [plugin.PluginId.Replace('-', '_')] : [];
    }

    /// <summary>Takes what the start found into the database: a plugin that did not load is "Failed" with the reason; one that loaded is no longer waiting for a restart.</summary>
    public async Task SyncStartupAsync(CancellationToken ct = default)
    {
        var plugins = await db.Plugin.ToListAsync(ct);
        foreach (var plugin in plugins.Where(p => p.Kind == PluginKind.Assembly))
        {
            var error = LoadError(plugin.PluginId);
            if (plugin.State == PluginState.Enabled && error is not null)
            {
                plugin.State = PluginState.Failed;
                plugin.LastError = error;
            }

            plugin.NeedsRestart = plugin.State == PluginState.Enabled ? !IsLoaded(plugin.PluginId) : IsLoaded(plugin.PluginId);
        }

        await db.SaveChangesAsync(ct);
        await WriteEnabledAsync(ct);
    }

    public async Task<bool> RestartPendingAsync(CancellationToken ct = default) => await db.Plugin.AnyAsync(p => p.NeedsRestart, ct);

    private List<string> CheckAgainstRegistry(PluginManifest manifest)
    {
        var errors = new List<string>();
        var module = registry.Find(manifest.Id);
        if (module is not null && module.PluginId != manifest.Id)
        {
            errors.Add($"Die Id '{manifest.Id}' gehört schon dem eingebauten Modul {module.Module.Name}.");
        }

        errors.AddRange(manifest.Permissions.Where(p => registry.Permission(p) is null && !p.StartsWith(manifest.Id + ".", StringComparison.Ordinal))
            .Select(p => $"Das Recht {p} gibt es in dieser Installation nicht."));
        errors.AddRange(manifest.Events.Where(e => registry.Event(e) is null).Select(e => $"Das Ereignis {e} gibt es in dieser Installation nicht."));
        return errors;
    }

    private async Task<PluginSecrets> ConnectRemoteAsync(Plugin plugin, PluginManifest manifest, CancellationToken ct)
    {
        await DisconnectRemoteAsync(plugin, ct);
        var (_, plain) = await apiKeys.CreateAsync("Plugin " + plugin.Name, plugin.GrantedPermissions, null, plugin.PluginId, plugin.TenantId, ct);
        var secret = WebhookSignature.NewSecret();
        if (manifest.Events.Count > 0)
        {
            db.WebhookSubscription.Add(new WebhookSubscription
            {
                TenantId = plugin.TenantId!.Value,
                Name = "Plugin " + plugin.Name,
                Url = plugin.BaseUrl + manifest.WebhookPath,
                SecretProtected = secrets.Protect(secret),
                EventTypes = [.. manifest.Events],
                PluginId = plugin.PluginId,
            });
        }

        return new PluginSecrets(plain, secret);
    }

    /// <summary>After an update of a remote plugin that is on: the webhook follows the new address and events (the secret stays).</summary>
    private async Task SyncRemoteAsync(Plugin plugin, PluginManifest manifest, CancellationToken ct)
    {
        var hook = await db.WebhookSubscription.IgnoreQueryFilters().FirstOrDefaultAsync(w => w.PluginId == plugin.PluginId && w.UpdateState != Sdk.Data.UpdateState.Deleted, ct);
        if (hook is not null)
        {
            hook.Url = plugin.BaseUrl + manifest.WebhookPath;
            hook.EventTypes = [.. manifest.Events];
        }
    }

    private async Task DisconnectRemoteAsync(Plugin plugin, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var key in await db.ApiKey.IgnoreQueryFilters().Where(k => k.PluginId == plugin.PluginId && k.RevokedDate == null).ToListAsync(ct))
        {
            key.RevokedDate = now;
        }

        foreach (var hook in await db.WebhookSubscription.IgnoreQueryFilters().Where(w => w.PluginId == plugin.PluginId && w.UpdateState != Sdk.Data.UpdateState.Deleted).ToListAsync(ct))
        {
            hook.IsActive = false;
            hook.UpdateState = Sdk.Data.UpdateState.Deleted;
        }
    }

    /// <summary>Writes <c>enabled.json</c>: the assembly plugins that the next start loads.</summary>
    private async Task WriteEnabledAsync(CancellationToken ct)
    {
        var enabled = await db.Plugin.AsNoTracking()
            .Where(p => p.Kind == PluginKind.Assembly && p.State == PluginState.Enabled)
            .OrderBy(p => p.PluginId)
            .ToListAsync(ct);
        var list = enabled.Select(p => new EnabledPlugin(p.PluginId, p.Version, PluginManifest.Parse(p.Manifest).EntryAssembly ?? "", p.Sha256)).ToList();
        Directory.CreateDirectory(paths.Root);
        var temp = paths.EnabledFile + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(list, PluginManifest.Json), new UTF8Encoding(false), ct);
        File.Move(temp, paths.EnabledFile, overwrite: true);
    }

    private async Task ChangedAsync(Plugin plugin, string change, CancellationToken ct)
    {
        db.Publish(PlatformCoreModule.Events.PluginChanged, 1, new PlatformCoreModule.PluginPayload(plugin.PluginId, plugin.Version, plugin.State.ToString(), change));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("plugin." + change, "Plugin", plugin.Id, $"{plugin.Name} {plugin.Version}", ct);
    }

    /// <summary>The text of a file as an editor on Windows may have saved it: UTF-8 with or without the byte order mark.</summary>
    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('﻿');

    private static Dictionary<string, byte[]> ReadZip(byte[] package)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        long total = 0;
        foreach (var entry in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)))
        {
            total += entry.Length;
            if (total > 4 * MaxPackageBytes)
            {
                throw new InvalidDataException("Das entpackte Paket ist zu groß.");
            }

            var name = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (name.Contains("..", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unzulässiger Pfad im Paket: {name}");
            }

            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            files[name] = buffer.ToArray();
        }

        return files;
    }

    /// <summary>The SHA-256 over every file of a folder (names and contents, in a fixed order): what the start checks before it loads a plugin.</summary>
    public static string HashFolder(string folder)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, file).Replace('\\', '/') + "\n"));
            sha.AppendData(File.ReadAllBytes(file));
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}

/// <summary>What the start of the application found about the plugins (kept for the plugin pages).</summary>
public sealed record PluginStartup(IReadOnlyList<PluginLoadResult> Results);
