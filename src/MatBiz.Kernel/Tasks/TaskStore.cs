using System.Collections.Concurrent;
using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Kernel.Tasks;

/// <summary>Reads and writes the connection of the actor's company with MatDo. Asks for no right: the services that own a change do.</summary>
internal sealed class TaskStore(IBizHost host, KernelDbContext db, SettingsStore store, ISecretProtector secrets)
{
    private static readonly IReadOnlySet<string> Known = TaskSettings.All.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The connection as it holds now; null for none. Address and key come from one reading.</summary>
    public async Task<TaskBinding?> BindingAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is not { } companyId)
        {
            return null;
        }

        var level = await store.LevelAsync(companyId, KernelManifest.ModuleId, ct);
        string? Value(string key) => store.Plain(level.Values.GetValueOrDefault(key)) is { Length: > 0 } value ? value : null;
        var key = Value(TaskSettings.Key);
        if (AiSettings.AddressOf(Value(TaskSettings.Address)) is not { } address || key is null)
        {
            return null;
        }

        var revision = level.Values[TaskSettings.Key].Revision;
        return new TaskBinding(new TaskTarget(address, key), revision)
        {
            Person = long.TryParse(Value(TaskSettings.Person), NumberStyles.None, CultureInfo.InvariantCulture, out var person) ? person : -1,
            Device = Value(TaskSettings.Device),
            AccountId = Value(TaskSettings.AccountId),
            AccountName = Value(TaskSettings.AccountName),
            Owner = Value(TaskSettings.Owner),
            Project = Value(TaskSettings.Project) ?? TaskSettings.DefaultProject,
            ProjectId = Value(TaskSettings.ProjectId),
            Team = Value(TaskSettings.Team),
            ProjectProblem = Value(TaskSettings.ProjectProblem),
            Push = Value(TaskSettings.Push) != "false",
            IsRefused = Value(TaskSettings.Refused) == Of(revision),
            PausedUntil = DateTimeOffset.TryParse(Value(TaskSettings.PausedUntil), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until) && until > host.Clock.GetUtcNow() ? until : null,
        };
    }

    /// <summary>
    /// Writes <paramref name="values"/> (null: no value; the key in plain text, it is encrypted here). With <paramref name="onlyFor"/> nothing is written once another key
    /// is connected, or none: what the old one answered says nothing about it. With <paramref name="sameProject"/> also not once somebody chose another project.
    /// </summary>
    /// <returns>Whether it was written.</returns>
    public async Task<bool> WriteAsync(IReadOnlyDictionary<string, string?> values, TaskBinding? onlyFor, CancellationToken ct, bool sameProject = false)
    {
        var companyId = host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        for (var round = 1; ; round++)
        {
            var rows = (await store.RowsForChangeAsync(companyId, KernelManifest.ModuleId, ct)).Where(r => Known.Contains(r.Key)).ToDictionary(r => r.Key, StringComparer.Ordinal);
            if (onlyFor is not null
                && (rows.GetValueOrDefault(TaskSettings.Key) is not { Value: not null } key || key.Revision != onlyFor.KeyRevision
                    || (sameProject && (rows.GetValueOrDefault(TaskSettings.ProjectId)?.Value ?? string.Empty) != (onlyFor.ProjectId ?? string.Empty))))
            {
                Detach();
                return false;
            }

            foreach (var (name, plain) in values)
            {
                var isSecret = name == TaskSettings.Key;
                var value = isSecret && plain is not null ? secrets.Protect(plain) : plain;
                if (rows.TryGetValue(name, out var row))
                {
                    (row.Value, row.IsSecret) = (value, isSecret);
                }
                else if (value is not null)
                {
                    db.Add(new Setting { CompanyId = companyId, ModuleId = KernelManifest.ModuleId, Key = name, Value = value, IsSecret = isSecret });
                }
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (Exception ex) when (round < 5 && ex is BizConflictException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
            {
                // somebody else wrote at the same moment: once more on what is there now
            }
            finally
            {
                Detach();
                store.Forget(companyId, KernelManifest.ModuleId);
            }
        }
    }

    /// <summary>MatDo does not take the key: the connection rests until somebody connects anew.</summary>
    public Task RefuseAsync(TaskBinding binding, CancellationToken ct) =>
        WriteAsync(new Dictionary<string, string?>(StringComparer.Ordinal) { [TaskSettings.Refused] = Of(binding.KeyRevision) }, binding, ct);

    /// <summary>MatDo had too many calls: nobody asks before <paramref name="pause"/> is over.</summary>
    public Task PauseAsync(TaskBinding binding, TimeSpan? pause, CancellationToken ct) => WriteAsync(
        new Dictionary<string, string?>(StringComparer.Ordinal) { [TaskSettings.PausedUntil] = (host.Clock.GetUtcNow() + (pause ?? UsualPause)).ToString("O", CultureInfo.InvariantCulture) }, binding, ct);

    /// <summary>The pause when MatDo does not say how long: its limits count by the minute.</summary>
    public static readonly TimeSpan UsualPause = TimeSpan.FromMinutes(1);

    private static string Of(long number) => number.ToString(CultureInfo.InvariantCulture);

    private void Detach()
    {
        // the context goes on with the work of the caller, which must not carry these rows along
        foreach (var entry in db.ChangeTracker.Entries<Setting>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }
}

/// <summary>What the process remembers per company: whose turn it is to set the connection up, and when the points were last looked through.</summary>
internal sealed class TaskTurns
{
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _turns = new();
    private readonly ConcurrentDictionary<long, DateTimeOffset> _planned = new();

    /// <summary>Runs <paramref name="work"/> when nobody else sets up this company: two at once would make two projects.</summary>
    public async Task<T> InTurnAsync<T>(long companyId, Func<Task<T>> work, CancellationToken ct)
    {
        var turn = _turns.GetOrAdd(companyId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(ct);
        try
        {
            return await work();
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Whether the points of the company have to be looked through again; notes that it happens now.</summary>
    public bool IsPlanDue(long companyId, DateTimeOffset now, TimeSpan every)
    {
        if (_planned.TryGetValue(companyId, out var last) && last <= now && now - last < every)
        {
            return false;
        }

        _planned[companyId] = now;
        return true;
    }

    /// <summary>The next pass looks through the points.</summary>
    public void PlanSoon(long companyId) => _planned.TryRemove(companyId, out _);
}
