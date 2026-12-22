using System.Net;
using System.Net.Http.Headers;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Backup;

/// <summary>The pages under <c>/Settings/Backup</c>: only for an administrator; a target, a plan, "Jetzt sichern", a download, a restore with its word.</summary>
public sealed class BackupPageTests
{
    private static readonly string[] Pages =
    [
        "/Settings/Backup", "/Settings/Backup/Targets", "/Settings/Backup/Targets/Edit", "/Settings/Backup/Plans", "/Settings/Backup/Plans/Edit",
        "/Settings/Backup/Restore", "/Settings/Backup/Restore/Confirm",
    ];

    [DatabaseFact]
    public async Task Who_is_no_administrator_gets_403()
    {
        await using var app = new BizFactory();
        await app.EnsureAdministratorAsync();
        var user = await app.LoginAsync((await app.CreateAccountAsync()).Email);
        var nobody = app.NewClient();
        foreach (var page in Pages)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await user.VisitAsync(page)).Status);
            Assert.Equal(HttpStatusCode.Redirect, (await nobody.VisitAsync(page)).Status);
        }

        using var post = await user.PostAsync(new Uri("/Settings/Backup?handler=Download", UriKind.Relative), new FormUrlEncodedContent([]));
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);

        var forbidden = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Member(42), sp => sp.GetRequiredService<IBackups>().StatusAsync()));
        Assert.Equal("forbidden", forbidden.Code);
    }

    [DatabaseFact]
    public async Task An_administrator_sets_up_a_target_and_a_plan_backs_up_downloads_and_restores()
    {
        await using var app = new BizFactory();
        await app.EnsureAdministratorAsync();
        var admin = await app.LoginAsync((await app.CreateAccountAsync(role: AccountRole.Admin)).Email);
        var folder = BackupKit.NewFolder();
        try
        {
            // the page "Settings" leads there
            Assert.Contains("href=\"/Settings/Backup\"", await admin.AssertPageAsync("/Settings"), StringComparison.Ordinal);
            foreach (var page in Pages.Where(p => !p.EndsWith("Confirm", StringComparison.Ordinal)))
            {
                await admin.AssertPageAsync(page);
            }

            // a target, saved and checked in one go
            using (var checkedTarget = await admin.PostFormAsync("/Settings/Backup/Targets/Edit", new Dictionary<string, string>
            {
                ["Name"] = "Ordner im Test", ["Kind"] = "Local", ["Path"] = folder,
            }, "/Settings/Backup/Targets/Edit?handler=Check"))
            {
                Assert.Equal(HttpStatusCode.OK, checkedTarget.StatusCode);
                var html = WebUtility.HtmlDecode(await checkedTarget.Content.ReadAsStringAsync());
                Assert.Contains("mat-alert--success", html, StringComparison.Ordinal);
                Assert.Contains(folder, html, StringComparison.Ordinal);
            }

            var target = Assert.Single(await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().ListAsync()));
            Assert.Contains("Ordner im Test", await admin.AssertPageAsync("/Settings/Backup/Targets"), StringComparison.Ordinal);

            // a target in the data folder is refused at its field
            using (var inData = await admin.PostFormAsync("/Settings/Backup/Targets/Edit", new Dictionary<string, string>
            {
                ["Name"] = "Falsch", ["Kind"] = "Local", ["Path"] = Path.Combine(app.DataDirectory, "files"),
            }))
            {
                Assert.Equal(HttpStatusCode.OK, inData.StatusCode);
                Assert.Contains(Text.In("de", "backup.Error.PathInData"), WebUtility.HtmlDecode(await inData.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            // a plan
            using (var plan = await admin.PostFormAsync("/Settings/Backup/Plans/Edit", new Dictionary<string, string>
            {
                ["Name"] = "Nachts", ["TargetId"] = target.Id.ToString("D"), ["Scope"] = "DatabaseAndFiles", ["Schedule"] = "Weekly", ["TimeOfDay"] = "03:15",
                ["DayOfWeek"] = "Saturday", ["IntervalHours"] = "6", ["DayOfMonth"] = "1", ["KeepLast"] = "5", ["KeepDaily"] = "0", ["KeepWeekly"] = "4",
                ["KeepMonthly"] = "0", ["IsEnabled"] = "true", ["Passphrase"] = string.Empty,
            }))
            {
                Assert.Equal(HttpStatusCode.Redirect, plan.StatusCode);
            }

            var stored = Assert.Single(await app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().ListAsync()));
            Assert.Equal((BackupScheduleKind.Weekly, DayOfWeek.Saturday, new TimeOnly(3, 15)), (stored.Timing.Kind, stored.Timing.DayOfWeek, stored.Timing.TimeOfDay));
            Assert.Contains(Text.In("de", "backup.Describe.Weekly", Text.In("de", "backup.Day.Saturday"), "03:15"), await admin.AssertPageAsync("/Settings/Backup/Plans"), StringComparison.Ordinal);
            Assert.Contains("plan-confidential", await admin.AssertPageAsync("/Settings/Backup/Plans/Edit?id=" + stored.Id), StringComparison.Ordinal);

            // "Jetzt sichern"
            using (var run = await admin.PostFormAsync("/Settings/Backup", new Dictionary<string, string> { ["planId"] = stored.Id.ToString("D") }, "/Settings/Backup?handler=Run"))
            {
                Assert.Equal(HttpStatusCode.Redirect, run.StatusCode);
            }

            Assert.Single(Directory.GetFiles(folder));
            Assert.Contains("mat-pill--ok", await admin.AssertPageAsync("/Settings/Backup"), StringComparison.Ordinal);

            // a download
            byte[] backup;
            using (var download = await admin.PostFormAsync("/Settings/Backup", new Dictionary<string, string> { ["Scope"] = "DatabaseAndFiles", ["Passphrase"] = string.Empty }, "/Settings/Backup?handler=Download"))
            {
                Assert.Equal(HttpStatusCode.OK, download.StatusCode);
                Assert.StartsWith("matbiz-download-", download.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);
                backup = await download.Content.ReadAsByteArrayAsync();
            }

            Assert.Equal("MatBiz", (string?)BackupKit.Manifest(backup)["app"]);
            await app.CreateCompanyAsync("Nach der Sicherung GmbH");

            // the upload leads to the confirmation
            string confirm;
            using (var upload = await PostFileAsync(admin, "/Settings/Backup/Restore", "/Settings/Backup/Restore?handler=Upload", backup))
            {
                Assert.Equal(HttpStatusCode.Redirect, upload.StatusCode);
                confirm = upload.Headers.Location!.OriginalString;
                Assert.StartsWith("/Settings/Backup/Restore/Confirm?token=", confirm, StringComparison.Ordinal);
            }

            var word = Text.In("de", "backup.Restore.Word");
            var shown = await admin.AssertPageAsync(confirm);
            Assert.Contains(word, shown, StringComparison.Ordinal);
            Assert.Contains("restore-manifest", shown, StringComparison.Ordinal);
            var token = confirm[(confirm.IndexOf('=', StringComparison.Ordinal) + 1)..];

            // without the word nothing happens
            using (var wrong = await admin.PostFormAsync(confirm, new Dictionary<string, string> { ["Token"] = token, ["Files"] = "true", ["Settings"] = "true", ["Confirmation"] = "wiederherstellen" }))
            {
                Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
                Assert.Contains(Text.In("de", "backup.Restore.WrongWord", word), WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            Assert.Equal(1, await app.CompaniesAsync("Nach der Sicherung GmbH"));
            Assert.False(Directory.Exists(Path.Combine(app.DataDirectory, "backups", "safety")));

            // with it the backup comes back, and everybody signs in again
            using (var done = await admin.PostFormAsync(confirm, new Dictionary<string, string> { ["Token"] = token, ["Files"] = "true", ["Settings"] = "true", ["Confirmation"] = word }))
            {
                Assert.Equal(HttpStatusCode.OK, done.StatusCode);
                var html = WebUtility.HtmlDecode(await done.Content.ReadAsStringAsync());
                Assert.Contains("restore-result", html, StringComparison.Ordinal);
                Assert.Contains(Text.In("de", "backup.Confirm.Done"), html, StringComparison.Ordinal);
            }

            Assert.Equal(0, await app.CompaniesAsync("Nach der Sicherung GmbH"));
            Assert.Single(Directory.GetFiles(Path.Combine(app.DataDirectory, "backups", "safety")));
            Assert.Equal(HttpStatusCode.Redirect, (await admin.VisitAsync("/Settings/Backup")).Status);

            // the staged file is gone: the confirmation cannot be sent twice
            var again = await app.LoginAsync((await app.CreateAccountAsync(role: AccountRole.Admin)).Email);
            Assert.Equal(HttpStatusCode.Redirect, (await again.VisitAsync(confirm)).Status);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [DatabaseFact]
    public async Task A_backup_at_a_target_is_chosen_and_an_encrypted_one_needs_its_password()
    {
        await using var app = new BizFactory();
        var folder = BackupKit.NewFolder();
        try
        {
            var target = await app.LocalTargetAsync(folder);
            var plan = await app.PlanAsync(target, new BackupPlanInput { Name = "Verschluesselt", Passphrase = "Satz-123", Scope = BackupScope.Database });
            var run = await app.RunAsync(plan);
            Assert.EndsWith(".mbbackup.enc", run.FileName, StringComparison.Ordinal);

            var admin = app.ClientAs(TestActors.Administrator());
            var list = await admin.AssertPageAsync("/Settings/Backup/Restore?targetId=" + target.Id);
            Assert.Contains(run.FileName!, list, StringComparison.Ordinal);

            var fields = new Dictionary<string, string> { ["targetId"] = target.Id.ToString("D"), ["name"] = run.FileName!, ["passphrase"] = "falsch" };
            using (var wrong = await admin.PostFormAsync("/Settings/Backup/Restore", fields, "/Settings/Backup/Restore?handler=Fetch"))
            {
                Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
                Assert.Contains(Text.In("de", "backup.Error.WrongPassphrase"), WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            fields["passphrase"] = "Satz-123";
            using var right = await admin.PostFormAsync("/Settings/Backup/Restore", fields, "/Settings/Backup/Restore?handler=Fetch");
            Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
            Assert.Contains(Text.In("de", "backup.Scope.Database"), await admin.AssertPageAsync(right.Headers.Location!.OriginalString), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(typeof(BackupTargetKind), "backup.Kind.")]
    [InlineData(typeof(BackupScope), "backup.Scope.")]
    [InlineData(typeof(BackupRunStatus), "backup.Status.")]
    [InlineData(typeof(BackupScheduleKind), "backup.Schedule.")]
    [InlineData(typeof(DayOfWeek), "backup.Day.")]
    public void Keys_built_at_run_time_exist(Type values, string prefix)
    {
        TextCatalog.AddSource(typeof(Program).Assembly);
        foreach (var name in Enum.GetNames(values))
        {
            foreach (var language in BizLanguages.Codes)
            {
                Assert.NotNull(TextCatalog.Find(prefix + name, language));
            }
        }
    }

    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string page, string url, byte[] bytes)
    {
        var token = await client.TokenAsync(page);
        using var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(string.Empty), "passphrase" },
        };
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", "matbiz-download.mbbackup");
        return await client.PostAsync(new Uri(url, UriKind.Relative), content);
    }
}
