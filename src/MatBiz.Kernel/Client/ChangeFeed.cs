using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Changes;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Client;

/// <summary>The stream of <c>GET changes</c> (K-16): what changed in the company of the actor, for the cache of a client.</summary>
public interface IChangeFeed
{
    /// <summary>
    /// The changes after <paramref name="since"/> (a cursor of an earlier answer). Without a cursor, or with one that is no good for this
    /// company any more (another company, modules, rights or a setting of what is shown changed, a backup restored since), the answer starts from the beginning
    /// with <see cref="ChangesDto.Full"/>: the client drops its cache of the company.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    Task<ChangesDto> ReadAsync(string? since, CancellationToken ct = default);
}

/// <summary>
/// <see cref="IChangeFeed"/> over <see cref="IChangeLog"/> (K-01), which reads only finished transactions in their order, so a transaction that
/// commits late is never skipped. Of every record only the newest line of a page counts; a module that is off, and a kind the actor may not
/// read (<see cref="IChangeRecords.ReadPermission"/>, else the right of the kind's <see cref="RecordTypeDefinition"/>), are left out. The cursor
/// holds the company, the position in the log, the stamp of the line there (<see cref="IChangeLog.StampAsync"/>) and a fingerprint of what the
/// actor sees (modules on, rights, <see cref="IChangeRecords.View"/>): when one of them changes, the next answer is full again. So nothing that came back with a module is missed,
/// and after a restore no client keeps records that are gone or are older again.
/// </summary>
internal sealed class ChangeFeed(
    IBizHost host,
    IChangeLog log,
    IModules modules,
    KernelDbContext db,
    IEnumerable<IChangeRecords> readers) : IChangeFeed
{
    /// <summary>
    /// Raise it whenever a record of the stream gains a field or shows something else than before: the caches of the clients hold it without that, no line of the log says so, and every older cursor
    /// is answered full once. 3: the main contact of a contact.
    /// </summary>
    private const string Version = "3";

    public async Task<ChangesDto> ReadAsync(string? since, CancellationToken ct = default)
    {
        var actor = host.Actor;
        var companyId = actor.CompanyId ?? throw CompanyService.NoCompany();
        var companyAppId = await db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.AppId).FirstOrDefaultAsync(ct);
        var on = modules.On(companyId).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var byType = readers.GroupBy(r => r.RecordType, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var fingerprint = Fingerprint(actor, on, byType.Values.Where(r => on.Contains(ModuleOf(r.RecordType))));

        var kept = Parse(since, companyAppId, fingerprint);
        if (kept is { } k && k.Position > 0 && await log.StampAsync(companyId, k.Position, ct) != k.Stamp)
        {
            kept = null;
        }

        var full = kept is null;
        var page = await log.ReadAsync(companyId, kept?.Position ?? 0, IChangeLog.MaxLimit, ct);
        var stamp = page.Next == kept?.Position ? kept.Value.Stamp : await log.StampAsync(companyId, page.Next, ct) ?? string.Empty;

        var types = modules.Contributions<RecordTypeDefinition>(companyId).GroupBy(t => t.Type, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        // of every record only its newest line of this page, in the order of those lines
        var newest = new Dictionary<(string, Guid), int>();
        for (var i = 0; i < page.Items.Count; i++)
        {
            newest[(page.Items[i].RecordType, page.Items[i].Id)] = i;
        }

        var changes = new List<ChangeDto>();
        for (var i = 0; i < page.Items.Count; i++)
        {
            var change = page.Items[i];
            if (newest[(change.RecordType, change.Id)] != i)
            {
                continue;
            }

            var module = ModuleOf(change.RecordType);
            if (module != KernelManifest.ModuleId && !on.Contains(module))
            {
                continue;
            }

            var right = byType.TryGetValue(change.RecordType, out var reader) ? reader.ReadPermission : types.GetValueOrDefault(change.RecordType)?.Right;
            if (right is not null && !actor.Has(right))
            {
                continue;
            }

            changes.Add(change);
        }

        // the records as their module's GET answers them, one call per kind
        var records = new Dictionary<(string, Guid), JsonElement>();
        foreach (var group in changes.Where(c => c.Kind != Deleted && byType.ContainsKey(c.RecordType)).GroupBy(c => c.RecordType, StringComparer.Ordinal))
        {
            var found = await byType[group.Key].ReadAsync([.. group.Select(c => c.Id)], ct);
            foreach (var (id, record) in found)
            {
                records[(group.Key, id)] = JsonSerializer.SerializeToElement(record, record.GetType(), BizJson.Options);
            }
        }

        var entries = changes.Select(c =>
        {
            var deleted = c.Kind == Deleted || (byType.ContainsKey(c.RecordType) && !records.ContainsKey((c.RecordType, c.Id)));
            JsonElement? record = deleted ? null : records.TryGetValue((c.RecordType, c.Id), out var value) ? value : null;
            return new ChangeEntryDto(ModuleOf(c.RecordType), c.RecordType, c.Id, Math.Max(c.Revision, RevisionOf(record)), deleted, c.ChangedAt, record);
        }).ToList();

        return new ChangesDto(Cursor(companyAppId, page.Next, stamp, fingerprint), page.HasMore, full, entries);
    }

    private const string Deleted = "deleted";

    /// <summary>
    /// The revision inside a record, 0 without one. The record is read after its line and may be newer: a line that only shows it anew (<see cref="BizDbContext.ShowAnew"/>) carries the revision
    /// somebody read before another one saved, and a client that has the newer one would refuse the entry for good.
    /// </summary>
    private static long RevisionOf(JsonElement? record) =>
        record is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty("revision", out var revision) && revision.TryGetInt64(out var number) ? number : 0;

    /// <summary>The module of a kind of record: what comes before the first dot.</summary>
    internal static string ModuleOf(string recordType)
    {
        var dot = recordType.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 ? recordType[..dot] : recordType;
    }

    /// <summary>The cursor: version, company, position, the stamp of its line and fingerprint, as base64url (opaque for the client).</summary>
    internal static string Cursor(Guid company, long position, string stamp, string fingerprint) =>
        Base64Url(Encoding.ASCII.GetBytes(string.Join('.', Version, company.ToString("N"), position.ToString(CultureInfo.InvariantCulture), stamp, fingerprint)));

    /// <summary>The position and stamp of a cursor of this company and fingerprint; null for none or one that is no good here.</summary>
    internal static (long Position, string Stamp)? Parse(string? cursor, Guid company, string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 200)
        {
            return null;
        }

        string text;
        try
        {
            text = Encoding.ASCII.GetString(FromBase64Url(cursor.Trim()));
        }
        catch (FormatException)
        {
            return null;
        }

        var parts = text.Split('.');
        return parts.Length == 5
               && parts[0] == Version
               && parts[1] == company.ToString("N")
               && parts[4] == fingerprint
               && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            ? (position, parts[3])
            : null;
    }

    /// <summary>What the actor sees: the modules that are on, its rights (an administrator: all) and what a setting takes out of the records (nothing: no word of it).</summary>
    private static string Fingerprint(BizActor actor, IEnumerable<string> on, IEnumerable<IChangeRecords> shown)
    {
        var text = string.Join(',', on.Order(StringComparer.Ordinal)) + "|" + (actor.IsAdmin ? "*" : string.Join(',', actor.Rights.Order(StringComparer.Ordinal)))
                   + string.Concat(shown.Where(r => r.View is not null).OrderBy(r => r.RecordType, StringComparer.Ordinal).Select(r => $"|{r.RecordType}:{r.View}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '='));
    }
}
