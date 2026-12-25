using System.Text.RegularExpressions;
using MatBill.Domain.Billing;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Used;

/// <summary>What the tests of used goods (E-01) do over and over: a company with the module on, pieces, vouchers, invoices, margins.</summary>
internal static partial class UsedKit
{
    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex Ids();

    /// <summary>A text without its ids: they are random, so the digits of a price can stand in one by chance.</summary>
    public static string WithoutIds(string text) => Ids().Replace(text, "id");

    /// <summary>The API of the module.</summary>
    public const string UsedApi = "/api/apps/v1/used/";

    /// <summary>The month of the tests.</summary>
    public static readonly MarginQuery June = new(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

    /// <summary>2 % for paying within ten days.</summary>
    public static DocumentInput WithDiscount(DocumentInput input) => input with { CashDiscountPercent = 2m, CashDiscountDays = 10 };

    public static async Task<long> UsedCompanyAsync(this InvoicingFactory app, bool requireVoucher = true, string country = "DE")
    {
        var company = await app.CompanyAsync("Gebraucht", country);
        await app.SwitchAsync(company, on: true);
        if (!requireVoucher)
        {
            await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
                ModuleIds.Used, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { ["used.requireVoucher"] = "false" })));
        }

        return company;
    }

    public static Task SwitchAsync(this InvoicingFactory app, long company, bool on) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var modules = sp.GetRequiredService<ModuleSwitchService>();
        if (on)
        {
            await modules.EnableAsync(ModuleIds.Used, withRequirements: true);
        }
        else
        {
            await modules.DisableAsync(ModuleIds.Used);
        }
    });

    /// <summary>An item sold for <paramref name="gross"/>, tax included.</summary>
    public static Task<Guid> ItemAsync(this InvoicingFactory app, BizActor actor, string name, decimal gross, ItemKind kind = ItemKind.Goods, string? number = null) => app.AsAsync(actor, async sp =>
        (await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Number = number, Name = name, Kind = kind, SalesPrice = gross, PriceMode = Domain.PriceMode.Gross, TracksStock = false })).Id);

    public static Task<T> PiecesAsync<T>(this InvoicingFactory app, BizActor actor, Func<UsedItemService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<UsedItemService>()));

    public static Task<T> MarginAsync<T>(this InvoicingFactory app, BizActor actor, Func<MarginService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<MarginService>()));

    public static async Task<UsedItemDto> PieceAsync(this InvoicingFactory app, BizActor actor, Guid item) => (await app.PiecesAsync(actor, p => p.GetAsync(item)))!;

    /// <summary>A single used piece under the margin scheme.</summary>
    public static async Task<Guid> SinglePieceAsync(this InvoicingFactory app, BizActor actor, string name, decimal gross, Func<UsedItemInput, UsedItemInput>? change = null)
    {
        var item = await app.ItemAsync(actor, name, gross);
        var input = new UsedItemInput { Condition = "gebraucht", SerialNumber = "SN-1", IsUnique = true, MarginScheme = true };
        await app.PiecesAsync(actor, p => p.SaveAsync(item, change?.Invoke(input) ?? input));
        return item;
    }

    /// <summary>A draft of a voucher over one piece.</summary>
    public static async Task<DocumentDto> VoucherDraftAsync(this InvoicingFactory app, BizActor actor, Guid item, decimal price, DateOnly? date = null)
    {
        var seller = await app.CustomerAsync(actor);
        return await app.AsAsync(actor, sp => sp.GetRequiredService<VoucherDrafts>().CreateAsync(seller, date ?? PaymentsFactory.Today.AddDays(-5), [(item, price)]));
    }

    /// <summary>An issued voucher over one piece.</summary>
    public static async Task<DocumentDto> BuyAsync(this InvoicingFactory app, BizActor actor, Guid item, decimal price, DateOnly? date = null) =>
        await app.ActAsync(actor, await app.VoucherDraftAsync(actor, item, price, date), VoucherActions.Issue);

    /// <summary>A bought single piece, for 249.00 unless said otherwise.</summary>
    public static async Task<Guid> BoughtAsync(this InvoicingFactory app, BizActor actor, string name = "Thorens TD 160", decimal gross = 449m, decimal cost = 249m)
    {
        var item = await app.SinglePieceAsync(actor, name, gross);
        await app.BuyAsync(actor, item, cost);
        return item;
    }

    /// <summary>A draft over items as the editor writes them, one of each.</summary>
    public static async Task<DocumentDto> SaleDraftAsync(
        this InvoicingFactory app, BizActor actor, string type, Guid[] items, Func<DocumentInput, DocumentInput>? change = null, params DocumentLineInput[] more)
    {
        var input = await app.InputAsync(actor, type, await app.CustomerAsync(actor));
        return await app.AsAsync(actor, async sp =>
        {
            var editor = sp.GetRequiredService<IDocumentEditor>();
            var lines = new List<DocumentLineInput>();
            foreach (var item in items)
            {
                lines.Add(await editor.ResolveLineAsync(type, input, item, 1m));
            }

            var whole = input with { Lines = [.. lines, .. more] };
            return await sp.GetRequiredService<IDocuments>().CreateAsync(type, change?.Invoke(whole) ?? whole);
        });
    }

    /// <summary>An issued invoice over items.</summary>
    public static async Task<DocumentDto> SellAsync(this InvoicingFactory app, BizActor actor, params Guid[] items) =>
        await app.IssueAsync(actor, await app.SaleDraftAsync(actor, InvoicingDocuments.Invoice, items));

    /// <summary>The entries of June 2026, the oldest first.</summary>
    public static async Task<List<MarginRecordDto>> EntriesAsync(this InvoicingFactory app, BizActor actor, MarginQuery? query = null) =>
        [.. (await app.MarginAsync(actor, m => m.ListAsync(query ?? June))).Items.Reverse()];

    public static Task<MarginTotals> TotalsAsync(this InvoicingFactory app, BizActor actor, MarginQuery? query = null) => app.MarginAsync(actor, m => m.TotalsAsync(query ?? June));

    /// <summary>The codes of what stops <paramref name="call"/>.</summary>
    public static async Task<IReadOnlyList<string>> ProblemsAsync(Func<Task> call)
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
        catch (Contracts.BizException ex)
        {
            return [ex.Code];
        }
    }

    /// <summary>The page of the list of all pieces.</summary>
    public static Task<PageResult<UsedItemDto>> ListAsync(this InvoicingFactory app, BizActor actor, params (string Filter, string Value)[] filters) => app.PiecesAsync(actor, p => p.ListAsync(
        new ListRequest { Filters = filters.ToDictionary(f => f.Filter, f => f.Value) }));
}
