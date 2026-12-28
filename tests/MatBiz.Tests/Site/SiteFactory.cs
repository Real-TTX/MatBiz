using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Site.Business;
using MatBiz.Site.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Site;

/// <summary>The app of the tests of construction sites (E-07): the module with the real contacts, items, orders and invoices; every test has a company of its own, on 15 June 2026.</summary>
public sealed class SiteFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string SiteApi = "/api/apps/v1/site/";

    /// <summary>A company with the module on, and an administrator of it.</summary>
    public async Task<(long Company, BizActor Admin)> SiteCompanyAsync()
    {
        GoTo(Today);
        var company = await CompanyAsync("Bau");
        await SwitchAsync(company, true);
        return (company, TestActors.Admin(company));
    }

    /// <summary>The clock at ten in the morning (UTC) of <paramref name="day"/>.</summary>
    public void GoTo(DateOnly day) => Clock.AdjustTime(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    /// <summary>Switches the module on or off.</summary>
    public Task SwitchAsync(long company, bool on) => AsAsync(TestActors.Admin(company), async sp =>
    {
        var switches = sp.GetRequiredService<ModuleSwitchService>();
        if (on)
        {
            await switches.EnableAsync(ModuleIds.Site, withRequirements: true);
        }
        else
        {
            await switches.DisableAsync(ModuleIds.Site);
        }
    });

    public Task<T> SitesAsync<T>(BizActor actor, Func<SiteService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SiteService>()));

    public Task<T> SheetsAsync<T>(BizActor actor, Func<MeasurementService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<MeasurementService>()));

    public Task<T> BillingAsync<T>(BizActor actor, Func<SiteBillingService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SiteBillingService>()));

    /// <summary>A site that runs since 1 June for a confirmed order; <paramref name="change"/> makes another one of it.</summary>
    public async Task<(SiteDto Site, DocumentDto Order)> SiteAsync(BizActor actor, Func<SiteInput, SiteInput>? change, params DocumentLineInput[] lines)
    {
        var order = await OrderAsync(actor, null, lines.Length == 0 ? [Line("Innenputz", 100m, 20m)] : lines);
        return (await SiteOfAsync(actor, order, change), order);
    }

    /// <summary>A site that runs since 1 June for <paramref name="order"/>.</summary>
    public async Task<SiteDto> SiteOfAsync(BizActor actor, DocumentDto order, Func<SiteInput, SiteInput>? change = null)
    {
        var input = await SitesAsync(actor, s => s.FromOrderAsync(order.Id)) with { Name = "Haus am Deich", StartDate = new DateOnly(2026, 6, 1) };
        var site = await SitesAsync(actor, s => s.SaveAsync(change?.Invoke(input) ?? input));
        return await SitesAsync(actor, s => s.SetStatusAsync(site.Id, SiteStatus.Running));
    }

    /// <summary>A site as it is now.</summary>
    public async Task<SiteDto> NowAsync(BizActor actor, SiteDto site) => (await SitesAsync(actor, s => s.FindAsync(site.Id)))!;

    /// <summary>The input that would save a site as it is.</summary>
    public static SiteInput InputOf(SiteDto s) => new()
    {
        Revision = s.Revision, Name = s.Name, ContactId = s.ContactId, Street = s.Street, PostalCode = s.PostalCode, City = s.City, ManagerId = s.ManagerId, StartDate = s.StartDate,
        WarrantyUntil = s.WarrantyUntil, RetentionPercent = s.RetentionPercent, RetentionDueDate = s.RetentionDueDate, ReverseCharge = s.ReverseCharge, PrivateCustomer = s.PrivateCustomer, Notes = s.Notes,
    };

    /// <summary>A finished sheet with a line for every formula, on the item lines of <paramref name="order"/> in their order; an empty formula leaves one out.</summary>
    public async Task<MeasurementDto> MeasureAsync(BizActor actor, SiteDto site, DocumentDto order, DateOnly day, params string[] formulas)
    {
        var sheet = await SheetAsync(actor, site, day);
        foreach (var (line, formula) in order.Lines.Where(l => l.Kind == Domain.Documents.DocumentLineKind.Item).Zip(formulas).Where(p => p.Second.Length > 0))
        {
            await SheetsAsync(actor, s => s.AddLineAsync(sheet.Id, new MeasurementLineInput { OrderLineId = line.Id, Formula = formula, Location = "Bad" }));
        }

        return await SheetsAsync(actor, s => s.FinalizeAsync(sheet.Id));
    }

    /// <summary>A finished sheet with extra work.</summary>
    public async Task<MeasurementDto> ExtraAsync(BizActor actor, SiteDto site, DateOnly day, string what, string formula, decimal? price)
    {
        var sheet = await SheetAsync(actor, site, day);
        await SheetsAsync(actor, s => s.AddLineAsync(sheet.Id, new MeasurementLineInput { Description = what, Formula = formula, Unit = "Std.", UnitPrice = price }));
        return await SheetsAsync(actor, s => s.FinalizeAsync(sheet.Id));
    }

    /// <summary>An empty sheet.</summary>
    public Task<MeasurementDto> SheetAsync(BizActor actor, SiteDto site, DateOnly? day = null) =>
        SheetsAsync(actor, s => s.SaveAsync(new MeasurementInput { SiteId = site.Id, Title = "Erdgeschoss", MeasureDate = day }));

    public Task<SiteBillingDto> ProgressAsync(BizActor actor, SiteDto site, bool again = false) => BillingAsync(actor, b => b.DraftAsync(site.Id, new SiteBillingInput { Again = again }));

    public Task<SiteBillingDto> FinalAsync(BizActor actor, SiteDto site) => BillingAsync(actor, b => b.DraftAsync(site.Id, new SiteBillingInput { Kind = SiteInvoiceKind.Final }));

    public Task<SiteBillingPreviewDto> PreviewAsync(BizActor actor, SiteDto site, SiteInvoiceKind kind = SiteInvoiceKind.Progress) =>
        BillingAsync(actor, b => b.PreviewAsync(site.Id, new SiteBillingInput { Kind = kind }));

    /// <summary>A progress invoice over what is new, issued, and the news of it handed out.</summary>
    public async Task<DocumentDto> IssueProgressAsync(BizActor actor, SiteDto site) => await IssueAsync(actor, (await ProgressAsync(actor, site)).Invoice);

    /// <summary>The final invoice, issued, and the news of it handed out.</summary>
    public async Task<DocumentDto> IssueFinalAsync(BizActor actor, SiteDto site) => await IssueAsync(actor, (await FinalAsync(actor, site)).Invoice);

    public async Task<DocumentDto> IssueAsync(BizActor actor, SiteInvoiceDto draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var issued = await IssueAsync(actor, await GetAsync(actor, draft.DocumentId));
        await DispatchAsync();
        return issued;
    }

    /// <summary>The customer accepts the work.</summary>
    public Task<SiteDto> AcceptAsync(BizActor actor, SiteDto site, DateOnly day) => SitesAsync(actor, s => s.SetStatusAsync(site.Id, SiteStatus.Accepted, day));

    public Task<IReadOnlyList<SiteInvoiceDto>> InvoicesAsync(BizActor actor, SiteDto site) => BillingAsync(actor, b => b.InvoicesAsync(site.Id));

    /// <summary>What an order says is taken, drafted and open of each of its lines.</summary>
    public Task<IReadOnlyList<DocumentOpenQuantity>> OpenAsync(BizActor actor, DocumentDto order) => DocsAsync(actor, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice));

    /// <summary>Changes a draft as somebody does in the editor.</summary>
    public async Task<DocumentDto> EditAsync(BizActor actor, Guid document, Func<DocumentInput, DocumentInput> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var draft = await GetAsync(actor, document);
        return await DocsAsync(actor, d => d.UpdateAsync(document, change(DocumentInputs.From(draft)), draft.Revision));
    }

    /// <summary>Deletes a draft as it is stored now.</summary>
    public async Task DeleteDraftAsync(BizActor actor, Guid invoice)
    {
        var draft = await GetAsync(actor, invoice);
        await AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().DeleteDraftAsync(invoice, draft.Revision));
    }

    /// <summary>How many invoices the company has, drafts too.</summary>
    public async Task<int> InvoiceCountAsync(BizActor actor) => (await DocsAsync(actor, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100))))).Items.Count;

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(BizActor actor, Func<SiteDbContext, Task<T>> read) => AsAsync(actor, sp => read(sp.GetRequiredService<SiteDbContext>()));

    /// <summary>Stores settings of the module.</summary>
    public async Task ConfigureAsync(long company, params (string Key, string? Value)[] values) => Assert.Empty((await AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Site, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))))).Errors);
}

/// <summary>The test classes that share one <see cref="SiteFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SiteCollection : ICollectionFixture<SiteFactory>
{
    public const string Name = "site";
}
