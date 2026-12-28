using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Rental;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Rental.Data;
using MatBiz.Stock.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rental;

/// <summary>The app of the tests of the rental (E-12): the module with the real contacts, items, stock and invoices; every test has a company of its own, on 15 June 2026.</summary>
public sealed class RentalFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string RentalApi = "/api/apps/v1/rental/";

    private long _names;

    /// <summary>A company with the module on, and an administrator of it.</summary>
    public async Task<(long Company, BizActor Admin)> RentalCompanyAsync(bool stock = false)
    {
        GoTo(Today);
        var company = await CompanyAsync("Verleih");
        await SwitchAsync(company, ModuleIds.Rental, true);
        await SwitchAsync(company, ModuleIds.Stock, stock);
        return (company, TestActors.Admin(company));
    }

    /// <summary>The clock at ten in the morning (UTC) of <paramref name="day"/>.</summary>
    public void GoTo(DateOnly day) => Clock.AdjustTime(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    /// <summary>Switches a module on or off.</summary>
    public Task SwitchAsync(long company, string module, bool on) => AsAsync(TestActors.Admin(company), async sp =>
    {
        var switches = sp.GetRequiredService<ModuleSwitchService>();
        if (on)
        {
            await switches.EnableAsync(module, withRequirements: true);
        }
        else if (sp.GetRequiredService<IModules>().IsOn(module, company))
        {
            await switches.DisableAsync(module);
        }
    });

    public Task<T> UnitsAsync<T>(BizActor actor, Func<RentalUnitService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<RentalUnitService>()));

    public Task<T> ContractsAsync<T>(BizActor actor, Func<RentalContractService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<RentalContractService>()));

    public Task<T> BillingAsync<T>(BizActor actor, Func<RentalBillingService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<RentalBillingService>()));

    /// <summary>A unit of one piece for 50.00 a day, 200.00 a week and 600.00 a month; <paramref name="change"/> makes another one of it.</summary>
    public Task<RentalUnitDto> UnitAsync(BizActor actor, Func<RentalUnitInput, RentalUnitInput>? change = null)
    {
        var input = new RentalUnitInput { Name = "Zelt " + Interlocked.Increment(ref _names), DayPrice = 50m, WeekPrice = 200m, MonthPrice = 600m, Deposit = 100m };
        return UnitsAsync(actor, u => u.SaveAsync(change?.Invoke(input) ?? input));
    }

    /// <summary>A unit as it is stored now.</summary>
    public async Task<RentalUnitDto> NowAsync(BizActor actor, RentalUnitDto unit) => (await UnitsAsync(actor, u => u.FindAsync(unit.Id)))!;

    /// <summary>A contract as it is stored now.</summary>
    public async Task<RentalContractDto> NowAsync(BizActor actor, RentalContractDto contract) => (await ContractsAsync(actor, c => c.FindAsync(contract.Id)))!;

    /// <summary>A draft for a new customer with one line for each unit, from <paramref name="from"/> to <paramref name="to"/> days from today.</summary>
    public async Task<RentalContractDto> DraftAsync(BizActor actor, int from, int to, RentalCycle cycle, params RentalUnitDto[] units)
    {
        var contact = await CustomerAsync(actor);
        return await ContractsAsync(actor, c => c.SaveAsync(new RentalContractInput
        {
            ContactId = contact, FromDate = Today.AddDays(from), ToDate = Today.AddDays(to), Cycle = cycle, Lines = [.. units.Select(u => new RentalLineInput { UnitId = u.Id })],
        }));
    }

    public async Task<RentalContractDto> ReservedAsync(BizActor actor, int from, int to, RentalCycle cycle, params RentalUnitDto[] units)
    {
        var draft = await DraftAsync(actor, from, to, cycle, units);
        return await ContractsAsync(actor, c => c.ReserveAsync(draft.Id));
    }

    /// <summary>A contract from today whose units are handed out.</summary>
    public async Task<RentalContractDto> OutAsync(BizActor actor, int to, RentalCycle cycle, params RentalUnitDto[] units)
    {
        var reserved = await ReservedAsync(actor, 0, to, cycle, units);
        return await HandOutAsync(actor, reserved);
    }

    public Task<RentalContractDto> HandOutAsync(BizActor actor, RentalContractDto contract, params Guid[] lines) =>
        ContractsAsync(actor, c => c.HandOutAsync(contract.Id, lines.Length == 0 ? null : lines));

    public Task<RentalContractDto> ReturnAsync(BizActor actor, RentalContractDto contract, ReturnInput? input = null) => ContractsAsync(actor, c => c.ReturnAsync(contract.Id, input ?? new ReturnInput()));

    public Task<RentalContractDto> DepositAsync(BizActor actor, RentalContractDto contract, RentalDepositKind kind, decimal amount, string? reason = null, string? taxCase = null) =>
        ContractsAsync(actor, c => c.AddDepositAsync(contract.Id, new DepositInput { Kind = kind, Amount = amount, Reason = reason, InvoiceTaxCase = taxCase }));

    public Task<RentalBillResultDto> BillAsync(BizActor actor, RentalContractDto contract, DateOnly? until = null, bool again = false) => BillingAsync(actor, b => b.BillAsync(contract.Id, until, again: again));

    /// <summary>How many pieces of a unit are free between two days from today.</summary>
    public Task<int> FreeAsync(BizActor actor, RentalUnitDto unit, int from, int to) => UnitsAsync(actor, u => u.FreeAsync(unit.Id, Today.AddDays(from), Today.AddDays(to)));

    /// <summary>Every invoice of the company that is no copy taken back, drafts too.</summary>
    public async Task<IReadOnlyList<DocumentListItem>> InvoicesAsync(BizActor actor) =>
        (await DocsAsync(actor, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100))))).Items;

    /// <summary>Deletes a draft as it is stored now.</summary>
    public async Task DeleteDraftAsync(BizActor actor, Guid invoice)
    {
        var draft = await GetAsync(actor, invoice);
        await AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().DeleteDraftAsync(invoice, draft.Revision));
    }

    /// <summary>A copy of an invoice, as "Kopieren" makes it.</summary>
    public Task<DocumentDto> CopyAsync(BizActor actor, Guid invoice) => AsAsync(actor, async sp =>
        await sp.GetRequiredService<IDocuments>().CreateAsync(InvoicingDocuments.Invoice, await sp.GetRequiredService<IDocumentEditor>().CopyAsync(invoice)));

    /// <summary>Changes the master data of the company.</summary>
    public Task MasterAsync(BizActor actor, Func<CompanyInput, CompanyInput> change) => AsAsync(actor, async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var current = (await companies.CurrentAsync(CancellationToken.None))!;
        await companies.SaveAsync(current.Id, change(current.ToInput()), current.Revision);
    });

    /// <summary>Goods the stock counts, with <paramref name="stock"/> of them there.</summary>
    public async Task<ItemDto> GoodsAsync(BizActor actor, decimal stock)
    {
        var item = await AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Stuhl " + Interlocked.Increment(ref _names), SalesPrice = 24.90m, TracksStock = true }));
        await AsAsync(actor, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = stock, UnitCost = 10m }));
        return item;
    }

    /// <summary>What is there of an item.</summary>
    public async Task<decimal> OnHandAsync(BizActor actor, ItemDto item) => (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))!.OnHand;

    /// <summary>The movements of an item the module made, the oldest first.</summary>
    public async Task<IReadOnlyList<decimal>> MovementsAsync(BizActor actor, ItemDto item) =>
    [
        .. (await AsAsync(actor, sp => sp.GetRequiredService<StockService>().MovementsAsync(ListRequest.Default, item.Id))).Items.Where(m => m.ReferenceType == RentalNames.ContractRecord).Reverse()
            .Select(m => m.Quantity),
    ];

    /// <summary>Runs the hourly job of the module.</summary>
    internal Task JobAsync(long company) => AsAsync(TestActors.System(company), sp => ActivatorUtilities.CreateInstance<RentalJob>(sp).RunAsync(CancellationToken.None));

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>Looks into the tables of the module.</summary>
    internal Task<T> DbAsync<T>(BizActor actor, Func<RentalDbContext, Task<T>> read) => AsAsync(actor, sp => read(sp.GetRequiredService<RentalDbContext>()));

    /// <summary>Stores settings of the module.</summary>
    public async Task ConfigureAsync(long company, params (string Key, string? Value)[] values) => Assert.Empty((await AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Rental, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))))).Errors);

    /// <summary>The code and the field of what <paramref name="call"/> is refused with.</summary>
    public static async Task<(string Code, string? Field)> RefusalAsync(Func<Task> call)
    {
        var ex = await Assert.ThrowsAnyAsync<Contracts.BizException>(call);
        return (ex.Code, ex.Field);
    }
}

/// <summary>The test classes that share one <see cref="RentalFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class RentalCollection : ICollectionFixture<RentalFactory>
{
    public const string Name = "rental";
}
