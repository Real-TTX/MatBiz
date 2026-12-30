using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tax.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Pricelists;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The procedure documentation and the export for an auditor (S-03).</summary>
[Collection(TaxCollection.Name)]
public sealed class AuditExportTests(TaxFactory app)
{
    private static readonly AuditExportInput InputOfMay = new(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync(string name = "Audit")
    {
        var company = await app.CompanyAsync(name);
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }

    // ------------------------------------------------------------------------------------------------------------- the procedure documentation

    [DatabaseFact]
    public async Task The_procedure_documentation_names_the_modules_ranges_and_roles_of_this_installation()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var sections = (await app.ProcedureAsync(admin, p => p.OutlineAsync())).ToDictionary(s => s.Key);
        Assert.Equal(ProcedureService.Sections, sections.Keys);
        Assert.Contains("Rechnungen", Column(sections["modules"], 0));
        Assert.Contains(sections["numbers"].Tables[0].Rows, r => r[1].Contains("{", StringComparison.Ordinal));
        Assert.Contains("Leitung", Column(sections["roles"], 0));
        Assert.Contains("Monate festschreiben", sections["roles"].Tables[0].Rows.Single(r => r[0] == "Leitung")[2], StringComparison.Ordinal);
        Assert.Contains(sections["cases"].Tables[0].Rows, r => r[1].StartsWith("19", StringComparison.Ordinal));
        Assert.Contains("Rechnung", Column(sections["documents"], 0));
        Assert.NotNull(sections["control"].Missing);

        // the texts of all sections exist, and nothing calls itself confirmed
        Assert.All(sections.Values, s => Assert.DoesNotContain(s.Paragraphs.Append(s.Title), t => t.Contains("tax.Procedure", StringComparison.Ordinal)));
        var english = await app.ProcedureAsync(admin with { Language = "en" }, p => p.OutlineAsync());
        Assert.Equal("Number ranges", english.Single(s => s.Key == "numbers").Title);
    }

    [DatabaseFact]
    public async Task Every_generated_version_is_kept()
    {
        var (company, admin, _) = await StartAsync();
        var first = await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(new DateOnly(2026, 1, 1), 0)));
        Assert.Equal((1, new DateOnly(2026, 1, 1)), (first.Number, first.ValidFrom));

        // the same click again gives the same version
        Assert.Equal(first, await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(new DateOnly(2026, 1, 1), 0))));
        await app.ProcedureAsync(admin, async p =>
        {
            await p.SaveTextAsync("control", new ProcedureTextInput("Mara Klang pr\u00fcft jede Rechnung."));
            return true;
        });
        Assert.Equal("date_invalid", await InvoicingFactory.CodeAsync(() => app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(new DateOnly(2025, 12, 31), 1)))));
        var second = await app.ProcedureAsync(admin, p => p.GenerateAsync());
        Assert.Equal([2, 1], (await app.ProcedureAsync(admin, p => p.VersionsAsync())).Select(v => v.Number));
        Assert.Contains("Mara Klang", await PdfAsync(second), StringComparison.Ordinal);
        Assert.DoesNotContain("Mara Klang", await PdfAsync(first), StringComparison.Ordinal);

        await Assert.ThrowsAnyAsync<Exception>(() => app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<TaxDbContext>();
            db.Remove(await db.ProcedureVersion.FirstAsync());
            await db.SaveChangesAsync();
        }));
        Assert.True(company > 0);

        async Task<string> PdfAsync(ProcedureVersionDto version)
        {
            var bytes = await app.ProcedureAsync(admin, async p =>
            {
                var file = await p.FileAsync(version.Id);
                await using (file.Content)
                {
                    using var copy = new MemoryStream();
                    await file.Content.CopyToAsync(copy);
                    return copy.ToArray();
                }
            });
            Assert.Equal(version.Sha256, PeriodKit.Hash(bytes));
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
            return string.Join('\n', pdf.GetPages().Select(p => p.Text));
        }
    }

    [DatabaseFact]
    public async Task Two_who_write_a_section_do_not_overwrite_each_other()
    {
        var (_, admin, _) = await StartAsync();
        await SaveAsync("eins", 0);
        Assert.Equal("conflict", await InvoicingFactory.CodeAsync(() => SaveAsync("zwei", 0)));
        var section = (await app.ProcedureAsync(admin, p => p.OutlineAsync())).Single(s => s.Key == "control");
        Assert.Equal(("eins", (string?)null), (section.OwnText, section.Missing));
        await SaveAsync(string.Empty, section.Revision);
        Assert.Null((await app.ProcedureAsync(admin, p => p.OutlineAsync())).Single(s => s.Key == "control").OwnText);
        Assert.Equal("not_found", await InvoicingFactory.CodeAsync(() => app.AsAsync(admin, sp => sp.GetRequiredService<ProcedureService>().SaveTextAsync("x", new ProcedureTextInput("y")))));

        Task SaveAsync(string text, long revision) => app.AsAsync(admin, sp => sp.GetRequiredService<ProcedureService>().SaveTextAsync("control", new ProcedureTextInput(text, revision)));
    }

    // ------------------------------------------------------------------------------------------------------------- the export

    [DatabaseFact]
    public async Task The_auditor_export_holds_data_documents_description_and_a_manifest_whose_hashes_match()
    {
        var (company, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 4), 999m);
        await app.PayAsync(admin, invoice.Id, 119m, 0m, InMay(20));
        await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(new DateOnly(2026, 1, 1))));
        await app.LockAsync(admin, PeriodKit.May);
        var (_, stranger, theirs) = await StartAsync("Fremd");
        var foreign = await app.InvoiceOnAsync(stranger, theirs, InMay(4), 777m);

        var export = await app.ExportMayAsync(company, admin);
        Assert.Equal((AuditExportState.Done, 1, false), (export.State, export.Documents, export.HasFindings));
        using var zip = await app.ZipAsync(admin, export.Id);
        Assert.Equal(export.Files, zip.Entries.Count);

        // every file is in the list with its hash, and nothing else
        var manifest = zip.Text("sha256.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToDictionary(l => l[66..], l => l[..64]);
        Assert.Equal(zip.Entries.Select(e => e.FullName).Where(n => n != "sha256.txt").Order(StringComparer.Ordinal), manifest.Keys.Order(StringComparer.Ordinal));
        Assert.All(manifest, m => Assert.Equal(m.Value, PeriodKit.Hash(zip.Bytes(m.Key))));

        var documents = zip.Table("documents");
        Assert.Equal([invoice.Id.ToString()], documents.Column("DocumentId"));
        Assert.Equal(("119,00", "1"), (documents.Column("Gross")[0], documents.Column("Intact")[0]));
        Assert.Equal(["taxable"], zip.Table("taxes").Column("TaxCase"));
        Assert.Equal(["119,00"], zip.Table("payments").Column("Allocated"));
        Assert.Equal(["5"], zip.Table("closed-months").Column("Month"));
        Assert.Contains("issued", zip.Table("history").Column("Action"));
        Assert.Equal(5, zip.Table("check").Column("Result").Count(r => r.Length > 0));
        var papers = zip.Table("papers");
        Assert.Contains("Pdf", papers.Column("Paper"));
        Assert.Contains("Xml", papers.Column("Paper"));
        Assert.All(papers.Column("File").Zip(papers.Column("Sha256")), p => Assert.Equal(p.Second, manifest[p.First]));
        Assert.Single(zip.Entries, e => e.FullName.StartsWith("procedure/", StringComparison.Ordinal));

        // the description explains every column of every table
        var readme = zip.Text("README.txt");
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("data/", StringComparison.Ordinal)))
        {
            Assert.Contains(entry.FullName, readme, StringComparison.Ordinal);
            Assert.All(PeriodKit.Table(zip, entry.Name[..^4]).Headers, h => Assert.Contains("\r\n  " + h + ": ", readme, StringComparison.Ordinal));
        }

        Assert.DoesNotContain("tax.Audit", readme, StringComparison.Ordinal);
        Assert.DoesNotContain(zip.Entries, e => System.Text.Encoding.UTF8.GetString(zip.Bytes(e.FullName)).Contains(foreign.Id.ToString(), StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_payments_of_an_export_say_why_one_was_taken_back_and_where_an_allocation_came_from()
    {
        var (company, admin, contact) = await StartAsync();
        var (first, second) = (await app.InvoiceOnAsync(admin, contact, InMay(4), 100m), await app.InvoiceOnAsync(admin, contact, InMay(5), 100m));
        var (origin, back) = await app.AsAsync(admin, async sp =>
        {
            var (payments, items) = (sp.GetRequiredService<MatBiz.Payments.Business.PaymentService>(), sp.GetRequiredService<MatBiz.Payments.Business.OpenItemService>());
            var one = (await items.ForDocumentAsync(first.Id))!.Item.Id;
            var two = (await items.ForDocumentAsync(second.Id))!.Item.Id;
            var paid = await payments.RecordAsync(new Contracts.Payments.PaymentInput { Date = InMay(10), Amount = 238m, Allocations = [new Contracts.Payments.AllocationInput(one, 119m)] });
            await payments.AllocateAsync(paid.Id, new Contracts.Payments.AllocateInput([new Contracts.Payments.AllocationInput(two, 119m)], InMay(11)));
            return (paid.Id, (await payments.ReverseAsync(paid.Id, new Contracts.Payments.ReverseInput("Doppelt gebucht", InMay(12)))).Id);
        });
        using var zip = await app.ZipAsync(admin, (await app.ExportMayAsync(company, admin)).Id);
        var table = zip.Table("payments");
        Assert.Contains(origin.ToString(), table.Column("OriginId"));
        Assert.Equal("Doppelt gebucht", table.Column("Reason")[table.Column("PaymentId").IndexOf(back.ToString())]);
    }

    [DatabaseFact]
    public async Task The_export_holds_the_original_of_a_supplier_and_names_what_is_broken()
    {
        var (company, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        var bill = await app.ApprovedAsync(admin, new SupplierPaper { Number = "S-1" });
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Purchasing.Business.PayablesService>().PayAsync(bill.Id, new Contracts.Purchasing.SupplierPaymentInput { Amount = 1m, Reference = "SEPA-77" }));
        var broken = await app.InvoiceOnAsync(admin, contact, Today, 100m);
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == broken.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.GrossTotal, 1m)));
        var asked = await app.AuditAsync(admin, a => a.CreateAsync(new AuditExportInput(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))));
        await app.WriteAsync(company);
        var export = await app.AuditAsync(admin, a => a.GetAsync(asked.Id));
        Assert.Equal((AuditExportState.Done, true), (export.State, export.HasFindings));
        using var zip = await app.ZipAsync(admin, export.Id);
        var papers = zip.Table("papers");
        var at = papers.Column("Paper").IndexOf("Original");
        Assert.Equal((bill.Id.ToString(), "1"), (papers.Column("DocumentId")[at], papers.Column("Intact")[at]));
        Assert.Contains("S-1", zip.Text(papers.Column("File")[at]), StringComparison.Ordinal);
        var documents = zip.Table("documents");
        Assert.Equal("0", documents.Column("Intact")[documents.Column("DocumentId").IndexOf(broken.Id.ToString())]);
        Assert.Contains("S-1", documents.Column("PartnerNumber"));

        // what every reader may see stays in the history
        Assert.Contains("SEPA-77", zip.Text("data/history.csv"), StringComparison.Ordinal);
    }

    /// <summary>The export leaves the house for somebody who may see no credit (E-15): the exception of an order is in its history, the amounts are not.</summary>
    [DatabaseFact]
    public async Task The_history_leaves_out_what_only_some_may_read()
    {
        var (company, admin, contact) = await StartAsync();
        await app.TurnAsync(admin, ModuleIds.Pricelists, true);
        await app.LimitAsync(admin, contact, 4711.17m, "Insolvenz");
        var order = await app.ConfirmedAsync(admin, contact, 6000m);
        var asked = await app.AuditAsync(admin, a => a.CreateAsync(new AuditExportInput(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))));
        await app.WriteAsync(company);
        using var zip = await app.ZipAsync(admin, asked.Id);
        var history = zip.Table("history");
        var changes = Enumerable.Range(0, history.Column("Changes").Count).Where(i => history.Column("DocumentId")[i] == order.Id.ToString()).Select(i => history.Column("Changes")[i]).ToList();
        var exception = Assert.Single(changes, c => c.Contains("DocumentAppId", StringComparison.Ordinal));
        Assert.Contains("Overridden", exception, StringComparison.Ordinal);
        Assert.DoesNotContain(changes, c => c.Contains("CreditLimit", StringComparison.Ordinal) || c.Contains("Used", StringComparison.Ordinal) || c.Contains("IsBlocked", StringComparison.Ordinal));
        Assert.DoesNotContain("4711", zip.Text("data/history.csv"), StringComparison.Ordinal);

        // on the page whoever may see credits still reads them
        var trail = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new Contracts.Records.RecordRef(MatBiz.Kernel.Documents.DocumentRecord.Type, order.Id)));
        Assert.Contains("4711", JsonSerializer.Serialize(trail, PageKit.Json), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_a_version_for_the_period_the_first_later_one_goes_along_and_the_description_says_so()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        using (var none = await app.ZipAsync(admin, (await app.ExportMayAsync(company, admin)).Id))
        {
            Assert.DoesNotContain(none.Entries, e => e.FullName.StartsWith("procedure/", StringComparison.Ordinal));
            Assert.Contains("gibt es keine Fassung der Verfahrensdokumentation.", none.Text("README.txt"), StringComparison.Ordinal);
        }

        await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(Today)));
        await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(Today)));
        using var zip = await app.ZipAsync(admin, (await app.ExportMayAsync(company, admin)).Id);
        Assert.Equal("procedure/001.pdf", Assert.Single(zip.Entries, e => e.FullName.StartsWith("procedure/", StringComparison.Ordinal)).FullName);
        Assert.Contains("ab 15.06.2026", zip.Text("README.txt"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_export_is_written_to_the_audit_log()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var export = await app.ExportMayAsync(company, admin);
        using (await app.ZipAsync(admin, export.Id))
        {
        }

        var entries = await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .Where(a => a.CompanyId == company && a.RecordType == AuditExportService.RecordType && a.RecordId == export.Id).OrderBy(a => a.Id).Select(a => new { a.Action, a.Summary, a.ActorId }).ToListAsync());
        Assert.Equal(["export", "export"], entries.Select(e => e.Action));
        Assert.Contains("angefordert", entries[0].Summary, StringComparison.Ordinal);
        Assert.Contains("heruntergeladen", entries[1].Summary, StringComparison.Ordinal);
        Assert.All(entries, e => Assert.Equal(TestActors.AdminId, e.ActorId));
    }

    [DatabaseFact]
    public async Task An_export_that_breaks_leaves_no_file_and_is_tried_three_times()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.ProcedureAsync(admin, p => p.GenerateAsync(new ProcedureVersionInput(new DateOnly(2026, 1, 1))));

        // the text of the taxes of a document can no longer be read: the walk breaks in the middle
        await app.TamperAsync(company, (_, db) => db.Database.ExecuteSqlRawAsync("UPDATE kernel.\"Document\" SET \"TaxLines\" = '{{\"a\":1}}'::jsonb WHERE \"CompanyId\" = {0}", company));
        var asked = await app.AuditAsync(admin, a => a.CreateAsync(InputOfMay));
        Assert.Equal("export_running", await InvoicingFactory.CodeAsync(() => app.AuditAsync(admin, a => a.CreateAsync(InputOfMay))));
        Assert.Equal(0, await app.WriteAsync(company));
        var failed = await app.AuditAsync(admin, a => a.GetAsync(asked.Id));
        Assert.Equal((AuditExportState.Failed, (string?)null, true), (failed.State, failed.FileName, failed.Error is not null));
        Assert.Equal("not_found", await InvoicingFactory.CodeAsync(() => app.AuditAsync(admin, a => a.FileAsync(asked.Id))));
        Assert.Equal(0, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<StoredFile>().CountAsync(f => f.Purpose == AuditExportService.Purpose)));
        Assert.Equal(3, await app.AsAsync(admin, sp => sp.GetRequiredService<TaxDbContext>().AuditExport.Select(e => e.Attempts).SingleAsync()));

        // it stands in nobody's way
        Assert.Equal(AuditExportState.Waiting, (await app.AuditAsync(admin, a => a.CreateAsync(InputOfMay))).State);
    }

    [DatabaseFact]
    public async Task An_export_whose_run_is_gone_is_taken_over_once()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var id = Guid.CreateVersion7();
        var asked = await app.AuditAsync(admin, a => a.CreateAsync(InputOfMay with { Id = id }));
        Assert.Equal(asked, await app.AuditAsync(admin, a => a.CreateAsync(InputOfMay with { Id = id })));
        var lost = await app.AsAsync(BizActor.System(company), sp => sp.GetRequiredService<AuditExportRunner>().TakeAsync(CancellationToken.None));
        Assert.NotNull(lost);

        // while it lives nobody else takes it; ten minutes without a sign and the next one does
        Assert.Equal(0, await app.WriteAsync(company));
        await app.AsAsync(admin, sp => sp.GetRequiredService<TaxDbContext>().AuditExport.ExecuteUpdateAsync(s => s.SetProperty(e => e.AliveAt, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(-11))));
        Assert.Equal(1, await app.WriteAsync(company));

        // the one that was slow finds out and changes nothing
        Assert.False(await app.AsAsync(BizActor.System(company), sp => sp.GetRequiredService<AuditExportRunner>().RunAsync(lost, CancellationToken.None)));
        Assert.Equal(AuditExportState.Done, (await app.AuditAsync(admin, a => a.GetAsync(id))).State);
        Assert.Equal(1, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<StoredFile>().CountAsync(f => f.Purpose == AuditExportService.Purpose)));
    }

    [DatabaseFact]
    public async Task A_long_period_is_read_in_portions()
    {
        var (company, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);

        // three portions of the same document under other ids: the walk asks for the documents four times, not once for each and not once for all
        await app.TamperAsync(company, async (_, db) =>
        {
            var columns = await db.Database.SqlQueryRaw<string>(
                "SELECT column_name::text AS \"Value\" FROM information_schema.columns WHERE table_schema = 'kernel' AND table_name = 'Document' AND column_name NOT IN ('Id', 'AppId', 'Number', 'NumberCounter')").ToListAsync();
            var list = string.Join(", ", columns.Select(c => "\"" + c + "\""));
#pragma warning disable EF1003 // the names of the columns, no input
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO kernel.\"Document\" (\"AppId\", \"Number\", \"NumberCounter\", " + list + ") SELECT gen_random_uuid(), 'M-' || n, 100000 + n, " + list
                + " FROM kernel.\"Document\", generate_series(1, 249) n WHERE \"AppId\" = {0}", invoice.Id);
#pragma warning restore EF1003
        });
        app.Queries.Take();
        var export = await app.ExportMayAsync(company, admin);
        Assert.Equal((AuditExportState.Done, 250), (export.State, export.Documents));
        Assert.InRange(app.Queries.Take(), 1, 200);
    }

    // ------------------------------------------------------------------------------------------------------------- rights and API

    [DatabaseFact]
    public async Task The_role_for_an_auditor_reads_and_exports_and_changes_nothing()
    {
        var (company, admin, _) = await StartAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().EnableAsync(ModuleIds.Bank, withRequirements: true));
        using (var page = app.ClientAs(admin))
        {
            Assert.Contains("Die Rolle liest Belege, Kontakte, Artikel, Zahlungen und Bankums\u00e4tze und \u00e4ndert nichts. Personal, Projekte, Service, Dokumentenablage und E-Mails sieht sie nicht.", WebUtility.HtmlDecode(await page.GetStringAsync("/tax/AuditExport")), StringComparison.Ordinal);
        }

        var role = await app.AuditAsync(admin, a => a.MakeRoleAsync());
        Assert.Equal(role.Id, (await app.AuditAsync(admin, a => a.MakeRoleAsync())).Id);
        Assert.Contains(TaxModule.Audit, role.Rights);
        Assert.Contains(TaxModule.Read, role.Rights);
        Assert.DoesNotContain(TaxModule.Lock, role.Rights);
        Assert.DoesNotContain(TaxModule.Manage, role.Rights);
        Assert.Contains("invoicing.read", role.Rights);

        // the movements of the bank too; the audit log of the company, staff, automations and mails stay closed
        Assert.Contains(Contracts.Bank.BankRights.Read, role.Rights);
        Assert.DoesNotContain(KernelRights.AuditRead, role.Rights);
        Assert.DoesNotContain(role.Rights, r => r.StartsWith("people.", StringComparison.Ordinal) || r.StartsWith("automation", StringComparison.Ordinal) || r.StartsWith("mail.", StringComparison.Ordinal));
        Assert.DoesNotContain(role.Rights, r => r.EndsWith(".write", StringComparison.Ordinal) || r.EndsWith(".issue", StringComparison.Ordinal));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => app.AuditAsync(TestActors.Person(company, TaxModule.Read, TaxModule.Audit), a => a.MakeRoleAsync())));
    }

    [DatabaseFact]
    public async Task With_the_role_for_an_auditor_nobody_reads_staff_data_anywhere()
    {
        const string name = "Quittenbaum";
        var (company, admin, contact) = await StartAsync();
        foreach (var module in new[] { ModuleIds.Bank, ModuleIds.Staff, ModuleIds.Reports, ModuleIds.Projects, ModuleIds.Service, ModuleIds.Documents, ModuleIds.Pos })
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().EnableAsync(module, withRequirements: true));
        }

        var employee = await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Staff.Business.EmployeeService>().CreateAsync(
            new Contracts.Staff.EmployeeInput { FirstName = "Test", LastName = name, Email = "quittenbaum@example.com", VacationDays = 30, WeeklyHours = 40 }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Staff.Business.AbsenceService>().RequestAsync(
            employee.Id, new Contracts.Staff.AbsenceInput { Kind = MatBiz.Domain.Staff.AbsenceKind.Vacation, FromDate = InMay(4), ToDate = InMay(5) }));
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var role = await app.AuditAsync(admin, a => a.MakeRoleAsync());

        // projects and service orders say who worked when, the filed documents can be anything
        string[] open = ["bank", "contacts", "invoicing", "items", "payments", "pos", "reports", "tax"];
        Assert.Subset(open.Concat(["purchasing", "sales", "stock", "production", "subscriptions", "tracking", "used"]).ToHashSet(), role.Rights.Select(r => r.Split('.')[0]).ToHashSet());
        Assert.Superset(open.ToHashSet(), role.Rights.Select(r => r.Split('.')[0]).ToHashSet());
        using var auditor = app.ClientAs(TestActors.Person(company, [.. role.Rights]));
        using var boss = app.ClientAs(admin);

        // closed doors: the log of the company and the staff
        const string api = "/api/apps/v1/";
        foreach (var path in new[]
                 {
                     "/Settings/Audit", api + "audit", api + "audit?source=staff", api + $"audit/records/staff.employee/{employee.Id}",
                     "/staff", "/staff/Employees", $"/staff/Employees/Details?id={employee.Id}", "/staff/Absences", "/staff/Absences?view=calendar",
                     api + "staff/employees", api + $"staff/employees/{employee.Id}", api + $"staff/employees/{employee.Id}/sessions", api + "staff/years/2026", api + "staff/absences", api + "staff/calendar/2026/5",
                     "/projects", "/service/Orders", api + "service/orders", "/documents",
                 })
        {
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await auditor.GetAsync(path)).StatusCode));
        }

        // and what everybody opens names nobody: the administrator finds the employee there, so the test looks in the right place
        foreach (var (path, found) in new[]
                 {
                     (api + "changes", true), (api + "search?q=Quitten", true), ("/Search?q=Quitten", true), (api + "records/staff.employee?q=Quitten", true),
                     (api + "todos", false), ("/Todos", false), (api + "home", false), ("/", false), (api + "reports/facts", false), ("/reports", false), ("/reports/Facts", false),
                 })
        {
            using var answer = await auditor.GetAsync(path);
            var body = WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
            Assert.DoesNotContain(employee.Id.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(name, body, StringComparison.OrdinalIgnoreCase);
            if (found)
            {
                Assert.Contains(employee.Id.ToString(), await boss.GetStringAsync(path), StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.DoesNotContain("staff.", await auditor.GetStringAsync(api + "changes"), StringComparison.Ordinal);
        Assert.DoesNotContain("staff", await auditor.GetStringAsync(api + "home"), StringComparison.Ordinal);

        // the history of a document needs no more than the right to read it
        Assert.Contains("Verlauf", await auditor.GetStringAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_api_knows_the_rights_the_company_and_the_switch()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var export = await app.ExportMayAsync(company, admin);
        var version = await app.ProcedureAsync(admin, p => p.GenerateAsync());
        using var reader = app.ClientAs(TestActors.Person(company, TaxModule.Read));
        foreach (var path in new[]
                 {
                     "audit-exports", $"audit-exports/{export.Id}", $"audit-exports/{export.Id}/file", "procedure", "procedure/versions", $"procedure/versions/{version.Id}/file", "locks/next", "locks/verify", "integrity",
                 })
        {
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await reader.GetAsync(TaxApi + path)).StatusCode));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(TaxApi + "locks", PeriodKit.May)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(TaxApi + "audit-exports", InputOfMay)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync(TaxApi + "integrity?from=2026-05-01&to=2026-05-31", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(TaxApi + "procedure/versions", new ProcedureVersionInput())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(TaxApi + "locks?year=2026")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(TaxApi + "retention")).StatusCode);

        using var client = app.ClientAs(admin);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(TaxApi + "integrity?from=2026-05-01&to=2026-05-31", null)).StatusCode);
        var locked = await (await client.PostAsJsonAsync(TaxApi + "locks", PeriodKit.May)).Content.ReadFromJsonAsync<PeriodLockDto>(PageKit.Json);
        Assert.Equal((5, 1), (locked!.Month, locked.Documents));
        var zip = await client.GetAsync(TaxApi + $"audit-exports/{export.Id}/file");
        Assert.Equal(("application/zip", export.Size), (zip.Content.Headers.ContentType!.MediaType, (await zip.Content.ReadAsByteArrayAsync()).LongLength));
        Assert.Equal("%PDF"u8.ToArray(), (await client.GetByteArrayAsync(TaxApi + $"procedure/versions/{version.Id}/file"))[..4]);

        // another company sees nothing of it
        var (_, stranger, _) = await StartAsync("Fremd");
        using var other = app.ClientAs(stranger);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(TaxApi + $"audit-exports/{export.Id}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(TaxApi + $"procedure/versions/{version.Id}/file")).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<PageResult<AuditExportDto>>(TaxApi + "audit-exports", PageKit.Json))!.Total);
        Assert.Equal("[]", await other.GetStringAsync(TaxApi + "locks?year=2026"));

        await app.WhileOffAsync(company, ModuleIds.Tax, async () =>
        {
            foreach (var path in new[] { "locks?year=2026", "procedure", "audit-exports", "retention" })
            {
                var answer = await client.GetAsync(TaxApi + path);
                Assert.Equal((path, HttpStatusCode.NotFound), (path, answer.StatusCode));
                Assert.Contains("module_off", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }
        });
    }

    [DatabaseFact]
    public async Task The_pages_open_for_whoever_may_and_for_nobody_else()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.LockAsync(admin, PeriodKit.May);
        string[] pages = ["/tax/Locks?verify=true", "/tax/Retention", "/tax/Procedure", "/tax/ProcedureText?section=control", "/tax/AuditExport", "/tax/Confirm?run=" + (await app.CheckMayAsync(admin)).Id + "&code=numbers"];
        foreach (var language in new[] { "de", "en" })
        {
            using var client = app.ClientAs(admin with { Language = language });
            foreach (var page in pages)
            {
                var answer = await client.GetAsync(page);
                var html = await answer.Content.ReadAsStringAsync();
                Assert.Equal((page, HttpStatusCode.OK), (page, answer.StatusCode));
                Assert.DoesNotContain(">tax.", html, StringComparison.Ordinal);
            }
        }

        using var reader = app.ClientAs(TestActors.Person(company, TaxModule.Read));
        var opened = await Task.WhenAll(pages.Select(async p => (await reader.GetAsync(p)).StatusCode == HttpStatusCode.OK));
        Assert.Equal([true, true, false, false, false, false], opened);

        // who only reads the tax sees which months are closed, and no button
        var locks = await reader.GetStringAsync("/tax/Locks");
        Assert.Contains("data-lock=\"2026-05\"", locks, StringComparison.Ordinal);
        Assert.DoesNotContain("tax-lock-check", locks, StringComparison.Ordinal);
        Assert.DoesNotContain("tax-lock-verify", locks, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Column(ProcedureSectionDto section, int column) => section.Tables[0].Rows.Select(r => r[column]);
}
