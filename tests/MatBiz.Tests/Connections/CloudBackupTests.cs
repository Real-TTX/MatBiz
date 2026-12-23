using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Todos;
using MatBiz.Host.Backup;
using MatBiz.Host.Data;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Connections;

/// <summary>
/// Backups to MatCloud (C-05) against <see cref="FakeMatCloud"/>. Every test has an app and a database of its own: a backup reads everything, a restore
/// replaces everything.
/// </summary>
public sealed class CloudBackupTests
{
    private const string Password = "Kanarienvogel-4711-und-mehr";
    private const string Page = "/Settings/Connections/MatCloud";

    [DatabaseFact]
    public async Task A_plan_backs_up_to_MatCloud_encrypted_and_the_backup_comes_back()
    {
        await using var app = new CloudFactory();
        var admin = await app.ConnectedAsync();
        await app.CreateCompanyAsync("Vorher GmbH");
        var plan = await PlanAsync(app);

        var run = await app.RunAsync(plan);
        Assert.Equal((BackupRunStatus.Ok, (string?)null), (run.Status, run.Message));

        // what lies there is encrypted, whole, and was sent as such with the most MatCloud keeps
        var stored = Assert.Single(app.Cloud.Backups);
        Assert.Equal((run.FileName, run.Size, true), (stored.Name, stored.Content.LongLength, stored.Encrypted));
        Assert.EndsWith(".mbbackup.enc", stored.Name, StringComparison.Ordinal);
        Assert.Equal("NPBENC1\n"u8.ToArray(), stored.Content[..8]);
        Assert.True(stored.Content.AsSpan().IndexOf("Vorher GmbH"u8) < 0);
        Assert.Equal(["?keep=10&encrypted=true"], app.Cloud.Uploads);
        AssertNoLeftovers(app);

        // the target answers a check with the account and the free space
        var check = await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().CheckAsync(plan.TargetId));
        Assert.True(check.Ok, check.Message);
        Assert.Contains("Muster GmbH (cloud.test)", check.Message, StringComparison.Ordinal);

        // it comes back, chosen on the page by its key
        await app.CreateCompanyAsync("Nachher GmbH");
        var file = Assert.Single(await FilesAsync(app, plan.TargetId));
        Assert.Equal((stored.Name, stored.Name + "?" + stored.Id, true), (file.Name, file.Key, file.Encrypted));
        var list = await admin.AssertPageAsync("/Settings/Backup/Restore?targetId=" + plan.TargetId);
        Assert.Contains("value=\"" + file.Key + "\"", list, StringComparison.Ordinal);
        Assert.Contains(Text.In("de", "backup.Restore.CloudCopy"), list, StringComparison.Ordinal);

        var wrong = await Assert.ThrowsAsync<BizException>(() => StageAsync(app, plan.TargetId, file.Key, "falsch"));
        Assert.Equal("backup.Error.WrongPassphrase", wrong.TextKey);
        var staged = await StageAsync(app, plan.TargetId, file.Key, Password);
        var result = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RestoreAsync(staged.Token, new RestoreOptions()));

        Assert.Equal((1, 0), (await app.CompaniesAsync("Vorher GmbH"), await app.CompaniesAsync("Nachher GmbH")));

        // the connection of this server stayed, and the backup in MatCloud too
        Assert.Contains(Text.In("de", "backup.Restore.CloudKept"), result.Notes);
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.CheckAsync())).State);
        Assert.Equal(stored.Id, Assert.Single(app.Cloud.Backups).Id);
        AssertNoLeftovers(app);
    }

    [DatabaseFact]
    public async Task A_plan_for_MatCloud_without_a_password_cannot_be_saved()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        var target = await TargetAsync(app);
        var input = new BackupPlanInput { Name = "Nachts", TargetId = target.Id };

        await RefusedAsync(() => SaveAsync(app, null, input), "Passphrase");
        var plan = await SaveAsync(app, null, input with { Passphrase = Password });
        await RefusedAsync(() => SaveAsync(app, plan.Id, input with { RemovePassphrase = true }), "Passphrase");

        // a plan to a folder needs none, but it cannot move to MatCloud without one, neither by its target nor by the kind of the target
        var folder = BackupKit.NewFolder();
        var local = await app.LocalTargetAsync(folder);
        var other = await SaveAsync(app, null, input with { Name = "Ordner", TargetId = local.Id });
        await RefusedAsync(() => SaveAsync(app, other.Id, input with { Name = "Ordner" }), "Passphrase");
        await RefusedAsync(
            () => app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(local.Id, new BackupTargetInput { Name = "Ordner", Kind = BackupTargetKind.MatCloud }, null)), "Kind");

        // nothing of all that was kept
        var plans = await app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync());
        Assert.Equal([(plan.Id, target.Id, true), (other.Id, local.Id, false)], plans.OrderBy(p => p.Name).Select(p => (p.Id, p.TargetId, p.Encrypted)));

        // even a plan that lost its password in the database uploads nothing
        await app.AdminAsync(sp => sp.GetRequiredService<HostDbContext>().BackupPlan.Where(p => p.AppId == plan.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.PassphraseProtected, (string?)null)));
        var run = await app.RunAsync(plan);
        Assert.Equal((BackupRunStatus.Failed, Text.In("de", "backup.Error.CloudNeedsPassword")), (run.Status, run.Message));
        Assert.Empty(app.Cloud.Uploads);

        static async Task RefusedAsync(Func<Task> save, string field)
        {
            var refused = await Assert.ThrowsAsync<BizException>(save);
            Assert.Equal((BackupErrors.CloudNeedsPassword, field), (refused.Code, refused.Field));
        }
    }

    [DatabaseFact]
    public async Task Only_backups_of_this_instance_are_deleted()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        var plan = await PlanAsync(app, new BackupPlanInput { Name = "Nachts", Retention = new BackupRetentionRules(2, 7, 4, 12) });

        // of another installation with a plan of the same name, of another app's kind, and of this one's other plan
        var foreign = app.Cloud.Put("matbiz-nachts-20260101-023000.mbbackup.enc", [1]);
        var strange = app.Cloud.Put("notizen.txt", [2], own: true);
        var otherPlan = app.Cloud.Put("matbiz-wochenende-20260102-023000.mbbackup.enc", [3], own: true);
        var names = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var run = await app.RunAsync(plan);
            Assert.Equal(BackupRunStatus.Ok, run.Status);
            names.Add(run.FileName!);
            app.Clock.Advance(TimeSpan.FromHours(1));
        }

        // the last two of this plan stay: the rules per day, week and month do not hold there
        Assert.Equal([foreign.Name, strange.Name, otherPlan.Name, .. names.Skip(2)], app.Cloud.Backups.Select(b => b.Name));

        // the one of the other server can be fetched, never deleted, not even by its key
        var file = Assert.Single(await FilesAsync(app, plan.TargetId), f => f.Device == "Alter Server");
        var refused = await Assert.ThrowsAsync<BackupStoreException>(() => StoreAsync(app, s => s.DeleteAsync(file.Key)));
        Assert.Equal(Text.In("de", "backup.Cloud.NotOwn", "Alter Server"), refused.Message);
        Assert.DoesNotContain(app.Cloud.Requests, r => r.StartsWith("DELETE", StringComparison.Ordinal) && r.EndsWith("/" + foreign.Id, StringComparison.Ordinal));

        // a key that does not fit its name finds nothing
        await Assert.ThrowsAsync<BackupStoreException>(() => StoreAsync(app, s => s.DeleteAsync(names[3] + "?" + otherPlan.Id)));
        await Assert.ThrowsAsync<BackupStoreException>(() => StoreAsync(app, s => s.DeleteAsync("notizen.txt?" + strange.Id)));
        Assert.Equal(5, app.Cloud.Backups.Count);
    }

    [DatabaseFact]
    public async Task A_full_storage_fails_the_run_with_the_words_of_MatCloud_and_deletes_nothing()
    {
        await using var app = new CloudFactory();
        var admin = await app.ConnectedAsync();
        var company = await app.CreateCompanyAsync("Klangwerk GmbH");
        var plan = await PlanAsync(app, new BackupPlanInput { Name = "Nachts", Retention = new BackupRetentionRules(1, 0, 0, 0) });
        Assert.Equal(BackupRunStatus.Ok, (await app.RunAsync(plan)).Status);
        app.Clock.Advance(TimeSpan.FromHours(1));

        app.Cloud.StorageFull = true;
        var run = await app.RunAsync(plan);
        Assert.Equal((BackupRunStatus.Failed, Text.In("de", "connections.MatCloud.Says.StorageFull", FakeMatCloud.FullWords)), (run.Status, run.Message));
        Assert.Single(app.Cloud.Backups);
        Assert.DoesNotContain(app.Cloud.Requests, r => r.StartsWith("DELETE", StringComparison.Ordinal));
        AssertNoLeftovers(app);

        // said on the page of the backups, on the card and on the page of MatCloud, and as a point to do for administrators only
        foreach (var page in new[] { "/Settings/Backup", "/Settings/Connections", Page })
        {
            Assert.Contains(FakeMatCloud.FullWords, await admin.AssertPageAsync(page), StringComparison.Ordinal);
        }

        var todo = Assert.Single(await TodosAsync(app, company.Id, admin: true), t => t.Key == CloudBackupTodos.Key);
        Assert.Equal((Text.In("de", "backup.Todo.CloudFailed"), "/Settings/Backup"), (todo.Title, todo.ActionHref));
        Assert.DoesNotContain(await TodosAsync(app, company.Id, admin: false), t => t.Key == CloudBackupTodos.Key);

        // space again: the run cleans up as usual, and every trace of the failure goes
        app.Cloud.StorageFull = false;
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(BackupRunStatus.Ok, (await app.RunAsync(plan)).Status);
        Assert.Single(app.Cloud.Backups);
        foreach (var page in new[] { "/Settings/Connections", Page })
        {
            Assert.DoesNotContain(FakeMatCloud.FullWords, await admin.AssertPageAsync(page), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("backup-cloud-failed", await admin.AssertPageAsync("/Settings/Backup"), StringComparison.Ordinal);
        Assert.DoesNotContain(await TodosAsync(app, company.Id, admin: true), t => t.Key == CloudBackupTodos.Key);
    }

    [DatabaseFact]
    public async Task An_interrupted_upload_leaves_no_temporary_file_and_deletes_nothing()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        var plan = await PlanAsync(app, new BackupPlanInput { Name = "Nachts", Retention = new BackupRetentionRules(1, 0, 0, 0) });
        Assert.Equal(BackupRunStatus.Ok, (await app.RunAsync(plan)).Status);
        var kept = Assert.Single(app.Cloud.Backups);

        // the line breaks in the middle
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cloud.BreaksUploads = true;
        var broken = await app.RunAsync(plan);
        Assert.Equal((BackupRunStatus.Failed, Text.In("de", "connections.MatCloud.Unreachable", "cloud.test")), (broken.Status, broken.Message));
        app.Cloud.BreaksUploads = false;
        Assert.Equal(kept.Id, Assert.Single(app.Cloud.Backups).Id);
        AssertNoLeftovers(app);

        // the application stops in the middle: the run says so, and the plan is still due
        app.Clock.SetUtcNow(new DateTimeOffset(plan.NextRunAt!.Value, TimeSpan.Zero) + TimeSpan.FromMinutes(1));
        using var stop = new CancellationTokenSource();
        app.Cloud.Uploading = async ct =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IBackups>().RunDueAsync(stop.Token)));
        app.Cloud.Uploading = null;
        var runs = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RunsAsync(new Contracts.Lists.PageQuery()));
        Assert.Equal((BackupRunStatus.Failed, Text.In("de", "backup.Run.Interrupted")), (runs.Items[0].Status, runs.Items[0].Message));
        Assert.Equal(kept.Id, Assert.Single(app.Cloud.Backups).Id);
        Assert.DoesNotContain(app.Cloud.Requests, r => r.StartsWith("DELETE", StringComparison.Ordinal));
        AssertNoLeftovers(app);

        // after the start it runs by itself
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IBackups>().RunDueAsync());
        Assert.NotEqual(kept.Id, Assert.Single(app.Cloud.Backups).Id);
    }

    [DatabaseFact]
    public async Task A_run_goes_on_when_the_person_leaves_the_page()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        var plan = await PlanAsync(app);
        using var left = new CancellationTokenSource();
        app.Cloud.Uploading = _ => left.CancelAsync();

        var run = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RunNowAsync(plan.Id, left.Token));

        Assert.True(left.IsCancellationRequested);
        Assert.Equal(BackupRunStatus.Ok, run.Status);
        Assert.Single(app.Cloud.Backups);
    }

    [DatabaseFact]
    public async Task A_download_that_differs_is_no_backup()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        var target = await TargetAsync(app);
        app.Cloud.Put("matbiz-nachts-20260101-023000.mbbackup.enc", [1, 2, 3], sha256: new string('0', 64));

        var file = Assert.Single(await FilesAsync(app, target.Id));
        var refused = await Assert.ThrowsAsync<BizException>(() => StageAsync(app, target.Id, file.Key, Password));

        Assert.Equal(BackupErrors.TargetUnreachable, refused.Code);
        Assert.Contains(Text.In("de", "backup.Cloud.Differs"), string.Join(' ', refused.Args), StringComparison.Ordinal);
        AssertNoLeftovers(app);
    }

    [DatabaseFact]
    public async Task A_backup_above_two_gigabytes_is_refused_before_MatCloud_is_asked()
    {
        await using var app = new CloudFactory();
        await app.ConnectedAsync();
        app.Cloud.Requests.Clear();

        var refused = await Assert.ThrowsAsync<BackupStoreException>(() => StoreAsync(app, s => s.WriteAsync("matbiz-nachts-20260101-023000.mbbackup.enc", new Huge())));

        Assert.Contains("NAS", refused.Message, StringComparison.Ordinal);
        Assert.Empty(app.Cloud.Requests);
    }

    [DatabaseFact]
    public async Task A_copy_that_took_the_connection_over_backs_up_only_when_somebody_says_so()
    {
        // the original: connected, with a plan that is on; its backup holds the key ring and the connection
        await using var original = new CloudFactory();
        await original.ConnectedAsync();
        var plan = await PlanAsync(original);
        Assert.True(plan.IsEnabled);
        var backup = await original.DownloadAsync();

        // the copy: a fresh installation without a connection of its own gets the backup
        await using var copy = new CloudFactory();
        var result = await copy.RestoreAsync(backup);

        Assert.True(File.Exists(copy.FilePath));
        Assert.Contains(Text.In("de", "backup.Restore.CloudPlansOff"), result.Notes);
        var stopped = Assert.Single(await copy.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync()));
        Assert.Equal((plan.Id, false, (DateTime?)null), (stopped.Id, stopped.IsEnabled, stopped.NextRunAt));

        // nothing runs by itself, days later
        copy.Clock.Advance(TimeSpan.FromDays(3));
        await copy.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IBackups>().RunDueAsync());
        Assert.Empty(copy.Cloud.Requests);

        // the plan of the original is as it was
        Assert.True(Assert.Single(await original.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync())).IsEnabled);
    }

    [DatabaseFact]
    public async Task Without_a_connection_MatCloud_is_no_kind_of_target_and_a_stored_one_stays()
    {
        await using var app = new CloudFactory();
        var admin = await app.FreshAsync();
        const string edit = "/Settings/Backup/Targets/Edit";
        Assert.DoesNotContain("value=\"MatCloud\"", await admin.AssertPageAsync(edit), StringComparison.Ordinal);
        Assert.Equal("backup.Error.KindUnknown", (await Assert.ThrowsAsync<BizException>(() => TargetAsync(app))).TextKey);

        // the button on the page of MatCloud without a connection: back there with the reason, nothing made
        using (var nothing = await admin.PostFormAsync("/Settings/Backup/Plans/Edit", new Dictionary<string, string>(), "/Settings/Backup/Plans/Edit?handler=Cloud"))
        {
            Assert.Equal(HttpStatusCode.Redirect, nothing.StatusCode);
            Assert.Equal(Page, nothing.Headers.Location!.OriginalString);
        }

        await app.ConnectedAsync();
        Assert.Contains("value=\"MatCloud\"", await admin.AssertPageAsync(edit), StringComparison.Ordinal);

        // connected: the button makes the target once and opens a new plan with it
        Assert.Contains("id=\"cloud-backup-setup\"", await admin.AssertPageAsync(Page), StringComparison.Ordinal);
        for (var i = 0; i < 2; i++)
        {
            using var made = await admin.PostFormAsync("/Settings/Backup/Plans/Edit", new Dictionary<string, string>(), "/Settings/Backup/Plans/Edit?handler=Cloud");
            Assert.StartsWith("/Settings/Backup/Plans/Edit?TargetId=", made.Headers.Location!.OriginalString, StringComparison.Ordinal);
            Assert.Contains(Text.In("de", "backup.Plans.CloudHint", 10), await admin.AssertPageAsync(made.Headers.Location.OriginalString), StringComparison.Ordinal);
        }

        var target = Assert.Single(await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().ListAsync()));
        Assert.Equal(("MatCloud", BackupTargetKind.MatCloud), (target.Name, target.Kind));
        var plan = await SaveAsync(app, null, new BackupPlanInput { Name = "Nachts", TargetId = target.Id, Passphrase = Password });
        Assert.Contains("id=\"cloud-backup-plan\"", await admin.AssertPageAsync(Page), StringComparison.Ordinal);

        // disconnected again: the target can still be renamed, a run says what is missing
        await app.CloudAsync(c => c.DisconnectAsync());
        Assert.Contains("value=\"MatCloud\"", await admin.AssertPageAsync(edit + "?id=" + target.Id), StringComparison.Ordinal);
        await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(target.Id, new BackupTargetInput { Name = "Cloud", Kind = BackupTargetKind.MatCloud }, null));
        var run = await app.RunAsync(plan);
        Assert.Equal((BackupRunStatus.Failed, Text.In("de", "mail.Cloud.NotConnected")), (run.Status, run.Message));
    }

    [DatabaseFact]
    public async Task Neither_the_password_nor_the_key_nor_a_readable_backup_gets_out()
    {
        await using var app = new CloudFactory();
        var admin = await app.ConnectedAsync();
        var plan = await PlanAsync(app);
        Assert.Equal(BackupRunStatus.Ok, (await app.RunAsync(plan)).Status);
        var file = Assert.Single(await FilesAsync(app, plan.TargetId));
        await Assert.ThrowsAsync<BizException>(() => StageAsync(app, plan.TargetId, file.Key, Password + "x"));

        // a MatCloud that sends the key back with every refusal
        app.Cloud.Answer = _ => FakeMatCloud.Refusal(HttpStatusCode.InsufficientStorage, "kaputt: " + FakeMatCloud.Token);
        var run = await app.RunAsync(plan);
        Assert.Contains("kaputt: ***", run.Message, StringComparison.Ordinal);
        var check = await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().CheckAsync(plan.TargetId));
        var seen = new List<string> { run.Message!, check.Message };
        foreach (var page in new[]
                 {
                     "/Settings/Backup", "/Settings/Backup/Targets", "/Settings/Backup/Plans", "/Settings/Backup/Plans/Edit?id=" + plan.Id,
                     "/Settings/Backup/Restore?targetId=" + plan.TargetId, "/Settings/Connections", Page, "/Settings/Audit",
                 })
        {
            seen.Add(await admin.TextAsync(page));
        }

        foreach (var secret in new[] { Password, FakeMatCloud.Token })
        {
            Assert.All(seen, text => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
            Assert.DoesNotContain(await app.EveryRowAsync(), r => r.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(app.Log.Lines, l => l.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(app.Cloud.Requests.Concat(app.Cloud.Uploads), r => r.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_key_is_the_name_and_the_id_and_a_plain_name_stays_one()
    {
        Assert.Equal("a.mbbackup?bk_1", BackupNames.KeyOf("a.mbbackup", "bk_1"));
        Assert.Equal(("a.mbbackup", "bk_1"), BackupNames.SplitKey("a.mbbackup?bk_1"));
        Assert.Equal(("a.mbbackup", null), BackupNames.SplitKey(BackupNames.KeyOf("a.mbbackup", null)));
        Assert.Equal((string.Empty, null), BackupNames.SplitKey(null));
    }

    /// <summary>No file of a run, a download or a restore is left in the temporary folder.</summary>
    private static void AssertNoLeftovers(BizFactory app)
    {
        var temp = app.Services.GetRequiredService<BackupPaths>().Temp;
        Assert.Empty(Directory.GetFiles(temp).Select(Path.GetFileName));
    }

    private static Task<BackupTargetDto> TargetAsync(BizFactory app) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(null, new BackupTargetInput { Name = "MatCloud", Kind = BackupTargetKind.MatCloud }, null));

    private static Task<BackupPlanDto> SaveAsync(BizFactory app, Guid? id, BackupPlanInput input) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().SaveAsync(id, input, null));

    /// <summary>A plan to MatCloud with a password.</summary>
    private static async Task<BackupPlanDto> PlanAsync(BizFactory app, BackupPlanInput? input = null) =>
        await app.PlanAsync(await TargetAsync(app), (input ?? new BackupPlanInput { Name = "Nachts" }) with { Passphrase = Password });

    private static Task<IReadOnlyList<BackupFileDto>> FilesAsync(BizFactory app, Guid target) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackups>().ListFilesAsync(target));

    private static Task<StagedBackupDto> StageAsync(BizFactory app, Guid target, string key, string? passphrase) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StageFromTargetAsync(target, key, passphrase));

    private static Task<bool> StoreAsync(BizFactory app, Func<MatCloudBackupStore, Task> action) => app.AdminAsync(async sp =>
    {
        await action(new MatCloudBackupStore(sp.GetRequiredService<ICloudAccount>(), sp.GetRequiredService<BackupPaths>()));
        return true;
    });

    private static async Task<IReadOnlyList<TodoDto>> TodosAsync(BizFactory app, long company, bool admin) =>
        (await app.AsAsync(
            admin ? TestActors.Admin(company) : TestActors.Person(company), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items;

    /// <summary>A stream that says it has more than two gigabytes and begins like an encrypted backup.</summary>
    private sealed class Huge : MemoryStream
    {
        public Huge()
            : base([.. "NPBENC1\n"u8, .. new byte[100]])
        {
        }

        public override long Length => MatCloudBackupStore.MaxBytes + 1;
    }
}
