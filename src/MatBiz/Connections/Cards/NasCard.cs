using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Connections;
using MatBiz.Host.Backup;
using MatBiz.Host.Pages.Settings.Backup;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "NAS" (C-10): the targets of the backup on a share (<see cref="BackupTargetKind.Smb"/>, a folder of the server is no connection), the plan, the
/// last backup and the last seven days. How many backups lie there is read by "Prüfen" only and remembered.
/// </summary>
internal sealed class NasCard(
    IBackupTargets targets, IBackupPlans plans, NasBackups backups, ConnectionChecks checks, IBizHost host, IServiceScopeFactory scopes, ILogger<NasCard> logger) : IConnectionCard
{
    /// <summary>The id of the connection.</summary>
    public const string ConnectionId = "nas";

    /// <summary>The page of the backup.</summary>
    private const string BackupHref = "/Settings/Backup";

    /// <summary>The page of the targets.</summary>
    private const string TargetsHref = "/Settings/Backup/Targets";

    public string Id => ConnectionId;

    public int Order => 40;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        var nas = await NasAsync(ct);
        if (nas.Count == 0)
        {
            return Card(ConnectionState.NotConnected, "connections.State.NotConnected", TargetsHref + "/Edit", "connections.Connect");
        }

        var last = await checks.LastAsync(ConnectionId, ct);
        var note = Note.Read(last?.Note);
        if (note?.Targets != Print(nas))
        {
            // the targets were changed after the check: it says nothing about these
            (last, note) = (null, null);
        }

        var state = await backups.StateAsync(ct);
        var running = (await plans.ListAsync(ct)).Where(p => p.IsEnabled && nas.Any(t => t.Id == p.TargetId)).OrderBy(p => p.NextRunAt ?? DateTime.MaxValue).ToList();
        var failed = last?.MessageKey is not null;
        var where = nas.Count == 1 ? $"{TargetsHref}/Edit?id={nas[0].Id}" : TargetsHref;
        return Card(
            failed ? ConnectionState.Problem : ConnectionState.Connected,
            failed ? "connections.State.CheckFailed" : "connections.State.Connected",
            // after a failure the sentence says to open the target
            failed ? where : BackupHref,
            "connections.Open") with
        {
            Facts = Facts(nas, running, state, note),
            Strip = running.Count > 0 || state.Days.Any(d => d.Status is not null) ? [.. state.Days.Select(Day)] : [],
            Hint = last?.MessageKey is { } why ? Text.T(why) : running.Count == 0 ? Text.T("connections.Nas.NoPlan") : null,
            CanCheck = true,
            CheckHere = true,
            CheckedAt = last?.At,
            DisconnectHref = where,
        };
    }

    public async Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
    {
        var nas = await NasAsync(ct);
        var print = Print(nas);
        var before = Note.Read((await checks.LastAsync(ConnectionId, ct))?.Note);
        var found = new Note(print, 0, 0);
        string? problem = null;
        foreach (var target in nas)
        {
            if (await AskAsync(target.Id, ct) is { } files)
            {
                found = found with { Count = found.Count + files.Count, Bytes = found.Bytes + files.Bytes };
            }
            else
            {
                problem = "connections.Nas.Check.Failed";
            }
        }

        if (problem is not null)
        {
            // half a sum says nothing: what was counted before stays
            found = before?.Targets == print ? before : new Note(print, null, 0);
        }

        await checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, found.Write(), ct);
        return await DescribeAsync(ct);
    }

    /// <summary>
    /// Tries a target and counts its backups; null when it does not answer in time or refuses. SMB cannot be interrupted, so a NAS that hangs goes on in a
    /// scope of its own and nobody waits for it. Why it failed stands on the page of the target, whose "Prüfen" names it.
    /// </summary>
    private async Task<(int Count, long Bytes)?> AskAsync(Guid target, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var asked = InScopeAsync(target, host.Actor, limit.Token);
        try
        {
            return await asked.WaitAsync(HostConnectionServices.RequestTimeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // only the kind: the message may carry what the NAS said
            logger.LogWarning("The check of a NAS failed ({Reason}).", ex.GetType().Name);
            _ = asked.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return null;
        }
        finally
        {
            await limit.CancelAsync();
        }
    }

    private async Task<(int Count, long Bytes)?> InScopeAsync(Guid target, BizActor actor, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor))
        {
            if (!(await scope.ServiceProvider.GetRequiredService<IBackupTargets>().CheckAsync(target, ct)).Ok)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();
            try
            {
                var files = await scope.ServiceProvider.GetRequiredService<IBackups>().ListFilesAsync(target, ct);
                return (files.Count, files.Sum(f => f.Size));
            }
            catch (BizException)
            {
                return null;
            }
        }
    }

    private async Task<List<BackupTargetDto>> NasAsync(CancellationToken ct) => [.. (await targets.ListAsync(ct)).Where(t => t.Kind == BackupTargetKind.Smb)];

    private static List<ConnectionFactDto> Facts(List<BackupTargetDto> nas, List<BackupPlanDto> running, NasBackupState state, Note? note)
    {
        var facts = new List<ConnectionFactDto>();
        if (state.FailedAt is { } failed)
        {
            facts.Add(new ConnectionFactDto("alert", Text.T("connections.Nas.LastFailed", UiDates.Stamp(failed))));
        }

        if (state.LastOkAt is { } ok)
        {
            facts.Add(new ConnectionFactDto("check", Text.T("connections.Nas.Last", UiDates.Stamp(ok), UiHtml.Bytes(state.LastOkSize))));
        }

        if (note?.Count is { } count)
        {
            facts.Add(new ConnectionFactDto("folder", count == 1 ? Text.T("connections.Nas.KeptOne", UiHtml.Bytes(note.Bytes)) : Text.T("connections.Nas.Kept", count, UiHtml.Bytes(note.Bytes))));
        }

        // where to, first: the plans that run next, or the targets while no plan is on
        var where = running.Count > 0
            ? running.Select(p => new ConnectionFactDto("clock", Text.T("connections.Nas.Plan", BackupView.Describe(p.Timing), BackupView.Where(nas.First(t => t.Id == p.TargetId)))))
            : nas.Select(t => new ConnectionFactDto("server", BackupView.Where(t)));
        facts.InsertRange(0, where.Take(ConnectionCardDto.MaxFacts - facts.Count));
        return facts;
    }

    private static ConnectionDayDto Day(NasDay day)
    {
        var (state, key) = day.Status switch
        {
            BackupRunStatus.Ok => (ConnectionDayState.Ok, "connections.Nas.Day.Ok"),
            BackupRunStatus.Failed => (ConnectionDayState.Failed, "connections.Nas.Day.Failed"),
            _ => (ConnectionDayState.None, "connections.Nas.Day.None"),
        };
        var names = CultureInfo.GetCultureInfo(BizLanguages.Current).DateTimeFormat;
        return new ConnectionDayDto(names.GetAbbreviatedDayName(day.Day.DayOfWeek), state, Text.T(key, names.GetDayName(day.Day.DayOfWeek)));
    }

    /// <summary>Which targets, as they are saved now: a check holds only for these.</summary>
    private static string Print(List<BackupTargetDto> nas) => string.Join('+', nas.OrderBy(t => t.Id).Select(t => $"{t.Id:N}.{t.Revision}"));

    private static ConnectionCardDto Card(ConnectionState state, string stateKey, string href, string actionKey) =>
        new(ConnectionId, "connections.Nas.Title", "connections.Nas.Text", "server", state, Text.T(stateKey), href, actionKey);

    /// <summary>What a check remembers: the targets it asked, how many backups lie there and how large they are together.</summary>
    /// <param name="Targets">The print of the targets.</param>
    /// <param name="Count">How many backups; null while nobody counted them.</param>
    /// <param name="Bytes">Their size.</param>
    private sealed record Note(string Targets, int? Count, long Bytes)
    {
        public string Write() => string.Create(CultureInfo.InvariantCulture, $"{Targets} {Count} {Bytes}");

        public static Note? Read(string? text) => text?.Split(' ') is [var targets, var count, var bytes] && long.TryParse(bytes, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            ? new Note(targets, int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null, size)
            : null;
    }
}
