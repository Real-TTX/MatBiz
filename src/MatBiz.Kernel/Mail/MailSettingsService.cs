using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The page "Mail" (<c>/Settings/Mail</c>): the server of the installation (only administrators; fixed while MatSMTP of the platform decides)
/// and the sender of the company (<see cref="KernelRights.MailManage"/>). The values are settings of the kernel (K-09) in <c>kernel.Setting</c>;
/// the password is kept encrypted and never given back. A change writes <c>settings.changed</c> to the audit log with the names of the keys,
/// never values.
/// </summary>
public sealed class MailSettingsService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly ISecretProtector _secrets;
    private readonly IAuditLog _audit;
    private readonly IMail _mail;
    private readonly PlatformSmtp _platform;
    private readonly MailService _way;
    private readonly ICloudAccount? _cloud;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal MailSettingsService(
        IBizHost host, KernelDbContext db, SettingsStore store, ISecretProtector secrets, IAuditLog audit, IMail mail, PlatformSmtp platform, MailService way, ICloudAccount? cloud)
    {
        _host = host;
        _db = db;
        _store = store;
        _secrets = secrets;
        _audit = audit;
        _mail = mail;
        _platform = platform;
        _way = way;
        _cloud = cloud;
    }

    /// <summary>Whether the actor may open the page: an administrator, or a person of a company with <see cref="KernelRights.MailManage"/>.</summary>
    public bool MayOpen => _host.Actor.IsAdmin || MayCompany;

    /// <summary>Whether the actor may change the server (an administrator).</summary>
    public bool MayServer => _host.Actor.IsAdmin;

    /// <summary>Whether the actor may change the sender of its company.</summary>
    public bool MayCompany => _host.Actor.CompanyId is not null && _host.Actor.Has(KernelRights.MailManage);

    /// <summary>What the page shows: the way, the server (administrators) and the sender of the company (with the right).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<MailSettingsDto> GetAsync(CancellationToken ct = default)
    {
        if (!MayOpen)
        {
            throw Forbidden();
        }

        var status = await _mail.StatusAsync(ct);
        MailServerDto? server = null;
        if (MayServer)
        {
            var level = await _store.LevelAsync(null, KernelManifest.ModuleId, ct);
            string? Value(string key) => _store.Plain(level.Values.GetValueOrDefault(key));
            server = new MailServerDto(
                MailSettings.RouteOf(Value(MailSettings.Route)),
                Value(MailSettings.Host),
                int.TryParse(Value(MailSettings.Port), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : MailSettings.DefaultPort,
                MailSettings.SecurityOf(Value(MailSettings.Security)),
                Value(MailSettings.UserName),
                !string.IsNullOrEmpty(Value(MailSettings.Password)),
                Value(MailSettings.FromAddress),
                Revision(level, MailSettings.Server));
        }

        MailCompanyDto? company = null;
        if (MayCompany && _host.Actor.CompanyId is { } companyId)
        {
            var level = await _store.LevelAsync(companyId, KernelManifest.ModuleId, ct);
            string? Value(string key) => _store.Plain(level.Values.GetValueOrDefault(key));
            var master = await _db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => new { c.Name, c.Email }).FirstOrDefaultAsync(ct);
            company = new MailCompanyDto(
                Value(MailSettings.FromName),
                Value(MailSettings.ReplyTo),
                Value(MailSettings.Bcc),
                Value(MailSettings.Signature),
                master?.Name ?? string.Empty,
                master?.Email,
                Revision(level, MailSettings.Company));
        }

        return new MailSettingsDto(status, server, company, Routes(), _platform.IsSet ? _platform.Where : null);
    }

    /// <summary>
    /// The routes that can be chosen: Auto, the own server, and MatCloud while MatBiz is connected with it (C-05). A route that was chosen while there was a
    /// connection stays in the list, else the form would change it silently.
    /// </summary>
    public IReadOnlyList<MailRoute> Routes()
    {
        var chosen = MailSettings.RouteOf(_store.Plain(_store.Level(null, KernelManifest.ModuleId).Values.GetValueOrDefault(MailSettings.Route)));
        return _cloud?.IsConnected == true || chosen == MailRoute.MatCloud ? [MailRoute.Auto, MailRoute.Smtp, MailRoute.MatCloud] : [MailRoute.Auto, MailRoute.Smtp];
    }

    /// <summary>What the page of MatCloud shows about mail (C-05): the switch and the way as it is known. Asks nobody outside.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public MailCloudDto Cloud() => MayServer
        ? new MailCloudDto(!string.Equals(_store.Plain(_store.Level(null, KernelManifest.ModuleId).Values.GetValueOrDefault(MailSettings.UseCloud)), "false", StringComparison.OrdinalIgnoreCase), _way.Known())
        : throw Forbidden();

    /// <summary>The mail server "Prüfen" on the card "Mail" can try now (<c>smtp.example.com:587</c>, C-10); null for none. Asks nobody outside.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public string? CheckedServer() => MayServer ? _way.Server : throw Forbidden();

    /// <summary>Connects to <see cref="CheckedServer"/> and signs in, sends nothing (C-10): the text key of what went wrong, null for nothing.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public Task<string?> CheckServerAsync(CancellationToken ct = default) => MayServer ? _way.CheckAsync(ct) : throw Forbidden();

    /// <summary>Switches the mails through MatCloud on or off, for the whole installation (C-05).</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task SaveUseCloudAsync(bool useCloud, CancellationToken ct = default)
    {
        if (!MayServer)
        {
            throw Forbidden();
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { [MailSettings.UseCloud] = useCloud ? "true" : "false" };
        await SaveAsync(null, [.. MailSettings.Cloud.Where(d => !d.IsState)], values, [], null, ct);
    }

    /// <summary>Saves the server of the installation; an empty password keeps the stored one.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>; <c>fixed</c> (MatSMTP of the platform decides); at a field (the key of the setting): the errors of the settings
    /// (<c>invalid</c>).
    /// </exception>
    /// <exception cref="BizConflictException">The server changed since <see cref="MailServerInput.Revision"/>.</exception>
    public async Task<MailSettingsDto> SaveServerAsync(MailServerInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!MayServer)
        {
            throw Forbidden();
        }

        if (_platform.IsSet)
        {
            throw new BizException("fixed", "mail.Error.Fixed");
        }

        if (!Routes().Contains(input.Route))
        {
            throw new BizException("invalid", "mail.Error.RouteUnavailable") { Field = MailSettings.Route };
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [MailSettings.Route] = input.Route.ToString(),
            [MailSettings.Host] = input.Host,
            [MailSettings.Port] = (input.Port ?? MailSettings.DefaultPort).ToString(CultureInfo.InvariantCulture),
            [MailSettings.Security] = input.Security.ToString(),
            [MailSettings.UserName] = input.UserName,
            [MailSettings.Password] = input.Password,
            [MailSettings.FromAddress] = input.FromAddress,
        };
        await SaveAsync(null, MailSettings.Server, values, input.ClearPassword ? [MailSettings.Password] : [], input.Revision, ct);
        return await GetAsync(ct);
    }

    /// <summary>Saves the sender of the actor's company; an empty value takes the default (the company's name and e-mail).</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>; at a field (the key of the setting): <c>invalid</c>.</exception>
    /// <exception cref="BizConflictException">The sender changed since <see cref="MailCompanyInput.Revision"/>.</exception>
    public async Task<MailSettingsDto> SaveCompanyAsync(MailCompanyInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var company = _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        if (!MayCompany)
        {
            throw Forbidden();
        }

        var bcc = MailLimits.Split(input.Bcc);
        if (bcc.FirstOrDefault(a => !MailService.IsAddress(a)) is { } bad)
        {
            throw new BizException("invalid", "mail.Error.BadAddressOf", bad) { Field = MailSettings.Bcc };
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [MailSettings.FromName] = input.FromName,
            [MailSettings.ReplyTo] = input.ReplyTo,
            [MailSettings.Bcc] = bcc.Count == 0 ? null : string.Join(", ", bcc),
            [MailSettings.Signature] = string.IsNullOrWhiteSpace(input.Signature) ? null : input.Signature.TrimEnd(),
        };
        await SaveAsync(company, MailSettings.Company, values, [], input.Revision, ct);
        return await GetAsync(ct);
    }

    /// <summary>Checks and writes the values of one level (the rules of K-09's <c>SettingsService</c>, for the keys of the mail service only).</summary>
    private async Task SaveAsync(long? companyId, IReadOnlyList<SettingDefinition> definitions, Dictionary<string, string?> values, IReadOnlyCollection<string> clear, long? revision, CancellationToken ct)
    {
        var keys = definitions.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var rows = (await _store.RowsForChangeAsync(companyId, KernelManifest.ModuleId, ct)).Where(r => keys.Contains(r.Key)).ToList();
        var current = rows.Sum(r => r.Revision);
        if (revision is { } seen && seen != current)
        {
            throw new BizConflictException(current);
        }

        var errors = SettingRules.Validate(definitions, values, companyLevel: false);
        if (errors.FirstOrDefault() is { Key: { } key, Value: { } error })
        {
            throw new BizException("invalid", error.TextKey, [.. error.Args]) { Field = key };
        }

        var byKey = rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var changed = new List<string>();
        foreach (var d in definitions)
        {
            var row = byKey.GetValueOrDefault(d.Key);
            string? next;
            if (d.Type == SettingType.Secret)
            {
                if (clear.Contains(d.Key))
                {
                    next = null;
                }
                else if (SettingRules.Normalize(d, values.GetValueOrDefault(d.Key)) is { } plain)
                {
                    if (row?.Value is { } stored && _secrets.Unprotect(stored) == plain)
                    {
                        continue;
                    }

                    next = _secrets.Protect(plain);
                }
                else
                {
                    continue;
                }
            }
            else
            {
                next = SettingRules.Normalize(d, values.GetValueOrDefault(d.Key));
                if (next is not null && next == d.Default)
                {
                    // the default is no value of its own: an empty row would say the same
                    next = row?.Value is null ? null : next;
                }
            }

            if (row is null)
            {
                if (next is null)
                {
                    continue;
                }

                row = new Setting { CompanyId = companyId, ModuleId = KernelManifest.ModuleId, Key = d.Key, IsSecret = d.Type == SettingType.Secret };
                _db.Add(row);
            }
            else if (row.Value == next)
            {
                continue;
            }

            row.Value = next;
            row.IsSecret = d.Type == SettingType.Secret;
            changed.Add(d.Key);
        }

        if (changed.Count == 0)
        {
            return;
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            _store.Forget(companyId, KernelManifest.ModuleId);
        }

        var level = companyId is null ? SettingScope.Global : SettingScope.Company;
        await _audit.WriteAsync(SettingsService.ChangedAction, summary: $"{KernelManifest.ModuleId} ({SettingsService.LevelName(level)}): {string.Join(", ", changed)}", ct: ct);
    }

    /// <summary>The revision of the mail's keys on a level: the sum of their rows (rows are never deleted, K-09).</summary>
    private static long Revision(StoredLevel level, IReadOnlyList<SettingDefinition> definitions) =>
        definitions.Sum(d => level.Values.GetValueOrDefault(d.Key)?.Revision ?? 0);

    private static BizException Forbidden() => new("forbidden", "mail.Error.Forbidden");
}
