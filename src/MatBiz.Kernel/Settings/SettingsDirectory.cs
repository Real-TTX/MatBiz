using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// An entry of the page "Settings" (<c>/Settings</c>): a page of the administration, registered with <see cref="SettingsEntries.AddSettingsEntry"/>
/// by the package that owns it. The page shows it only to an actor with <see cref="Permission"/> and only while the page exists.
/// </summary>
/// <param name="Key">A unique key (<c>numbers</c>).</param>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="DescriptionKey">The text key of a line under it; null for none.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Href">The page (<c>/Settings/Numbers</c>).</param>
/// <param name="Permission">
/// The right of the company it needs (<c>kernel.numbers.manage</c>; the actor also needs a company); null for a page of the whole installation,
/// which only administrators see (<see cref="BizActor.IsAdmin"/>).
/// </param>
/// <param name="Group">The group it stands in.</param>
/// <param name="Order">Its place in the group.</param>
public sealed record SettingsEntry(string Key, string TitleKey, string? DescriptionKey, string Icon, string Href, string? Permission, SettingsGroup Group, int Order);

/// <summary>Registering entries of the page "Settings".</summary>
public static class SettingsEntries
{
    /// <summary>An entry of the page "Settings"; a later one with the same key replaces an earlier one.</summary>
    public static IServiceCollection AddSettingsEntry(this IServiceCollection services, SettingsEntry entry)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(entry);
        services.AddSingleton(entry);
        return services;
    }

    /// <summary>The key of the entry "General".</summary>
    internal const string GeneralKey = "general";

    /// <summary>
    /// The entries of the kernel's pages: the company (K-02), "General" (K-09), number ranges (K-08), fields and value lists (K-10), events and
    /// webhooks (K-07), the audit log (K-14), and for the installation companies (K-02), accounts and security (K-03) and connections (F-05). A
    /// page that is not there yet does not show.
    /// </summary>
    internal static IReadOnlyList<SettingsEntry> Kernel { get; } =
    [
        new("company", "settings.Entry.Company", "settings.Entry.Company.Text", "briefcase", "/Company", KernelRights.CompanyManage, SettingsGroup.Company, 10),
        new(GeneralKey, "settings.Entry.General", "settings.Entry.General.Text", "sliders", "/Settings/General", KernelRights.SettingsManage, SettingsGroup.Company, 20),
        new("numbers", "settings.Entry.Numbers", "settings.Entry.Numbers.Text", "list-ordered", "/Settings/Numbers", KernelRights.NumbersManage, SettingsGroup.Company, 30),
        new("fields", "settings.Entry.Fields", "settings.Entry.Fields.Text", "text-box", "/Settings/Fields", KernelRights.FieldsManage, SettingsGroup.Data, 10),
        new("lookups", "settings.Entry.Lookups", "settings.Entry.Lookups.Text", "list", "/Settings/Lookups", KernelRights.LookupsManage, SettingsGroup.Data, 20),
        new("events", "settings.Entry.Events", "settings.Entry.Events.Text", "bell", "/Settings/Events", KernelRights.EventsRead, SettingsGroup.Data, 30),
        new("webhooks", "settings.Entry.Webhooks", "settings.Entry.Webhooks.Text", "link", "/Settings/Webhooks", KernelRights.WebhooksManage, SettingsGroup.Data, 40),
        new("audit", "settings.Entry.Audit", "settings.Entry.Audit.Text", "clock", "/Settings/Audit", KernelRights.AuditRead, SettingsGroup.Data, 50),
        new("companies", "settings.Entry.Companies", "settings.Entry.Companies.Text", "layers", "/Settings/Companies", null, SettingsGroup.Technical, 10),
        new("users", "settings.Entry.Users", "settings.Entry.Users.Text", "users", "/Settings/Users", null, SettingsGroup.Technical, 20),
        new("security", "settings.Entry.Security", "settings.Entry.Security.Text", "shield", "/Settings/Security", null, SettingsGroup.Technical, 30),
        new("connections", "settings.Entry.Connections", "settings.Entry.Connections.Text", "plug", "/Settings/Connections", null, SettingsGroup.Technical, 40),
    ];
}

/// <summary>
/// The entries of the page "Settings" the one who acts may open, in their fixed groups (company, modules, data, technical) and by order: the
/// registered ones (<see cref="SettingsEntry"/>) and one per module that is on in the company and has settings (<c>/Settings/Module?id=…</c>).
/// Whether a page exists is a question of the web: the page leaves out what has no page.
/// </summary>
public sealed class SettingsDirectory
{
    private readonly IBizHost _host;
    private readonly IModules _modules;
    private readonly IEnumerable<SettingsEntry> _entries;

    // the register of the entries is internal to the kernel's registration, so the constructor is too
    internal SettingsDirectory(IBizHost host, IModules modules, IEnumerable<SettingsEntry> entries)
    {
        _host = host;
        _modules = modules;
        _entries = entries;
    }

    /// <summary>The visible entries in their groups; a group without entries is left out.</summary>
    public Task<IReadOnlyList<SettingsGroupDto>> EntriesAsync(CancellationToken ct = default)
    {
        var actor = _host.Actor;
        var entries = _entries
            .GroupBy(e => e.Key, StringComparer.Ordinal)
            .Select(g => g.Last())
            .Concat(ModuleEntries(actor.CompanyId))
            .Where(e => May(actor, e.Permission) && (e.Key != SettingsEntries.GeneralKey || HasGeneral(actor)))
            .Select(e => new SettingsEntryDto(e.Key, e.TitleKey, e.DescriptionKey, e.Icon, e.Href, e.Group, e.Order));

        IReadOnlyList<SettingsGroupDto> groups = [.. entries
            .GroupBy(e => e.Group)
            .OrderBy(g => g.Key)
            .Select(g => new SettingsGroupDto(g.Key, [.. g.OrderBy(e => e.Order).ThenBy(e => e.Key, StringComparer.Ordinal)]))];
        return Task.FromResult(groups);
    }

    /// <summary>Whether <paramref name="actor"/> may open a page that needs <paramref name="permission"/> (null: an administrator of the installation).</summary>
    public static bool May(BizActor actor, string? permission)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return permission is null ? actor.IsAdmin : actor.CompanyId is not null && actor.Has(permission);
    }

    /// <summary>Whether "General" has something for <paramref name="actor"/>: an administrator changes the installation's settings, everyone else needs one of the company.</summary>
    private bool HasGeneral(BizActor actor) =>
        actor.IsAdmin || _modules.Kernel.Of<SettingDefinition>().Any(d => d.Scope == SettingScope.Company && KernelSettings.IsGeneral(d));

    private IEnumerable<SettingsEntry> ModuleEntries(long? companyId) =>
        _modules.On(companyId)
            .Where(m => m.Of<SettingDefinition>().Any(d => !d.IsState))
            .Select(m => new SettingsEntry(
                "module." + m.Id,
                m.Module.NameKey,
                m.Module.DescriptionKey,
                m.Module.Icon,
                "/Settings/Module?id=" + m.Id,
                m.Of<SettingDefinition>().Any(d => d.Scope == SettingScope.Company && !d.IsState) ? KernelRights.SettingsManage : null,
                SettingsGroup.Modules,
                m.Module.Order));
}
