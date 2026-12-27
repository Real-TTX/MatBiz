using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The check of numbers and hashes (S-03), and how long things are kept.</summary>
[Collection(TaxCollection.Name)]
public sealed class IntegrityTests(TaxFactory app)
{
    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Pr\u00fcfung");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }

    [DatabaseFact]
    public async Task The_integrity_check_reports_each_point_with_its_documents()
    {
        var (company, admin, contact) = await StartAsync();
        await app.VendorsAsync(admin);
        var changed = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var gone = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        var bare = await app.InvoiceOnAsync(admin, contact, InMay(6), 300m);
        var undecided = await app.InvoiceOnAsync(admin, contact, InMay(7), 400m);
        var clean = await app.CheckMayAsync(admin);
        Assert.True(clean.Passed);
        Assert.Equal([IntegrityCodes.Numbers, IntegrityCodes.Hashes, IntegrityCodes.Papers, IntegrityCodes.Cases, IntegrityCodes.Drafts], clean.Points.Select(p => p.Code));
        Assert.All(clean.Points, p => Assert.True(p.Passed, p.Title));
        Assert.Equal(4, clean.Documents);

        await app.DraftOnAsync(admin, contact, InMay(8), 1m);
        var draft = await app.CheckMayAsync(admin);
        Assert.Equal((true, false, 1), (draft.Passed, Point(draft, IntegrityCodes.Drafts).Blocks, Point(draft, IntegrityCodes.Drafts).Count));

        await app.TamperAsync(company, async (d, db) =>
        {
            await d.Where(x => x.AppId == changed.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ContactName, "Jemand"));
            await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == bare.Id).ExecuteDeleteAsync();
            await db.Set<DocumentLine>().Where(l => d.Any(x => x.AppId == undecided.Id && x.Id == l.DocumentId)).ExecuteUpdateAsync(s => s.SetProperty(l => l.TaxCase, (string?)null));
            await db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == gone.Id).ExecuteDeleteAsync();
            await db.Set<DocumentLine>().Where(l => d.Any(x => x.AppId == gone.Id && x.Id == l.DocumentId)).ExecuteDeleteAsync();
            await d.Where(x => x.AppId == gone.Id).ExecuteDeleteAsync();
        });
        var found = await app.CheckMayAsync(admin);
        Assert.False(found.Passed);
        Assert.Equal(gone.Number, Assert.Single(Point(found, IntegrityCodes.Numbers).Items).Text);
        Assert.Equal([changed.Number!, undecided.Number!], Point(found, IntegrityCodes.Hashes).Items.Select(i => i.Text));
        Assert.StartsWith(bare.Number!, Assert.Single(Point(found, IntegrityCodes.Papers).Items).Text, StringComparison.Ordinal);
        Assert.Equal(undecided.Number, Assert.Single(Point(found, IntegrityCodes.Cases).Items).Text);
        Assert.All(found.Points.SelectMany(p => p.Items), i => Assert.NotNull(i.Href));

        // the check of the return has the point too, and every run is kept
        var check = await app.ReturnsAsync(admin, r => r.CheckAsync(TaxFactory.May));
        Assert.Equal((false, 3), (check.Points.Single(p => p.Code == TaxCheckCodes.Hashes).Passed, check.Points.Single(p => p.Code == TaxCheckCodes.Hashes).Count));
        Assert.Equal([false, true, true], (await app.AsAsync(admin, sp => sp.GetRequiredService<IntegrityService>().RunsAsync(new Contracts.Lists.PageQuery(1, 10)))).Items.Select(r => r.Passed));
    }

    [DatabaseFact]
    public async Task A_number_that_was_given_out_of_order_is_a_finding()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var second = await app.InvoiceOnAsync(admin, contact, InMay(5), 200m);
        await app.TamperAsync(company, (d, _) => d.Where(x => x.AppId == second.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IssuedAt, x => x.IssuedAt!.Value.AddDays(-2))));
        var item = Assert.Single(Point(await app.CheckMayAsync(admin), IntegrityCodes.Numbers).Items);
        Assert.StartsWith(second.Number!, item.Text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_original_of_a_supplier_has_to_be_there_and_unchanged()
    {
        var (company, admin, _) = await StartAsync();
        await app.VendorsAsync(admin);
        var paper = await app.ApprovedAsync(admin, new SupplierPaper { Number = "S-1" });
        var (from, to) = (new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));
        Task<IntegrityDto> CheckAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<IntegrityService>().CheckAsync(from, to));
        Assert.True((await CheckAsync()).Passed);

        // the row of the file names other bytes than the ones the invoice came with
        await app.TamperAsync(company, (_, db) => db.Set<StoredFile>().Where(f => f.Purpose != "x").ExecuteUpdateAsync(s => s.SetProperty(f => f.Sha256, new string('a', 64))));
        var item = Assert.Single(Point(await CheckAsync(), IntegrityCodes.Papers).Items);
        Assert.StartsWith(paper.Number!, item.Text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Only_who_closes_or_audits_checks_and_nobody_sees_another_company()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await Assert.ThrowsAsync<BizException>(() => app.CheckMayAsync(TestActors.Person(company, TaxModule.Read)));
        var auditor = await app.CheckMayAsync(TestActors.Person(company, TaxModule.Read, TaxModule.Audit));
        Assert.Equal(1, auditor.Documents);
        Assert.Equal("range_invalid", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(admin, sp =>
            sp.GetRequiredService<IntegrityService>().CheckAsync(new DateOnly(2025, 1, 1), new DateOnly(2026, 5, 31))))).Code);

        var (_, other, _) = await StartAsync();
        Assert.Equal(0, (await app.CheckMayAsync(other)).Documents);
        Assert.Null(await app.LocksAsync(other, l => l.NextAsync()));
    }

    [DatabaseFact]
    public async Task A_record_inside_its_retention_period_reports_retained_until()
    {
        var (company, admin, contact) = await StartAsync();
        var invoice = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        var draft = await app.DraftOnAsync(admin, contact, InMay(5), 100m);
        Task<DateOnly?> UntilAsync(string type, Guid id) => app.AsAsync(admin, sp => sp.GetRequiredService<IRetention>().RetainedUntilAsync(new Contracts.Records.RecordRef(type, id)));
        Assert.Equal(new DateOnly(2034, 12, 31), await UntilAsync(DocumentRecord.Type, invoice.Id));
        Assert.Equal(new DateOnly(2034, 12, 31), await UntilAsync(invoice.TypeId, invoice.Id));
        Assert.Equal(new DateOnly(2034, 12, 31), await UntilAsync("contacts.contact", contact));
        Assert.Null(await UntilAsync(DocumentRecord.Type, draft.Id));
        Assert.Null(await UntilAsync("contacts.contact", await app.CustomerAsync(admin)));

        var overview = await app.AsAsync(admin, sp => sp.GetRequiredService<RetentionService>().OverviewAsync());
        var year = Assert.Single(overview.Years);
        Assert.Equal((2026, 1, new DateOnly(2034, 12, 31), 0), (year.Year, year.Vouchers, year.VouchersUntil, year.Letters));
        Assert.All(overview.Rules, r => Assert.True(r.ToCheck));

        await app.WhileOffAsync(company, Contracts.Modules.ModuleIds.Tax, async () => Assert.Null(await UntilAsync(DocumentRecord.Type, invoice.Id)));
    }

    private static IntegrityFindingDto Point(IntegrityDto dto, string code) => dto.Points.Single(p => p.Code == code);
}
