using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Stock;
using MatBiz.Domain;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Pricelists;

/// <summary>What the tests of price lists, credit limits and bins (E-15) do over and over.</summary>
internal static class PricelistKit
{
    /// <summary>The API of the module.</summary>
    public const string ListApi = "/api/apps/v1/pricelists/";

    /// <summary>A company with the module on, and its administrator.</summary>
    public static async Task<BizActor> WholesaleAsync(this InvoicingFactory app, bool stock = false, string country = "DE")
    {
        var admin = TestActors.Admin(await app.CompanyAsync("Handel", country));
        await app.TurnAsync(admin, ModuleIds.Pricelists, true);
        if (stock)
        {
            await app.TurnAsync(admin, ModuleIds.Stock, true);
            await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = "HAUPT", Name = "Hauptlager" }));
        }

        return admin;
    }

    public static Task TurnAsync(this BizFactory app, BizActor admin, string module, bool on) => app.AsAsync(admin, async sp =>
    {
        var modules = sp.GetRequiredService<ModuleSwitchService>();
        if (on)
        {
            await modules.EnableAsync(module, withRequirements: true);
        }
        else
        {
            await modules.DisableAsync(module);
        }
    });

    /// <summary>Stores settings of a module, or with <c>core</c> those of the kernel.</summary>
    public static async Task SettingsAsync(this BizFactory app, BizActor admin, string module, params (string Key, string? Value)[] values) =>
        Assert.Empty((await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
            module, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))))).Errors);

    public static Task LimitModeAsync(this BizFactory app, BizActor admin, string mode) => app.SettingsAsync(admin, ModuleIds.Pricelists, (PricelistsModule.LimitModeKey, mode));

    /// <summary>An article without a stock.</summary>
    public static Task<Guid> ArticleAsync(this BizFactory app, BizActor admin, string name, decimal? price, string? number = null, PriceMode mode = PriceMode.Net, ItemKind kind = ItemKind.Goods) =>
        app.AsAsync(admin, async sp => (await sp.GetRequiredService<ItemService>().CreateAsync(
            new ItemInput { Number = number, Name = name, Kind = kind, SalesPrice = price, PriceMode = mode, TracksStock = false })).Id);

    public static Task<T> ListsAsync<T>(this BizFactory app, BizActor actor, Func<PriceListService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PriceListService>()));

    public static Task ListsAsync(this BizFactory app, BizActor actor, Func<PriceListService, Task> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PriceListService>()));

    public static Task<T> CreditsAsync<T>(this BizFactory app, BizActor actor, Func<CreditService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<CreditService>()));

    public static Task<T> BinsAsync<T>(this BizFactory app, BizActor actor, Func<BinService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<BinService>()));

    public static Task BinsAsync(this BizFactory app, BizActor actor, Func<BinService, Task> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<BinService>()));

    /// <summary>A price list with prices from one piece on.</summary>
    public static async Task<PriceListDto> PriceListAsync(this BizFactory app, BizActor admin, string code, Func<PriceListInput, PriceListInput>? change = null, params (Guid Item, decimal Price)[] prices)
    {
        var input = new PriceListInput { Code = code, Name = "Liste " + code };
        var list = await app.ListsAsync(admin, l => l.SaveAsync(change?.Invoke(input) ?? input));
        foreach (var (item, price) in prices)
        {
            await app.PriceAsync(admin, list.Id, item, price);
        }

        return (await app.ListsAsync(admin, l => l.FindAsync(list.Id)))!;
    }

    public static Task<PriceListLineDto> PriceAsync(this BizFactory app, BizActor admin, Guid list, Guid item, decimal price, decimal quantity = 1m) =>
        app.ListsAsync(admin, l => l.SaveLineAsync(list, new PriceListLineInput { ItemId = item, Price = price, MinQuantity = quantity }));

    public static Task<PriceListAssignmentDto> ForContactAsync(this BizFactory app, BizActor admin, Guid list, Guid contact, int rank = 1) =>
        app.ListsAsync(admin, l => l.AssignAsync(list, new PriceListAssignmentInput { ContactId = contact, Rank = rank }));

    public static Task<PriceListAssignmentDto> ForGroupAsync(this BizFactory app, BizActor admin, Guid list, string group, int rank = 1) =>
        app.ListsAsync(admin, l => l.AssignAsync(list, new PriceListAssignmentInput { PriceGroup = group, Rank = rank }));

    /// <summary>The line the editor makes of an item for a contact, as every page, the API and the desktop client ask for it.</summary>
    public static async Task<DocumentLineInput> LineOfAsync(
        this InvoicingFactory app, BizActor actor, Guid contact, Guid item, decimal quantity = 1m, decimal? typed = null, Func<DocumentInput, DocumentInput>? change = null, string type = SalesDocuments.Quote)
    {
        var input = await app.InputAsync(actor, type, contact);
        return await app.AsAsync(actor, sp => sp.GetRequiredService<IDocumentEditor>().ResolveLineAsync(type, change?.Invoke(input) ?? input, item, quantity, typed));
    }

    public static async Task<decimal> PriceOfAsync(this InvoicingFactory app, BizActor actor, Guid contact, Guid item, decimal quantity = 1m, Func<DocumentInput, DocumentInput>? change = null) =>
        (await app.LineOfAsync(actor, contact, item, quantity, change: change)).UnitPrice;

    /// <summary>A draft of an order over <paramref name="net"/> before 19 % tax.</summary>
    public static async Task<DocumentDto> OrderDraftAsync(this InvoicingFactory app, BizActor actor, Guid contact, decimal net, decimal quantity = 1m, Func<DocumentInput, DocumentInput>? change = null)
    {
        var input = await app.InputAsync(actor, SalesDocuments.Order, contact, InvoicingFactory.Line("Ware", quantity, net / quantity));
        return await app.DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Order, change?.Invoke(input) ?? input));
    }

    public static async Task<DocumentDto> ConfirmedAsync(this InvoicingFactory app, BizActor actor, Guid contact, decimal net, decimal quantity = 1m, Func<DocumentInput, DocumentInput>? change = null) =>
        await app.ActAsync(actor, await app.OrderDraftAsync(actor, contact, net, quantity, change), OrderActions.Confirm);

    public static Task<CreditStateDto> LimitAsync(this BizFactory app, BizActor admin, Guid contact, decimal? limit, string? blocked = null, long? revision = null) =>
        app.CreditsAsync(admin, c => c.SaveAsync(contact, new CreditInput { CreditLimit = limit, IsBlocked = blocked is not null, BlockReason = blocked, Revision = revision }));

    public static async Task<CreditStateDto> CreditOfAsync(this BizFactory app, BizActor admin, Guid contact) => (await app.CreditsAsync(admin, c => c.FindAsync(contact)))!;

    /// <summary>The problems of the credit a document shows, and whether each stops it.</summary>
    public static (string Code, bool Blocking)[] CreditProblemsOf(DocumentDto document) =>
        [.. document.Problems.Where(p => p.Code is CreditProblems.LimitExceeded or CreditProblems.DeliveryBlocked or CreditProblems.Unknown).Select(p => (p.Code, p.Blocking))];

    /// <summary>The codes of what stops <paramref name="call"/>.</summary>
    public static async Task<string[]> StoppedAsync(Func<Task> call)
    {
        try
        {
            await call();
            return [];
        }
        catch (DocumentProblemsException ex)
        {
            return [.. ex.Problems.Select(p => p.Code)];
        }
        catch (BizException ex)
        {
            return [ex.Code];
        }
    }
}
