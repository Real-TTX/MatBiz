using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tax.Data;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>What the review of S-03 found: findings nobody can heal, days no year has, files of closed months, and papers that arrive after their month.</summary>
[Collection(TaxCollection.Name)]
public sealed class PeriodReviewTests(TaxFactory app)
{
    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Nachpr\u00fcfung");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }

    // ------------------------------------------------------------------------------------------------------------- findings with a reason

    [DatabaseFact]
    public async Task A_gap_with_a_reason_no_longer_blocks_and_stays_visible_everywhere()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await JumpAsync(admin, 5);
        var after = await app.InvoiceOnAsync(admin, contact, InMay(6), 300m);
        Assert.Equal("check_open", await CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));
        var item = Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers).Items);
        Assert.Equal((after.Id, "gap"), (item.Confirm!.DocumentId, item.Confirm.Detail));

        Assert.Equal(("reason_missing", "Reason"), await RefusedAsync(() => ConfirmAsync(admin, " ", item.Confirm)));
        Assert.Equal("nothing_chosen", (await RefusedAsync(() => ConfirmAsync(admin, "x"))).Code);
        Assert.Equal("finding_unknown", (await RefusedAsync(() => ConfirmAsync(admin, "x", item.Confirm with { Last = after.Number }))).Code);
        Assert.Equal("forbidden", (await RefusedAsync(() => ConfirmAsync(TestActors.Person(company, TaxModule.Read, TaxModule.Audit), "x", item.Confirm))).Code);

        // two clicks at the same moment are one confirmation
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => ConfirmAsync(admin, "Nummern beim Umzug \u00fcbersprungen", item.Confirm))));
        var kept = Assert.Single(both[0]);
        Assert.Equal(kept.Id, Assert.Single(both[1]).Id);
        Assert.Equal((InMay(6), 3L, "Nummern beim Umzug \u00fcbersprungen", item.Confirm.First, item.Confirm.Last), (kept.Day, kept.Count, kept.Reason, kept.First, kept.Last));

        var found = await app.CheckMayAsync(admin);
        var point = Point(found, IntegrityCodes.Numbers);
        Assert.Equal((true, true, 1, 1), (found.Passed, point.Passed, point.Count, point.Confirmed));
        var shown = Assert.Single(point.Items);
        Assert.Equal((kept.Reason, (IntegrityConfirmItem?)null), (shown.Reason, shown.Confirm));
        Assert.NotNull(shown.ConfirmedAt);
        await app.LockAsync(admin, PeriodKit.May);

        // the auditor reads it in the export and in the procedure documentation
        using var zip = await app.ZipAsync(admin, (await app.ExportMayAsync(company, admin)).Id);
        var rows = zip.Table("confirmations");
        Assert.Equal((kept.Reason, "gap", kept.First, kept.Last), (rows.Column("Reason")[0], rows.Column("Finding")[0], rows.Column("First")[0], rows.Column("Last")[0]));
        Assert.Contains(kept.Reason, zip.Table("check").Column("Reason"));
        Assert.Contains("data/confirmations.csv", zip.Text("README.txt"), StringComparison.Ordinal);
        Assert.Contains("Pr\u00fcfung des Zeitraums: ohne offenen Fund", zip.Text("README.txt"), StringComparison.Ordinal);
        var periods = (await app.ProcedureAsync(admin, p => p.OutlineAsync())).Single(s => s.Key == "periods");
        Assert.Contains(kept.Reason, Assert.Single(Assert.Single(periods.Tables).Rows)[2], StringComparison.Ordinal);

        // for good, and with an entry in the log
        foreach (var change in new Action<TaxDbContext, MatBiz.Tax.Models.IntegrityConfirmation>[] { (_, c) => c.Reason = "anders", (db, c) => db.Remove(c) })
        {
            await Assert.ThrowsAnyAsync<Exception>(() => app.AsAsync(admin, async sp =>
            {
                var db = sp.GetRequiredService<TaxDbContext>();
                change(db, await db.IntegrityConfirmation.FirstAsync());
                await db.SaveChangesAsync();
            }));
        }

        Assert.Equal(1, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>()
            .CountAsync(a => a.CompanyId == company && a.Action == "confirmed" && a.RecordType == IntegrityService.ConfirmationRecord && a.RecordId == kept.Id)));

        // nobody else sees it
        var (_, stranger, _) = await StartAsync();
        Assert.Empty(await app.AsAsync(stranger, sp => sp.GetRequiredService<IntegrityService>().ConfirmationsAsync(InMay(1), InMay(31))));
    }

    [DatabaseFact]
    public async Task A_wider_gap_needs_a_reason_of_its_own()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var second = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        var third = await app.InvoiceOnAsync(admin, contact, InMay(6), 300m);
        await app.InvoiceOnAsync(admin, contact, InMay(7), 400m);
        await LoseAsync(company, third.Id);
        await ConfirmAsync(admin, "Datenverlust", Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers).Items).Confirm!);
        Assert.True((await app.CheckMayAsync(admin)).Passed);

        await LoseAsync(company, second.Id);
        var point = Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers);
        Assert.Equal((false, 1, 0), (point.Passed, point.Count, point.Confirmed));
        Assert.NotNull(Assert.Single(point.Items).Confirm);
    }

    [DatabaseFact]
    public async Task A_number_out_of_order_can_be_given_a_reason()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var second = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == second.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IssuedAt, x => x.IssuedAt!.Value.AddDays(-2))));
        var item = Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers).Items);
        Assert.Equal("order", item.Confirm!.Detail);
        await ConfirmAsync(admin, "Uhr des Servers", item.Confirm);
        var point = Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers);
        Assert.Equal((true, 1), (point.Passed, point.Confirmed));
    }

    [DatabaseFact]
    public async Task A_lost_file_can_be_given_a_reason_but_a_changed_document_never()
    {
        var (company, admin, contact) = await StartAsync();
        var lost = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var changed = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.TamperAsync(company, async (d, db) =>
        {
            await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == lost.Id || a.DocumentAppId == changed.Id).ExecuteDeleteAsync();
            await d.Where(x => x.AppId == changed.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.GrossTotal, 1m));
        });
        var papers = Point(await app.CheckMayAsync(admin), IntegrityCodes.Papers).Items;
        Assert.Equal([true, false], papers.Select(i => i.Confirm is not null));
        Assert.All(Point(await app.CheckMayAsync(admin), IntegrityCodes.Hashes).Items, i => Assert.Null(i.Confirm));
        Assert.Equal("not_confirmable", (await RefusedAsync(() => ConfirmAsync(admin, "egal", new IntegrityConfirmItem(changed.Id, "no_pdf", null, null)))).Code);
        Assert.Equal("not_confirmable", (await RefusedAsync(() => ConfirmAsync(admin, "egal", new IntegrityConfirmItem(changed.Id, "hash", null, null)))).Code);

        await ConfirmAsync(admin, "Platte defekt", papers[0].Confirm!);
        var again = await app.CheckMayAsync(admin);
        Assert.Equal((2, 1), (Point(again, IntegrityCodes.Papers).Count, Point(again, IntegrityCodes.Papers).Confirmed));
        Assert.Equal("check_open", await CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));

        // a confirmation of before does not cover a document that was changed after it
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == lost.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.GrossTotal, 1m)));
        Assert.Equal(0, Point(await app.CheckMayAsync(admin), IntegrityCodes.Papers).Confirmed);
    }

    [DatabaseFact]
    public async Task A_changed_original_of_a_supplier_can_never_be_confirmed()
    {
        var (company, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var paper = await app.ApprovedAsync(admin, new SupplierPaper { Number = "S-1" });
        await app.TamperAsync(company, (_, db) => db.Set<StoredFile>().Where(f => f.Purpose != "x").ExecuteUpdateAsync(s => s.SetProperty(f => f.Sha256, new string('a', 64))));
        var june = await app.AsAsync(admin, sp => sp.GetRequiredService<IntegrityService>().CheckAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)));
        Assert.Null(Assert.Single(Point(june, IntegrityCodes.Papers).Items).Confirm);
        Assert.Equal("not_confirmable", (await RefusedAsync(() => ConfirmAsync(admin, "egal", new IntegrityConfirmItem(paper.Id, "no_original", null, null)))).Code);
    }

    [DatabaseFact]
    public async Task The_page_gives_a_reason_and_checks_again()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await JumpAsync(admin, 3);
        await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        var run = await app.CheckMayAsync(admin);
        using var client = app.ClientAs(admin);
        var page = $"/tax/Confirm?run={run.Id}&code=numbers";
        Assert.Contains("data-confirm-findings", await client.GetStringAsync("/tax/Locks"), StringComparison.Ordinal);
        using (var bad = await client.PostFormAsync(page, new Dictionary<string, string> { ["Chosen"] = "0" }))
        {
            Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
            Assert.Contains("Gib den Grund an.", WebUtility.HtmlDecode(await bad.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync(page, new Dictionary<string, string> { ["Chosen"] = "0", ["Reason"] = "Probelauf" }))
        {
            Assert.Equal("/tax/Locks#tax-lock-next", saved.Headers.Location?.OriginalString);
        }

        var after = await client.GetStringAsync("/tax/Locks");
        Assert.Contains("Probelauf", after, StringComparison.Ordinal);
        Assert.Contains("data-confirm-ok=\"Festschreiben\"", after, StringComparison.Ordinal);
        Assert.DoesNotContain("data-confirm-findings", after, StringComparison.Ordinal);

        // who only audits reads the reason and gives none
        using var auditor = app.ClientAs(TestActors.Person(company, TaxModule.Read, TaxModule.Audit));
        Assert.Contains("Probelauf", await auditor.GetStringAsync("/tax/Locks"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync(page)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.PostAsJsonAsync(TaxApi + "integrity/confirmations", new IntegrityConfirmInput([], "x"))).StatusCode);
        Assert.Contains("Probelauf", await auditor.GetStringAsync(TaxApi + "integrity/confirmations?from=2026-05-01&to=2026-05-31"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_range_with_issued_documents_jumps_only_after_a_clear_yes()
    {
        var (_, admin, contact) = await StartAsync();
        var first = await RangeAsync(admin);
        var free = await SaveAsync(first, new NumberRangeInput(first.Pattern, 3));
        Assert.Equal(3, free.NextCounter);

        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var range = await RangeAsync(admin);
        Assert.Equal(("numbers_gap", "Next"), await RefusedAsync(() => SaveAsync(range, new NumberRangeInput(range.Pattern, 9))));

        // the yes counts for the number that was shown, for no other
        Assert.Equal("numbers_gap", (await RefusedAsync(() => SaveAsync(range, new NumberRangeInput(range.Pattern, 9, 8)))).Code);
        Assert.Equal(4, (await RangeAsync(admin)).NextCounter);

        using var client = app.ClientAs(admin);
        var url = "/Settings/Numbers/Edit?key=" + range.Key;
        var form = new Dictionary<string, string> { ["Key"] = range.Key, ["Pattern"] = range.Pattern, ["Next"] = "9", ["Revision"] = (range.Revision ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        using (var asked = await client.PostFormAsync(url, form))
        {
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            Assert.Contains("id=\"number-skip\"", await asked.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        form["SkipTo"] = "9";
        using (var saved = await client.PostFormAsync(url, form))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(9, (await RangeAsync(admin)).NextCounter);

        Task<NumberRangeDto> SaveAsync(NumberRangeDto of, NumberRangeInput input) => app.AsAsync(admin, sp => sp.GetRequiredService<NumberRangeService>().SaveAsync(of.Key, input, of.Revision));
    }

    // ------------------------------------------------------------------------------------------------------------- closed months

    [DatabaseFact]
    public async Task A_closed_month_stays_whole_when_the_company_changes_currency_and_country()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var closed = await app.LockAsync(admin, PeriodKit.May);
        await app.MasterAsync(company, m => m with { Currency = "CHF" });
        Assert.True((await VerifyAsync(admin)).Passed);
        await app.MasterAsync(company, m => m with { Country = "CH", VatId = null });
        var found = await VerifyAsync(admin);
        Assert.Equal((true, "EUR"), (found.Passed, closed.Currency));
    }

    [DatabaseFact]
    public async Task A_file_that_is_gone_is_a_result_of_its_own_beside_the_digest()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 4), 100m);
        var lost = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.April);
        await app.LockAsync(admin, PeriodKit.May);
        Assert.True(await VerifyAsync(admin) is { Passed: true, FilesPassed: true, NextMonth: null });
        await app.TamperAsync(company, (_, db) => db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == lost.Id && a.Kind == DocumentArtifactKind.Pdf).ExecuteDeleteAsync());
        var found = await VerifyAsync(admin);
        Assert.Equal((true, false, 2026, 5, 1), (found.Passed, found.FilesPassed, found.FilesYear, found.FilesMonth, found.FilesCount));
        using var client = app.ClientAs(admin);
        var page = await client.GetStringAsync("/tax/Locks?verify=true");
        Assert.Contains("data-passed=\"true\" data-files=\"false\"", page, StringComparison.Ordinal);
        Assert.Contains("data-files-missing=\"1\"", page, StringComparison.Ordinal);

        // a reason ends it here too
        await ConfirmAsync(admin, "Platte defekt", new IntegrityConfirmItem(lost.Id, "no_pdf", null, null));
        Assert.True((await VerifyAsync(admin)).FilesPassed);
    }

    [DatabaseFact]
    public async Task Every_month_with_a_missing_file_is_named_not_only_the_first()
    {
        var (company, admin, contact) = await StartAsync();
        var march = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        var may = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        foreach (var month in new[] { 3, 4, 5 })
        {
            await app.LockAsync(admin, new PeriodLockInput(2026, month));
        }

        // the digest of March is broken as well: that does not end the look at the months after it
        await app.TamperAsync(company, async (d, db) =>
        {
            await db.Set<DocumentArtifact>().Where(a => (a.DocumentAppId == march.Id || a.DocumentAppId == may.Id) && a.Kind == DocumentArtifactKind.Pdf).ExecuteDeleteAsync();
            await d.Where(x => x.AppId == march.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.GrossTotal, 1m));
        });
        var found = await VerifyAsync(admin);
        Assert.Equal((false, 3, 3), (found.Passed, found.Month, found.FilesMonth));
        Assert.Equal([new LockFilesDto(2026, 3, 1), new LockFilesDto(2026, 5, 1)], found.FilesMonths);
        using var client = app.ClientAs(admin);
        var page = await client.GetStringAsync("/tax/Locks?verify=true");
        Assert.Contains("data-files-month=\"2026-03\"", page, StringComparison.Ordinal);
        Assert.Contains("data-files-month=\"2026-05\"", page, StringComparison.Ordinal);

        // portions hand on all of them
        Assert.Contains("&files=2026-03:1,2026-05:1#", Web.Areas.Tax.Pages.LocksModel.NextOf(found with { NextYear = 2026, NextMonth = 6 })!, StringComparison.Ordinal);
        page = await client.GetStringAsync("/tax/Locks?verify=true&from=2026-05&files=2026-03:1,2026-05:1");
        Assert.Contains("data-files-month=\"2026-03\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task What_the_portions_before_found_in_the_files_is_not_read_again()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        foreach (var month in new[] { 3, 4, 5 })
        {
            await app.LockAsync(admin, new PeriodLockInput(2026, month));
        }

        // no file is missing: a month that were read again would lose its number. One never closed, one that is read now and one without a number say nothing
        LockFilesDto[] before = [new(2026, 4, 2), new(2026, 3, 7), new(2026, 2, 1), new(2026, 5, 9)];
        var found = await app.LocksAsync(admin, l => l.VerifyAsync(new PeriodLockInput(2026, 5), null, before));
        Assert.Equal((true, false, 3, 7), (found.Passed, found.FilesPassed, found.FilesMonth, found.FilesCount));
        Assert.Equal([new LockFilesDto(2026, 3, 7), new LockFilesDto(2026, 4, 2)], found.FilesMonths);
        using var client = app.ClientAs(admin);
        var page = await client.GetStringAsync("/tax/Locks?verify=true&from=2026-05&files=2026-03:7,2026-04,2026-02:1,x:1,2026-05:9,2026-04:-1");
        Assert.Contains("data-files-missing=\"7\" data-files-month=\"2026-03\"", page, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "data-files-month="));
    }

    [DatabaseFact]
    public async Task Many_closed_months_are_read_in_portions()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        foreach (var month in new[] { 3, 4, 5 })
        {
            await app.LockAsync(admin, new PeriodLockInput(2026, month));
        }

        var first = await app.LocksAsync(admin, l => l.VerifyAsync(null, null, [], TimeSpan.Zero, default));
        Assert.Equal((true, 3, 2026, 4), (first.Passed, first.Months, first.NextYear, first.NextMonth));
        var second = await app.LocksAsync(admin, l => l.VerifyAsync(new PeriodLockInput(2026, 4), null, [], TimeSpan.Zero, default));
        Assert.Equal((true, 2026, 5), (second.Passed, second.NextYear, second.NextMonth));
        var last = await app.LocksAsync(admin, l => l.VerifyAsync(new PeriodLockInput(2026, 5), null, [], TimeSpan.Zero, default));
        Assert.Equal((true, (int?)null), (last.Passed, last.NextMonth));
        using var client = app.ClientAs(admin);
        var rest = WebUtility.HtmlDecode(await client.GetStringAsync("/tax/Locks?verify=true&from=2026-05"));
        Assert.Contains("Ab Mai 2026 sind alle Belege unver\u00e4ndert.", rest, StringComparison.Ordinal);
        Assert.Contains("Ab Mai 2026 sind alle Dateien da und unver\u00e4ndert.", rest, StringComparison.Ordinal);
        Assert.DoesNotContain("Alle Dateien sind da", rest, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public Task A_missing_file_an_earlier_portion_found_still_stands_on_the_last_page() => PortionsAsync(true);

    [DatabaseFact]
    public Task A_changed_month_an_earlier_portion_found_still_stands_on_the_last_page() => PortionsAsync(false);

    private async Task PortionsAsync(bool file)
    {
        var (company, admin, contact) = await StartAsync();
        var march = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 3, 4), 100m);
        foreach (var month in new[] { 3, 4, 5 })
        {
            await app.LockAsync(admin, new PeriodLockInput(2026, month));
        }

        await app.TamperAsync(company, async (d, db) =>
        {
            if (file)
            {
                await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == march.Id && a.Kind == DocumentArtifactKind.Pdf).ExecuteDeleteAsync();
            }
            else
            {
                await d.Where(x => x.AppId == march.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.GrossTotal, 1m));
            }
        });
        var first = await app.LocksAsync(admin, l => l.VerifyAsync(null, null, [], TimeSpan.Zero, default));
        Assert.Equal((!file, file, 4), (first.FilesPassed, first.Passed, first.NextMonth));
        Assert.Equal("/tax/Locks?verify=true&from=2026-04&" + (file ? "files=2026-03:1" : "digest=2026-03") + "#tax-lock-verify", Web.Areas.Tax.Pages.LocksModel.NextOf(first));

        // the part in the middle hands it on, the last one shows it
        var found = new PeriodLockInput(2026, 3);
        var second = await app.LocksAsync(admin, l => l.VerifyAsync(new PeriodLockInput(2026, 4), file ? null : found, first.FilesMonths, TimeSpan.Zero, default));
        Assert.Equal((!file, file, 5, 3), (second.FilesPassed, second.Passed, second.NextMonth, file ? second.FilesMonth : second.Month));
        using var client = app.ClientAs(admin);
        var last = WebUtility.HtmlDecode(await client.GetStringAsync("/tax/Locks?verify=true&from=2026-05&" + (file ? "files=2026-03:1" : "digest=2026-03")));
        Assert.Contains(file ? "M\u00e4rz 2026: Bei 1 Beleg fehlt eine Datei" : "M\u00e4rz 2026 passt nicht mehr zum Festschreiben", last, StringComparison.Ordinal);
        Assert.DoesNotContain(file ? "data-files-ok" : "data-digest-ok", last, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_missing_file_of_a_closed_month_gets_its_reason_on_the_pages()
    {
        var (company, admin, contact) = await StartAsync();
        var lost = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.May);
        await app.TamperAsync(company, (_, db) => db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == lost.Id && a.Kind == DocumentArtifactKind.Pdf).ExecuteDeleteAsync());
        Assert.False((await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Points.Single(p => p.Code == TaxCheckCodes.Hashes).Passed);
        using var client = app.ClientAs(admin);
        const string checks = "/tax/Locks?verify=true";
        Assert.Contains("id=\"tax-lock-files-2026-05\"", await client.GetStringAsync(checks), StringComparison.Ordinal);
        string page;
        using (var shown = await client.PostFormAsync(checks, new Dictionary<string, string> { ["Month"] = "2026-05" }, "/tax/Locks?handler=Files"))
        {
            page = shown.Headers.Location!.OriginalString;
            Assert.Matches("^/tax/Confirm\\?run=[0-9a-f-]{36}&code=papers$", page);
        }

        Assert.Contains(lost.Number!, await client.GetStringAsync(page), StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync(page, new Dictionary<string, string> { ["Chosen"] = "0", ["Reason"] = "Sicherung ohne Dateien" }))
        {
            Assert.Equal("/tax/Locks?verify=true#tax-lock-verify", saved.Headers.Location?.OriginalString);
        }

        var after = await client.GetStringAsync(checks);
        Assert.Contains("data-files=\"true\"", after, StringComparison.Ordinal);
        Assert.DoesNotContain("tax-lock-files", after, StringComparison.Ordinal);

        // and the return of the month calls it settled too
        var point = (await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Points.Single(p => p.Code == TaxCheckCodes.Hashes);
        Assert.Equal((true, 0, 0), (point.Passed, point.Count, point.Items.Count));

        // who only audits sees the month and no button
        await app.TamperAsync(company, (_, db) => db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == lost.Id).ExecuteDeleteAsync());
        using var auditor = app.ClientAs(TestActors.Person(company, TaxModule.Read, TaxModule.Audit));
        Assert.DoesNotContain("tax-lock-files", await auditor.GetStringAsync(checks), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_original_that_changed_on_the_disk_is_found_before_the_closing_and_after_it()
    {
        var (_, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var paper = await ReceivedInMayAsync(admin);
        var path = await PathOfAsync(admin, Guid.Parse(paper.Fields[PurchasingDocuments.OriginalFileId].GetString()!));
        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..^10]);
        var item = Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Papers).Items);
        Assert.Null(item.Confirm);
        Assert.Equal("check_open", await CodeAsync(() => app.LockAsync(admin, PeriodKit.May)));

        // when the time is over a file is only looked for, and the check says so
        var short_ = await app.AsAsync(admin, sp => sp.GetRequiredService<IntegrityService>().CheckAsync(InMay(1), InMay(31), TimeSpan.Zero, default));
        var point = Point(short_, IntegrityCodes.Papers);
        Assert.Equal((true, 1, "Dateien noch nicht gelesen: 1. Pr\u00fcfe sie nach dem Festschreiben."), (point.Passed, point.Unread, point.Title));

        await File.WriteAllBytesAsync(path, bytes);
        var whole = Point(await app.CheckMayAsync(admin), IntegrityCodes.Papers);
        Assert.Equal((true, 0, "PDF, XML und Originale vollst\u00e4ndig und unver\u00e4ndert"), (whole.Passed, whole.Unread, whole.Title));
        await app.LockAsync(admin, PeriodKit.May);
        Assert.True((await VerifyAsync(admin)).FilesPassed);

        // the same length, one byte
        bytes[^5] ^= 1;
        await File.WriteAllBytesAsync(path, bytes);
        Assert.True(await VerifyAsync(admin) is { Passed: true, FilesPassed: false, FilesMonth: 5, FilesCount: 1 });
        var run = await app.CheckMayAsync(admin);
        using var client = app.ClientAs(admin);
        Assert.Contains("data-confirm-others=\"1\"", await client.GetStringAsync($"/tax/Confirm?run={run.Id}&code=papers"), StringComparison.Ordinal);

        // gone, and that has a reason
        File.Delete(path);
        await ConfirmAsync(admin, "Platte defekt", Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Papers).Items).Confirm!);
        Assert.True((await VerifyAsync(admin)).FilesPassed);
    }

    [DatabaseFact]
    public async Task A_lost_scan_is_found_and_each_one_needs_its_own_reason()
    {
        var (_, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var typed = await TypedAsync(admin, "T-1");
        var paths = new List<string>();
        foreach (var name in new[] { "eins", "zwei" })
        {
            var scan = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 " + name);
            var added = await app.AsAsync(admin, sp => sp.GetRequiredService<IAttachments>().AddAsync(
                new Contracts.Records.RecordRef(PurchasingDocuments.Invoice, typed.Id), new Contracts.Files.FileUpload(name + ".pdf", scan.Length, new MemoryStream(scan)), null));
            paths.Add(await PathOfAsync(admin, added.File.Id));
        }

        Assert.Empty((await JuneAsync()).Items);
        File.Delete(paths[0]);
        var lost = Assert.Single((await JuneAsync()).Items).Confirm!;
        Assert.Equal((typed.Id, "no_scan"), (lost.DocumentId, lost.Detail));
        Assert.Equal("finding_unknown", (await RefusedAsync(() => ConfirmAsync(admin, "x", lost with { First = null }))).Code);
        await ConfirmAsync(admin, "Platte defekt", lost);
        Assert.Equal((true, 1), ((await JuneAsync()).Passed, (await JuneAsync()).Confirmed));
        File.Delete(paths[1]);
        var other = await JuneAsync();
        Assert.False(other.Passed);
        var second = Assert.Single(other.Items, i => i.Confirm is not null).Confirm!;
        Assert.NotEqual(lost.First, second.First);
        await ConfirmAsync(admin, "Auch auf der Platte", second);
        await ConfirmAsync(admin, "Zweimal gedr\u00fcckt", second);

        // one line for a document, whatever it lost; each of the two files keeps the reason it was given first
        var settled = await JuneAsync();
        Assert.Equal((true, 1), (settled.Passed, settled.Confirmed));
        var reasons = await ConfirmAsync(admin, "x", lost, second);
        Assert.Equal(["Platte defekt", "Auch auf der Platte"], reasons.Select(r => r.Reason));

        async Task<IntegrityFindingDto> JuneAsync() =>
            Point(await app.AsAsync(admin, sp => sp.GetRequiredService<IntegrityService>().CheckAsync(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))), IntegrityCodes.Papers);
    }

    // ------------------------------------------------------------------------------------------------------------- days

    [DatabaseFact]
    public async Task A_day_before_2000_is_refused_at_its_field_and_an_old_one_stops_no_page()
    {
        var (company, admin, contact) = await StartAsync();
        var draft = await app.DraftOnAsync(admin, contact, InMay(5), 50m, dated: new DateOnly(206, 5, 5));
        var problem = Assert.Single((await app.GetAsync(admin, draft.Id)).Problems, p => p.Code == "date_too_early");
        Assert.Equal((true, "DocumentDate"), (problem.Blocking, problem.Field));
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(admin, draft));

        await app.VendorsAsync(admin);
        var bytes = new SupplierPaper { Number = "S-1" }.Xml();
        var paper = (await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Purchasing.Business.IncomingInvoiceService>().ImportAsync(new Contracts.Files.FileUpload("r.xml", bytes.Length, new MemoryStream(bytes))))).Document;
        var changed = await app.AsAsync(admin, async sp =>
        {
            var documents = sp.GetRequiredService<IDocuments>();
            var input = Kernel.Documents.Editing.DocumentInputs.From(paper);
            return await documents.UpdateAsync(paper.Id, input with { Fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>()) { [PurchasingDocuments.ReceivedDate] = JsonSerializer.SerializeToElement("1026-06-10") } }, paper.Revision);
        });
        Assert.Contains(changed.Problems, p => p is { Code: "date_too_early", Blocking: true } && p.Field == "Fields." + PurchasingDocuments.ReceivedDate);

        // one from before the rule
        var old = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == old.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DocumentDate, new DateOnly(206, 5, 5))));
        Assert.Null(await app.LocksAsync(admin, l => l.NextAsync()));
        using var client = app.ClientAs(admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/tax/Locks")).StatusCode);
        await app.InvoiceOnAsync(admin, contact, InMay(6), 100m);
        var next = await app.LocksAsync(admin, l => l.NextAsync());
        Assert.Equal((2026, 5, (PeriodStartDto?)null), (next!.Year, next.Month, next.Start));
    }

    [DatabaseFact]
    public async Task A_first_month_long_ago_names_its_document()
    {
        var (_, admin, contact) = await StartAsync();
        var typo = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m, dated: new DateOnly(2016, 5, 4));
        await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        var next = await app.LocksAsync(admin, l => l.NextAsync());
        Assert.Equal((2016, 5, typo.Number, new DateOnly(2016, 5, 4)), (next!.Year, next.Month, next.Start!.Text, next.Start.Day));
        using var client = app.ClientAs(admin);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/tax/Locks"));
        Assert.Contains($"Der erste Beleg ist {typo.Number} vom 04.05.2016", page, StringComparison.Ordinal);
        Assert.Contains(next.Start.Href!, page, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- papers

    [DatabaseFact]
    public async Task A_paper_that_came_in_a_closed_month_is_booked_on_the_day_of_its_approval_and_keeps_both_days()
    {
        var (_, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var bytes = new SupplierPaper { Number = "S-1", Date = InMay(20), Supply = InMay(20) }.Xml();
        var draft = (await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Purchasing.Business.IncomingInvoiceService>().ImportAsync(new Contracts.Files.FileUpload("r.xml", bytes.Length, new MemoryStream(bytes))))).Document;
        draft = await app.AsAsync(admin, async sp =>
        {
            var input = Kernel.Documents.Editing.DocumentInputs.From(draft);
            return await sp.GetRequiredService<IDocuments>().UpdateAsync(draft.Id, input with { Fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>()) { [PurchasingDocuments.ReceivedDate] = JsonSerializer.SerializeToElement("2026-05-29") } }, draft.Revision);
        });
        await app.LockAsync(admin, PeriodKit.May);
        Assert.Contains((await app.GetAsync(admin, draft.Id)).Problems, p => p is { Code: "period_late", Blocking: false });

        var approved = await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Purchasing.Business.IncomingInvoiceService>().ApproveAsync(draft.Id, null));
        Assert.Equal(("2026-05-29", "2026-06-15"), (approved.Fields[PurchasingDocuments.ReceivedDate].GetString(), approved.Fields[PurchasingDocuments.BookedDate].GetString()));
        Assert.True((await VerifyAsync(admin)).Passed);
        var row = await app.AsAsync(admin, async sp => Assert.Single(await sp.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(InMay(1), InMay(31))));
        Assert.Equal(Today, row.BookedDate);

        // the input tax counts in June
        Assert.Equal(0m, Of(await app.ReturnAsync(admin, May), "66").Tax);
        Assert.Equal(38m, Of(await app.ReturnAsync(admin, June), "66").Tax);
        using var client = app.ClientAs(admin);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/purchasing/Invoices/Details?id=" + approved.Id));
        Assert.Contains("29.05.2026", page, StringComparison.Ordinal);
        Assert.Contains("Gebucht am", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_export_takes_the_attachments_of_a_received_document_and_names_one_without_any_paper()
    {
        var (company, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var (scanned, bare) = (await TypedAsync(admin, "T-1"), await TypedAsync(admin, "T-2"));
        var scan = "%PDF-1.4 scan"u8.ToArray();
        await app.AsAsync(admin, sp => sp.GetRequiredService<IAttachments>().AddAsync(
            new Contracts.Records.RecordRef(PurchasingDocuments.Invoice, scanned.Id), new Contracts.Files.FileUpload("scan.pdf", scan.Length, new MemoryStream(scan)), null));
        var asked = await app.AuditAsync(admin, a => a.CreateAsync(new AuditExportInput(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))));
        await app.WriteAsync(company);
        var export = await app.AuditAsync(admin, a => a.GetAsync(asked.Id));
        Assert.Equal((AuditExportState.Done, false), (export.State, export.HasFindings));
        using var zip = await app.ZipAsync(admin, export.Id);
        var papers = zip.Table("papers");
        var (kinds, ids) = (papers.Column("Paper"), papers.Column("DocumentId"));
        var at = kinds.IndexOf("Attachment");
        Assert.Equal((scanned.Id.ToString(), "1"), (ids[at], papers.Column("Intact")[at]));
        Assert.Equal(scan, zip.Bytes(papers.Column("File")[at]));
        Assert.Equal(bare.Id.ToString(), ids[Assert.Single(Enumerable.Range(0, kinds.Count), i => kinds[i] == "None")]);
        Assert.Contains("Eingangsrechnungen ohne Datei: 1", zip.Text("README.txt"), StringComparison.Ordinal);
    }

    [Fact]
    public void Files_a_killed_server_left_behind_are_swept()
    {
        var folder = Directory.CreateTempSubdirectory("sweep");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "matbiz-audit-1"), "x");
            File.WriteAllText(Path.Combine(folder.FullName, "something-else"), "x");
            Assert.Equal(1, AuditArchive.Sweep(folder.FullName));
            Assert.Equal("something-else", Assert.Single(folder.GetFiles()).Name);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static IntegrityFindingDto Point(IntegrityDto dto, string code) => dto.Points.Single(p => p.Code == code);

    private static async Task<(string Code, string? Field)> RefusedAsync(Func<Task> action)
    {
        var refused = await Assert.ThrowsAnyAsync<BizException>(action);
        return (refused.Code, refused.Field);
    }

    private Task<IReadOnlyList<IntegrityConfirmationDto>> ConfirmAsync(BizActor actor, string? reason, params IntegrityConfirmItem[] items) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<IntegrityService>().ConfirmAsync(new IntegrityConfirmInput(items, reason)));

    private Task<LockVerificationDto> VerifyAsync(BizActor actor) => app.LocksAsync(actor, l => l.VerifyAsync());

    private Task<NumberRangeDto> RangeAsync(BizActor actor) =>
        app.AsAsync(actor, async sp => (await sp.GetRequiredService<NumberRangeService>().ListAsync()).Single(r => r.Key == InvoicingDocuments.Invoice));

    /// <summary>The next invoice gets another number, with a clear yes to the gap.</summary>
    private async Task JumpAsync(BizActor actor, long next)
    {
        var range = await RangeAsync(actor);
        await app.AsAsync(actor, sp => sp.GetRequiredService<NumberRangeService>().SaveAsync(range.Key, new NumberRangeInput(range.Pattern, next, next), range.Revision));
    }

    /// <summary>A document is gone from the database.</summary>
    private Task LoseAsync(long company, Guid document) => app.TamperAsync(company, async (d, db) =>
    {
        await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == document).ExecuteDeleteAsync();
        await db.Set<DocumentLine>().Where(l => d.Any(x => x.AppId == document && x.Id == l.DocumentId)).ExecuteDeleteAsync();
        await d.Where(x => x.AppId == document).ExecuteDeleteAsync();
    });

    /// <summary>An approved invoice of a supplier that came in on 29 May.</summary>
    private async Task<DocumentDto> ReceivedInMayAsync(BizActor actor)
    {
        var bytes = new SupplierPaper { Number = "S-1", Date = InMay(20), Supply = InMay(20) }.Xml();
        return await app.AsAsync(actor, async sp =>
        {
            var incoming = sp.GetRequiredService<MatBiz.Purchasing.Business.IncomingInvoiceService>();
            var draft = (await incoming.ImportAsync(new Contracts.Files.FileUpload("r.xml", bytes.Length, new MemoryStream(bytes)))).Document;
            var input = Kernel.Documents.Editing.DocumentInputs.From(draft);
            await sp.GetRequiredService<IDocuments>().UpdateAsync(
                draft.Id,
                input with { Fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>()) { [PurchasingDocuments.ReceivedDate] = JsonSerializer.SerializeToElement("2026-05-29") } },
                draft.Revision);
            return await incoming.ApproveAsync(draft.Id, null);
        });
    }

    /// <summary>Where the bytes of a stored file lie on the disk.</summary>
    private Task<string> PathOfAsync(BizActor actor, Guid file) => app.AsAsync(actor, async sp =>
    {
        var key = await sp.GetRequiredService<KernelDbContext>().Set<StoredFile>().Where(f => f.AppId == file).Select(f => f.StorageKey).SingleAsync();
        return Path.Combine(sp.GetServices<IFileStore>().OfType<LocalFileStore>().Single().Root, key[(LocalFileStore.LocalScheme.Length + 1)..]);
    });

    /// <summary>An approved invoice of a supplier somebody typed in.</summary>
    private Task<DocumentDto> TypedAsync(BizActor actor, string number) => app.AsAsync(actor, async sp =>
    {
        var supplier = (await sp.GetRequiredService<MatBiz.Contacts.Business.ContactService>().ListAsync(new Contracts.Lists.ListRequest { Search = "HiFi-Versand" })).Items.Single();
        var input = await sp.GetRequiredService<Kernel.Documents.Editing.IDocumentEditor>().PrepareAsync(PurchasingDocuments.Invoice, new Contracts.Documents.PrepareInput(supplier.Id));
        var draft = await sp.GetRequiredService<IDocuments>().CreateAsync(PurchasingDocuments.Invoice, input with
        {
            DocumentDate = new DateOnly(2026, 6, 10), SupplyDate = new DateOnly(2026, 6, 5),
            Fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>()) { [PurchasingDocuments.ExternalNumber] = JsonSerializer.SerializeToElement(number) },
            Lines = [new DocumentLineInput { Name = "Papier", Quantity = 1m, UnitPrice = 10m, Fields = new Dictionary<string, JsonElement> { [PurchasingDocuments.CostCategory] = JsonSerializer.SerializeToElement("office") } }],
        });
        return await sp.GetRequiredService<MatBiz.Purchasing.Business.IncomingInvoiceService>().ApproveAsync(draft.Id, null);
    });
}
