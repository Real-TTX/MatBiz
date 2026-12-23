using System.Security.Cryptography;
using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Client;
using MatBiz.Host.Backup;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Data;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Backup;

/// <summary>
/// Backup and restore against PostgreSQL (the names as in MatBill's <c>BackupIntegrationTests</c>, and what K-19 adds). Every test that restores
/// has an app and a database of its own: a restore replaces everything.
/// </summary>
public sealed class BackupIntegrationTests
{
    [DatabaseFact]
    public async Task A_plan_writes_to_its_target_and_removes_the_backups_it_no_longer_keeps()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var target = await app.LocalTargetAsync(folder);
            var plan = await app.PlanAsync(target, new BackupPlanInput { Name = "Stündlich", Retention = new BackupRetentionRules(2, 0, 0, 0) });

            var names = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                var run = await app.RunAsync(plan);
                Assert.Equal(BackupRunStatus.Ok, run.Status);
                Assert.True(run.Size > 0);
                names.Add(run.FileName!);
                app.Clock.Advance(TimeSpan.FromHours(1));
            }

            // the newest two stay, the oldest is gone; the third run says so
            var files = Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(names.Skip(1).Order(StringComparer.Ordinal), files);
            var runs = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RunsAsync(new Contracts.Lists.PageQuery()));
            Assert.Equal(3, runs.Total);
            Assert.NotNull(runs.Items[0].Message);
            Assert.Equal(plan.Id, runs.Items[0].PlanId);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_plan_never_deletes_the_backups_of_another_one()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var target = await app.LocalTargetAsync(folder);
            var input = new BackupPlanInput { Name = "Büro", Retention = new BackupRetentionRules(1, 0, 0, 0) };
            var first = await app.PlanAsync(target, input);

            // a name that gives the same file name is refused, for a new plan and for one that is there, whatever the target is
            var other = await app.LocalTargetAsync(folder + "-2", "Anderer Ordner");
            var second = await app.PlanAsync(other, input with { Name = "Werkstatt" });
            foreach (var id in new Guid?[] { null, second.Id })
            {
                var refused = await Assert.ThrowsAsync<BizException>(() =>
                    app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().SaveAsync(id, input with { Name = "Bäro", TargetId = other.Id }, null)));
                Assert.Equal((BackupErrors.Invalid, "backup.Error.NameTaken", "Name"), (refused.Code, refused.TextKey, refused.Field));
            }

            // renamed: the new plan with the old name leaves the old backups alone, and so does the renamed one the new plan's
            var old = (await app.RunAsync(first)).FileName;
            await app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().SaveAsync(first.Id, input with { Name = "Alt", TargetId = target.Id }, null));
            await app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().SaveAsync(second.Id, input with { TargetId = target.Id }, null));

            // and a file from before the names had the plan in them: only the one the runs know as this plan's may go
            var known = BackupNames.Make("Büro", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), encrypted: false);
            var unknown = BackupNames.Make("Büro", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), encrypted: false);
            foreach (var name in new[] { known, unknown })
            {
                await File.WriteAllTextAsync(Path.Combine(folder, name), "alt");
                File.SetLastWriteTimeUtc(Path.Combine(folder, name), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }

            await app.AdminAsync(async sp =>
            {
                var db = sp.GetRequiredService<HostDbContext>();
                var planId = await db.BackupPlan.Where(p => p.AppId == second.Id).Select(p => p.Id).SingleAsync();
                db.BackupRun.Add(new BackupRun { PlanId = planId, PlanName = "Werkstatt", TargetName = "Ordner", FileName = known, Status = BackupRunStatus.Ok, StartedAt = app.Clock.GetUtcNow().UtcDateTime });
                return await db.SaveChangesAsync();
            });
            app.Clock.Advance(TimeSpan.FromHours(1));
            var run = await app.RunAsync(second);
            Assert.Equal((BackupRunStatus.Ok, Text.In("de", "backup.Run.Removed", 1)), (run.Status, run.Message));
            Assert.Equal(new[] { old, unknown, run.FileName }.Order(StringComparer.Ordinal), Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

            // under its new name the first one still finds its own
            app.Clock.Advance(TimeSpan.FromHours(1));
            var last = (await app.RunAsync(first)).FileName;
            Assert.StartsWith("matbiz-alt_", last, StringComparison.Ordinal);
            Assert.Equal(new[] { last, unknown, run.FileName }.Order(StringComparer.Ordinal), Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_copy_of_a_backup_set_aside_in_the_folder_stays_and_takes_no_place()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var plan = await app.PlanAsync(await app.LocalTargetAsync(folder), new BackupPlanInput { Name = "Nachts", Retention = new BackupRetentionRules(2, 0, 0, 0) });
            var first = (await app.RunAsync(plan)).FileName!;
            var stem = first[..^BackupNames.Extension.Length];
            string[] aside = [stem + " - Kopie.mbbackup", stem + " (1).mbbackup", stem + "-vor-umzug.mbbackup"];
            foreach (var name in aside)
            {
                File.Copy(Path.Combine(folder, first), Path.Combine(folder, name));
            }

            var made = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                app.Clock.Advance(TimeSpan.FromDays(1));
                made.Add((await app.RunAsync(plan)).FileName!);
            }

            Assert.Equal(made.Skip(1).Concat(aside).Order(StringComparer.Ordinal), Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_temporary_folder_that_cannot_be_opened_fails_the_run_where_people_see_it()
    {
        var file = Path.GetTempFileName();
        var folder = BackupKit.NewFolder();
        try
        {
            await using var app = BizFactory.With(services => services.AddSingleton(new BackupOptions { TempDirectory = Path.Combine(file, "tmp") }));
            var plan = await app.PlanAsync(await app.LocalTargetAsync(folder));
            app.Clock.SetUtcNow(new DateTimeOffset(plan.NextRunAt!.Value, TimeSpan.Zero) + TimeSpan.FromMinutes(1));

            await RunDueAsync(app);

            var status = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StatusAsync());
            Assert.Equal((BackupRunStatus.Failed, plan.Name), (status.LastFailed!.Status, status.LastFailed.PlanName));
            Assert.False(string.IsNullOrWhiteSpace(status.LastFailed.Message));
            var stored = Assert.Single(await app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync()));
            Assert.Equal(app.Clock.GetUtcNow().UtcDateTime.AddMinutes(15), stored.NextRunAt);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [DatabaseFact]
    public async Task A_restored_copy_on_another_server_leaves_the_backups_of_the_original_alone()
    {
        var folder = BackupKit.NewFolder();
        try
        {
            // the original: one plan that is on, to a folder both servers see, with room for one backup; and one that is off
            await using var original = new BizFactory();
            var target = await original.LocalTargetAsync(folder);
            var plan = await original.PlanAsync(target, new BackupPlanInput { Name = "Nachts", Retention = new BackupRetentionRules(1, 0, 0, 0) });
            await original.PlanAsync(target, new BackupPlanInput { Name = "Aus", IsEnabled = false });
            var file = (await original.RunAsync(plan)).FileName!;
            var backup = await File.ReadAllBytesAsync(Path.Combine(folder, file));

            // the copy, twice: its plans are off and it says so, the folder stays as it is
            await using var copy = new BizFactory();
            foreach (var settings in new[] { false, true })
            {
                var result = await copy.RestoreAsync(backup, options: new RestoreOptions(Settings: settings));
                Assert.Contains(Text.In("de", "backup.Restore.PlansOff"), result.Notes);
                Assert.All(await PlansAsync(copy), p => Assert.Equal((false, (DateTime?)null), (p.IsEnabled, p.NextRunAt)));
                copy.Clock.Advance(TimeSpan.FromDays(3));
                await RunDueAsync(copy);
                Assert.Equal([file], Directory.GetFiles(folder).Select(Path.GetFileName));
            }

            // the same server after a failure: its plan was on here and runs on, the other one stays off
            var same = await original.RestoreAsync(backup);
            Assert.DoesNotContain(Text.In("de", "backup.Restore.PlansOff"), same.Notes);
            Assert.Equal([("Aus", false), ("Nachts", true)], (await PlansAsync(original)).Select(p => (p.Name, p.IsEnabled)).Order());
            original.Clock.Advance(TimeSpan.FromDays(3));
            await RunDueAsync(original);
            Assert.NotEqual(file, Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        static Task<IReadOnlyList<BackupPlanDto>> PlansAsync(BizFactory app) => app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync());
    }

    [DatabaseFact]
    public async Task A_run_that_was_cut_off_failed_and_a_restore_brings_none_back()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var plan = await app.PlanAsync(await app.LocalTargetAsync(folder));
            var file = (await app.RunAsync(plan)).FileName!;

            // as a killed process leaves it
            await app.AdminAsync(async sp =>
            {
                var db = sp.GetRequiredService<HostDbContext>();
                db.BackupRun.Add(new BackupRun { PlanName = "Nachts", TargetName = "Ordner", StartedAt = app.Clock.GetUtcNow().UtcDateTime.AddMinutes(1), Manual = true });
                return await db.SaveChangesAsync();
            });
            app.Clock.Advance(TimeSpan.FromMinutes(5));
            await RunDueAsync(app);
            var status = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StatusAsync());
            Assert.Equal(
                (BackupRunStatus.Failed, Text.In("de", "backup.Run.Interrupted"), app.Clock.GetUtcNow().UtcDateTime),
                (status.LastFailed!.Status, status.LastFailed.Message, status.LastFailed.FinishedAt));

            // the backup of the plan holds its own run as running: after the restore it is neither running nor failed
            await app.RestoreAsync(await File.ReadAllBytesAsync(Path.Combine(folder, file)));
            await RunDueAsync(app);
            var runs = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RunsAsync(new Contracts.Lists.PageQuery()));
            Assert.Empty(runs.Items);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_restore_nobody_went_on_with_leaves_no_readable_backup()
    {
        await using var app = new BizFactory();
        var temp = app.Services.GetRequiredService<BackupPaths>().Temp;
        var staged = await app.StageAsync(await app.DownloadAsync(passphrase: "Satz-4711"), "Satz-4711");
        var file = Assert.Single(Directory.GetFiles(temp));
        await RunDueAsync(app);
        Assert.True(File.Exists(file));

        // hours later, without a plan and without anybody choosing a backup again
        File.SetLastWriteTimeUtc(file, app.Clock.GetUtcNow().UtcDateTime.AddHours(-7));
        await RunDueAsync(app);

        Assert.Empty(Directory.GetFiles(temp));
        Assert.Null(await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StagedAsync(staged.Token)));
    }

    [DatabaseFact]
    public async Task Bytes_that_are_on_the_disk_already_are_not_copied_again_and_a_full_disk_is_told()
    {
        await using var app = new BizFactory();
        var temp = app.Services.GetRequiredService<BackupPaths>().Temp;
        var backup = await app.DownloadAsync(passphrase: "Satz-4711");
        Task<StagedBackupDto> StageAsync(Stream stream) => app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StageAsync(stream, "Satz-4711"));

        var raw = 0;
        void Look() => raw += Directory.GetFiles(temp, "mb-raw-*").Length;
        Assert.NotNull(await StageAsync(new Watched(backup, seekable: true, Look)));
        Assert.Equal(0, raw);

        // bytes that come only once (a share) are kept first
        Assert.NotNull(await StageAsync(new Watched(backup, seekable: false, Look)));
        Assert.True(raw > 0);

        foreach (var file in Directory.GetFiles(temp))
        {
            File.Delete(file);
        }

        foreach (var seekable in new[] { true, false })
        {
            var full = await Assert.ThrowsAsync<BizException>(() => StageAsync(new Watched(backup, seekable, () => throw new IOException("There is not enough space on the disk."))));
            Assert.Equal((BackupErrors.Invalid, "backup.Error.NotStaged"), (full.Code, full.TextKey));
            Assert.Empty(Directory.GetFiles(temp));
        }
    }

    [DatabaseFact]
    public async Task A_plan_that_is_due_and_was_switched_off_meanwhile_does_not_run()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var target = await app.LocalTargetAsync(folder);
            var first = await app.PlanAsync(target, new BackupPlanInput { Name = "Eins" });
            var second = await app.PlanAsync(target, new BackupPlanInput { Name = "Zwei" });
            app.Clock.SetUtcNow(new DateTimeOffset(first.NextRunAt!.Value, TimeSpan.Zero) + TimeSpan.FromMinutes(1));

            // while the first one runs, the second is switched off
            await app.AsAsync(TestActors.System(null), async sp =>
            {
                var db = sp.GetRequiredService<HostDbContext>();
                db.SavedChanges += (_, _) =>
                {
                    // the start of the first run is written: the plans were read by now
                    using var scope = app.Services.CreateScope();
                    scope.ServiceProvider.GetRequiredService<HostDbContext>().Database.ExecuteSqlRaw(
                        "UPDATE host.\"BackupPlan\" SET \"IsEnabled\" = false, \"Revision\" = \"Revision\" + 1 WHERE \"AppId\" = {0}", second.Id);
                };
                await sp.GetRequiredService<IBackups>().RunDueAsync();
                return true;
            });

            var file = Assert.Single(Directory.GetFiles(folder));
            Assert.True(BackupNames.IsOf(Path.GetFileName(file), first.Id));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_plan_that_is_due_runs_by_itself_and_is_planned_again()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            // the clock starts on Monday 2026-06-15, 10:00 in Berlin: the plan runs at 02:30 in Berlin, that is 00:30 UTC
            var target = await app.LocalTargetAsync(folder);
            var plan = await app.PlanAsync(target, new BackupPlanInput { Name = "Nachts", Timing = BackupTiming.Default with { TimeOfDay = new TimeOnly(2, 30) } });
            Assert.Equal(new DateTime(2026, 6, 16, 0, 30, 0, DateTimeKind.Utc), plan.NextRunAt);

            // not due yet: nothing happens
            await RunDueAsync(app);
            Assert.Empty(Directory.Exists(folder) ? Directory.GetFiles(folder) : []);

            app.Clock.SetUtcNow(new DateTimeOffset(2026, 6, 16, 0, 31, 0, TimeSpan.Zero));
            await RunDueAsync(app);

            var file = Assert.Single(Directory.GetFiles(folder));
            Assert.Equal(BackupNames.Make("Nachts", new DateTime(2026, 6, 16, 0, 31, 0, DateTimeKind.Utc), encrypted: false, plan.Id), Path.GetFileName(file));
            var status = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StatusAsync());
            Assert.False(status.LastOk!.Manual);
            Assert.Equal(new DateTime(2026, 6, 17, 0, 30, 0, DateTimeKind.Utc), status.NextRun);

            // a second look in the same minute does not run it again
            await RunDueAsync(app);
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_restore_brings_back_data_and_files_and_the_numbers_go_on()
    {
        await using var app = new BizFactory();
        var before = await app.CreateCompanyAsync("Vorher GmbH");
        var stored = Path.Combine(app.DataDirectory, "files", before.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "2026", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
        await File.WriteAllTextAsync(stored, "Rechnung 1");
        var backup = await app.DownloadAsync();

        // afterwards: a company more, the file gone
        var after = await app.CreateCompanyAsync("Nachher GmbH");
        File.Delete(stored);

        var result = await app.RestoreAsync(backup);

        Assert.Equal(1, await app.CompaniesAsync("Vorher GmbH"));
        Assert.Equal(0, await app.CompaniesAsync("Nachher GmbH"));
        Assert.Equal("Rechnung 1", await File.ReadAllTextAsync(stored));
        Assert.Equal(1, result.Files);
        Assert.True(result.Tables > 10);
        Assert.True(result.Rows > 0);

        // the numbers go on after the highest restored one: a new company takes a new key, no key is used twice
        var next = await app.CreateCompanyAsync("Danach GmbH");
        Assert.True(next.Id > before.Id);
        Assert.Equal(after.Id, next.Id);
        Assert.Equal(1, await app.CompaniesAsync("Danach GmbH"));
    }

    [DatabaseFact]
    public async Task A_backup_from_a_newer_version_or_a_damaged_file_is_refused_and_changes_nothing()
    {
        await using var app = new BizFactory();
        await app.CreateCompanyAsync("Bleibt GmbH");
        var backup = await app.DownloadAsync(BackupScope.Database);
        await app.CreateCompanyAsync("Bleibt auch GmbH");

        var newer = BackupKit.WithManifest(backup, m => m["migrations"]!["kernel"] = "99991231235959_Future");
        Assert.Equal(BackupErrors.NewerVersion, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(newer))).Code);

        var newerFormat = BackupKit.WithManifest(backup, m => m["format"] = 3);
        Assert.Equal(BackupErrors.NewerVersion, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(newerFormat))).Code);

        // generation 2 wrote format 1: refused
        var older = BackupKit.WithManifest(backup, m => m["format"] = 1);
        Assert.Equal(BackupErrors.Invalid, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(older))).Code);

        Assert.Equal(BackupErrors.Invalid, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(RandomNumberGenerator.GetBytes(4000)))).Code);
        Assert.Equal(BackupErrors.Invalid, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(backup[..(backup.Length / 2)]))).Code);

        var encrypted = await app.DownloadAsync(BackupScope.Database, "Richtig-1");
        Assert.Equal(BackupErrors.WrongPassphrase, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(encrypted, "Falsch-1"))).Code);
        Assert.Equal(BackupErrors.WrongPassphrase, (await Assert.ThrowsAsync<BizException>(() => app.StageAsync(encrypted))).Code);

        // a table of the backup whose column this version does not have: nothing changes (one transaction)
        var unknownColumn = BackupKit.WithManifest(backup, m =>
        {
            var company = m["tables"]!.AsArray().First(t => (string?)t!["schema"] == "kernel" && (string?)t["name"] == "Company")!;
            company["columns"]!.AsArray().Add("Gone");
        });
        var refused = await Assert.ThrowsAsync<BizException>(() => app.RestoreAsync(unknownColumn));
        Assert.Equal(BackupErrors.Invalid, refused.Code);

        Assert.Equal(1, await app.CompaniesAsync("Bleibt GmbH"));
        Assert.Equal(1, await app.CompaniesAsync("Bleibt auch GmbH"));
        Assert.Equal(0, await app.CountAsync("SELECT count(*) FROM host.\"BackupRun\""));
    }

    [DatabaseFact]
    public async Task Every_schema_in_the_database_is_in_the_backup()
    {
        // beta has a schema of its own and is off in every company
        await using var app = ModuleFactory.With(new AlphaModule(), new BetaModule());
        var company = await app.CreateCompanyAsync("Schemas GmbH");
        Assert.False(app.Modules.IsOn("beta", company.Id));
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var beta = sp.GetRequiredService<BetaDbContext>();
            beta.Thing.Add(new Thing { Title = "Aus dem ausgeschalteten Modul", Body = "b" });
            await beta.SaveChangesAsync();
        });

        var backup = await app.DownloadAsync(BackupScope.Database);
        var manifest = BackupKit.Manifest(backup);
        var inBackup = manifest["tables"]!.AsArray().Select(t => $"{t!["schema"]}.{t["name"]}").ToHashSet(StringComparer.Ordinal);
        var inDatabase = (await app.TablesAsync()).Select(t => $"{t.Schema}.{t.Table}").ToList();
        Assert.All(inDatabase, t => Assert.Contains(t, inBackup));
        Assert.Contains("beta.Thing", inBackup);
        Assert.Contains("sample.__EFMigrationsHistory", inBackup);
        foreach (var schema in new[] { "kernel", "host", "alpha", "beta", "sample" })
        {
            Assert.NotNull(manifest["migrations"]![schema]);
        }

        // afterwards the row goes and beta is switched on; the restore brings back the row and the state of the modules (the caches forget)
        await app.ScalarAsync("DELETE FROM beta.\"Thing\"");
        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.EnableAsync("beta", withRequirements: true));
        Assert.True(app.Modules.IsOn("beta", company.Id));

        await app.RestoreAsync(backup);

        Assert.Equal("Aus dem ausgeschalteten Modul", await app.ScalarAsync("SELECT \"Title\" FROM beta.\"Thing\""));
        Assert.False(app.Modules.IsOn("beta", company.Id));
        Assert.Superset(
            new HashSet<string> { "SettingsCache", "EventParties", "ModuleRegistry", "RightsCache", "SessionCache" },
            app.Services.GetServices<IDatabaseCache>().Select(c => c.GetType().Name).ToHashSet());
    }

    [DatabaseFact]
    public async Task After_a_restore_the_stream_of_changes_starts_anew_also_from_another_server()
    {
        await using var app = ModuleFactory.With(new AlphaModule(), new BetaModule());
        var company = await app.CreateCompanyAsync("Strom GmbH");
        var admin = TestActors.Admin(company.Id);
        Task<ChangesDto> ChangesAsync(string? since) => app.AsAsync(admin, sp => sp.GetRequiredService<IChangeFeed>().ReadAsync(since));
        var before = await ChangesAsync(null);
        Assert.NotEmpty(before.Changes);

        // the backup comes from a server whose transactions carry far higher numbers than those here
        await app.ScalarAsync("UPDATE kernel.\"ChangeLog\" SET \"Txid\" = '9000000000000'");
        Assert.Empty((await ChangesAsync(null)).Changes);
        var backup = await app.DownloadAsync(BackupScope.Database);

        await app.RestoreAsync(backup);

        // everything shows again, a cursor from before is no good any more, and what happens from now on comes
        var after = await ChangesAsync(before.Cursor);
        Assert.True(after.Full);
        Assert.Equal(before.Changes.Select(c => c.Id).Order(), after.Changes.Select(c => c.Id).Order());
        Assert.False((await ChangesAsync(after.Cursor)).Full);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync("beta", withRequirements: true));
        Assert.Contains((await ChangesAsync(null)).Changes, c => before.Changes.All(b => b.Id != c.Id || b.Revision != c.Revision));
    }

    [DatabaseFact]
    public async Task A_restore_first_writes_a_safety_copy()
    {
        await using var app = new BizFactory();
        var backup = await app.DownloadAsync(BackupScope.Database);
        await app.CreateCompanyAsync("Nur in der Sicherheitskopie GmbH");

        var result = await app.RestoreAsync(backup);

        Assert.NotNull(result.SafetyCopy);
        var copy = Path.Combine(app.DataDirectory, "backups", "safety", result.SafetyCopy!);
        Assert.True(File.Exists(copy));
        Assert.Equal(0, await app.CompaniesAsync("Nur in der Sicherheitskopie GmbH"));

        // the safety copy takes the restore back
        var copies = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().SafetyCopiesAsync());
        Assert.Equal(result.SafetyCopy, Assert.Single(copies).Name);
        var staged = await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StageSafetyCopyAsync(result.SafetyCopy!));
        await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RestoreAsync(staged.Token, new RestoreOptions()));
        Assert.Equal(1, await app.CompaniesAsync("Nur in der Sicherheitskopie GmbH"));
    }

    [DatabaseFact]
    public async Task Two_runs_never_overlap()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var target = await app.LocalTargetAsync(folder);
            var plan = await app.PlanAsync(target);
            var staged = await app.StageAsync(await app.DownloadAsync(BackupScope.Database));
            app.Clock.Advance(TimeSpan.FromDays(2));

            // while a run (or a restore) holds the gate, nothing else starts: not by hand, not by plan, not a restore
            using (app.Services.GetRequiredService<BackupLock>().TryEnter())
            {
                Assert.Equal(BackupErrors.Busy, (await Assert.ThrowsAsync<BizException>(() => app.RunAsync(plan))).Code);
                Assert.Equal(BackupErrors.Busy, (await Assert.ThrowsAsync<BizException>(() => app.DownloadAsync())).Code);
                Assert.Equal(BackupErrors.Busy, (await Assert.ThrowsAsync<BizException>(() =>
                    app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RestoreAsync(staged.Token, new RestoreOptions())))).Code);
                await RunDueAsync(app);
                Assert.True((await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StatusAsync())).IsBusy);
            }

            Assert.False(Directory.Exists(folder) && Directory.GetFiles(folder).Length > 0);
            Assert.Equal(0, await app.CountAsync("SELECT count(*) FROM host.\"BackupRun\""));

            // two at the same moment: one runs, the other is refused
            var both = await Task.WhenAll(TryRunAsync(app, plan), TryRunAsync(app, plan));
            Assert.Contains(BackupErrors.Busy, both);
            Assert.Contains("ok", both);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [DatabaseFact]
    public async Task The_key_ring_comes_back_and_secrets_stay_readable()
    {
        const string password = "Nas-Kennwort-7319";
        byte[] backup;
        string[] keysOfA;
        await using (var a = new BizFactory())
        {
            await a.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(
                null, new BackupTargetInput { Name = "NAS", Kind = BackupTargetKind.Smb, Host = "nas.invalid", Share = "Sicherung", UserName = "u", Password = password }, null));
            backup = await a.DownloadAsync(BackupScope.Database, "Schluessel-Satz");
            keysOfA = [.. Directory.GetFiles(Path.Combine(a.DataDirectory, "keys")).Select(Path.GetFileName)!];
        }

        // another installation with a key ring of its own
        await using var b = new BizFactory();
        await b.EnsureAdministratorAsync();
        var result = await b.RestoreAsync(backup, "Schluessel-Satz");
        Assert.Contains(MatBiz.Kernel.Texts.Text.T("backup.Restore.Restart"), result.Notes);

        var keysOfB = Directory.GetFiles(Path.Combine(b.DataDirectory, "keys")).Select(Path.GetFileName).ToList();
        Assert.All(keysOfA, k => Assert.Contains(k, keysOfB));

        // after a restart (a key ring read from the folder) the password stored by A can be read in B
        var stored = (string)(await b.ScalarAsync("SELECT \"PasswordProtected\" FROM host.\"BackupTarget\""))!;
        Assert.DoesNotContain(password, stored, StringComparison.Ordinal);
        var restarted = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(b.DataDirectory, "keys")), o => o.SetApplicationName("MatBiz"));
        Assert.Equal(password, restarted.CreateProtector(BackupSecrets.TargetPurpose).Unprotect(stored));
    }

    [DatabaseFact]
    public async Task No_password_or_passphrase_is_stored_or_written_in_the_clear()
    {
        const string password = "Pw-Klartext-4711";
        const string passphrase = "Satz-Klartext-0815";
        var log = new CapturedLog();
        await using var app = BizFactory.With(services => services.AddSingleton<ILoggerProvider>(log));
        var folder = BackupKit.NewFolder();
        try
        {
            await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(
                null, new BackupTargetInput { Name = "NAS", Kind = BackupTargetKind.Smb, Host = "nas.invalid", Share = "Sicherung", UserName = "u", Password = password }, null));
            var target = await app.LocalTargetAsync(folder);
            var plan = await app.PlanAsync(target, new BackupPlanInput { Name = "Geheim", Passphrase = passphrase });
            Assert.True(plan.Encrypted);
            Assert.Equal(BackupRunStatus.Ok, (await app.RunAsync(plan)).Status);

            // a run that fails is logged: its message carries no secret either
            var nas = (await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().ListAsync())).Single(t => t.Name == "NAS");
            var failing = await app.PlanAsync(nas, new BackupPlanInput { Name = "Auf das NAS", Passphrase = passphrase });
            Assert.Equal(BackupRunStatus.Failed, (await app.RunAsync(failing)).Status);
            await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().CheckAsync(nas.Id));

            var plain = await app.DownloadAsync(BackupScope.Database);
            var rows = await app.EveryRowAsync();

            string[] secrets = [password, passphrase];
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(rows, r => r.Contains(secret, StringComparison.Ordinal));
                Assert.DoesNotContain(log.Lines, l => l.Contains(secret, StringComparison.Ordinal));

                // the archive holds the database (binary COPY), the manifest and the key ring: none of them the secret in the clear
                Assert.False(Contains(plain, Encoding.UTF8.GetBytes(secret)), secret + " in the backup");
                Assert.DoesNotContain(secret, BackupKit.Manifest(plain).ToJsonString(), StringComparison.Ordinal);
            }

            Assert.Contains(rows, r => r.StartsWith("kernel.AuditLog", StringComparison.Ordinal) && r.Contains("BackupTarget", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static Task RunDueAsync(BizFactory app) =>
        app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IBackups>().RunDueAsync());

    private static async Task<string> TryRunAsync(BizFactory app, BackupPlanDto plan)
    {
        await Task.Yield();
        try
        {
            return (await app.RunAsync(plan)).Status == BackupRunStatus.Ok ? "ok" : "failed";
        }
        catch (BizException ex)
        {
            return ex.Code;
        }
    }

    /// <summary>Whether <paramref name="haystack"/> holds <paramref name="needle"/>; the zip is stored compressed, so its entries are read too.</summary>
    private static bool Contains(byte[] haystack, byte[] needle)
    {
        if (haystack.AsSpan().IndexOf(needle) >= 0)
        {
            return true;
        }

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(haystack), System.IO.Compression.ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var memory = new MemoryStream();
            using (var stream = entry.Open())
            {
                stream.CopyTo(memory);
            }

            if (memory.ToArray().AsSpan().IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A backup as a stream that calls <paramref name="reading"/> with every read.</summary>
    private sealed class Watched(byte[] backup, bool seekable, Action reading) : MemoryStream(backup)
    {
        public override bool CanSeek => seekable;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            reading();
            return base.ReadAsync(buffer, cancellationToken);
        }
    }
}
