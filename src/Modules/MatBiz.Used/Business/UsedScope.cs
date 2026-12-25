using System.Data.Common;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Used.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Used.Business;

/// <summary>
/// What the services of the module share in one call: the actor, the module's database, the documents of the core and the readers of the other modules, each taken
/// when first needed.
/// </summary>
internal sealed class UsedScope(IServiceProvider services)
{
    /// <summary>The right of the module invoicing to read invoices.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The kind of record of the module items.</summary>
    public const string ItemType = "items.item";

    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public BizActor Actor => Host.Actor;

    public UsedDbContext Db => field ??= services.GetRequiredService<UsedDbContext>();

    public IDocuments Documents => field ??= services.GetRequiredService<IDocuments>();

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<UsedModule>>();

    public ILookups Lookups => field ??= services.GetRequiredService<ILookups>();

    public ITaxProfiles Taxes => field ??= services.GetRequiredService<ITaxProfiles>();

    // which reader answers depends on the company that acts: asked anew each time
    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IReceivablesReader Receivables => services.GetRequiredService<IReceivablesReader>();

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Whether the one who acts sees purchase prices and margins of used goods.</summary>
    public bool SeesMargin => Actor.Has(UsedRights.Margin);

    /// <summary>Demands rights and a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public void Demand(params string[] rights)
    {
        foreach (var right in rights)
        {
            Actor.Demand(right);
        }

        _ = Company;
    }

    /// <summary>MatBiz itself in the actor's company for as long as the result lives: the margins need documents whatever the one who acts may read.</summary>
    public IDisposable AsSystem() => Host.RunAs(BizActor.System(Company));

    /// <summary>The database of the module in the transaction of the document core.</summary>
    public Task<UsedDbContext> JoinAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct) => services.JoinAsync<UsedDbContext>(connection, transaction, ct);

    public Task<CompanyDto> CompanyAsync(CancellationToken ct) => services.GetRequiredService<ICompanyReader>().CurrentAsync(ct);

    /// <summary>The currency of the company.</summary>
    public async Task<string> CurrencyAsync(CancellationToken ct) => (await CompanyAsync(ct)).Currency;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    /// <summary>Whether the company is a small business: it states no tax at all, so nothing is proposed under the margin scheme and no margin has tax in it (to be checked).</summary>
    public async Task<bool> IsSmallBusinessAsync(CancellationToken ct) => (await Taxes.SituationAsync(TaxDirection.Output, null, ct: ct)).CompanySmallBusiness;

    /// <summary>The names of the conditions by their keys, those switched off included. It writes nothing, so a handler may ask.</summary>
    public Task<IReadOnlyDictionary<string, string>> ConditionsAsync(CancellationToken ct) => Lookups.LabelsAsync(UsedNames.ConditionLookup, ct);

    /// <summary>The types of documents that sell to a customer, before the invoice and with it.</summary>
    public static bool IsSale(string typeId) => typeId is Contracts.Sales.SalesDocuments.Quote or Contracts.Sales.SalesDocuments.Order or InvoicingDocuments.Invoice;
}

/// <summary>The errors of the module: a code, a text of the catalogue and the field of the input it belongs to.</summary>
internal static class UsedError
{
    /// <summary>A single piece on another quantity than 1.</summary>
    public const string UniqueQuantity = "used_unique_quantity";

    /// <summary>A single piece an issued invoice sold already.</summary>
    public const string PieceSold = "used_piece_sold";

    /// <summary>A line under the margin scheme whose item is not sold under it.</summary>
    public const string NotMarginItem = "used_not_margin_item";

    /// <summary>A line under the margin scheme whose item has no purchase price.</summary>
    public const string PurchasePriceMissing = "used_purchase_price_missing";

    /// <summary>A line under the margin scheme whose item has no purchase voucher.</summary>
    public const string VoucherMissing = "used_voucher_missing";

    /// <summary>An item under the margin scheme on a line with another tax case (a notice).</summary>
    public const string MarginExpected = "used_margin_expected";

    /// <summary>A line under the margin scheme in another currency than the company's.</summary>
    public const string MarginCurrency = "used_margin_currency";

    /// <summary>A line under the margin scheme with a quantity below zero.</summary>
    public const string MarginNegative = "used_margin_negative";

    /// <summary>A line under the margin scheme on an export (a notice).</summary>
    public const string MarginExport = "used_margin_export";

    /// <summary>A part of a single piece is taken back.</summary>
    public const string PartOfPiece = "used_part_of_piece";

    /// <summary>A voucher over a single piece another voucher brought in already.</summary>
    public const string PieceInStock = "used_piece_in_stock";

    /// <summary>A voucher with another price for several of a kind under the margin scheme: their margins would no longer be right.</summary>
    public const string OtherPrice = "used_other_price";

    /// <summary>A voucher with a price below zero or beyond every amount.</summary>
    public const string VoucherPrice = "used_voucher_price";

    /// <summary>A voucher over a piece that cost nothing (a notice).</summary>
    public const string VoucherWithoutPrice = "used_voucher_without_price";

    public static BizException Of(string code, string key, string? field, params object[] args) => new(code, key, args) { Field = field };

    /// <summary>The trimmed text, null for an empty one, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is null || clean.Length <= max ? clean : throw Of("too_long", "used.Error.TooLong", field, max);
    }

    public static BizException Sold(string? name) => new(PieceSold, "used.Error.PieceSold", name ?? string.Empty) { Field = "Lines" };
}
