using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Data;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>
/// Selling. A sale is one issued receipt with its payments and one row of the till, all in one transaction: either everything is there or nothing, and no number is used for nothing. The key
/// of the client makes the same sale sent twice one sale. What was sold is taken back by a counter receipt only.
/// </summary>
public sealed class SaleService
{
    /// <summary>The transition that issues a receipt.</summary>
    internal const string Issue = "issue";

    /// <summary>The transition that takes a receipt back.</summary>
    internal const string TakeBack = "cancel";

    /// <summary>What the key of a cancellation begins with; no client uses it.</summary>
    private const string CancelKey = "cancel:";

    /// <summary>How often a sale waits for the goods of another one.</summary>
    private const int Attempts = 3;

    private readonly PosScope _scope;
    private readonly SaleWork _work;
    private readonly SaleQuotes _quotes;
    private readonly PosStock _stock;

    internal SaleService(PosScope scope, SaleWork work, SaleQuotes quotes, PosStock stock) => (_scope, _work, _quotes, _stock) = (scope, work, quotes, stock);

    private PosDbContext Db => _scope.Db;

    private IDocuments Documents => _scope.Service<IDocuments>();

    /// <summary>
    /// Whether receipts of the company are only practice: the law of its country asks for a signature and nobody signs (X-05). Germany for now; Austria comes with X-04.
    /// </summary>
    public async Task<bool> IsPracticeAsync(CancellationToken ct = default) =>
        _scope.Actor.CompanyId is not null && IsPracticeIn((await _scope.CompanyAsync(ct)).Country);

    /// <summary>Whether receipts of a company in <paramref name="country"/> would be only practice (null: Germany); asks for no company, so a new one can be told.</summary>
    public bool IsPracticeIn(string? country) => NeedsSignature(country) && !_scope.Service<IReceiptSigner>().Available;

    /// <summary>Whether the settings name a customer for sales without one that cannot be used.</summary>
    public async Task<bool> IsDefaultContactLostAsync(CancellationToken ct = default) =>
        _scope.Settings.Get(PosModule.DefaultContactKey) is { } number && !string.IsNullOrWhiteSpace(number) && _scope.Service<IContactReader>().Available
        && await _quotes.DefaultCustomerAsync(ct) is null or { Status: ContactStatus.Locked };

    /// <summary>Whether the till asks who buys.</summary>
    public bool AsksCustomer => _scope.Settings.GetBool(PosModule.AskCustomerKey) && _scope.Service<IContactReader>().Available && _scope.May(PosScope.ReadContacts);

    // ------------------------------------------------------------------------------------------------------------- selling

    /// <summary>Items for the till and its keys by number, GTIN or name; the one whose number or GTIN is <paramref name="text"/> comes first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ItemRef>> SearchItemsAsync(string? text, int max = 12, CancellationToken ct = default)
    {
        DemandItems();
        return string.IsNullOrWhiteSpace(text) ? [] : await _scope.Service<IItemReader>().SearchAsync(text.Trim(), max, ct: ct);
    }

    /// <summary>An item; null when it is gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<ItemRef?> FindItemAsync(Guid id, CancellationToken ct = default)
    {
        DemandItems();
        return await _scope.Service<IItemReader>().FindAsync(id, ct);
    }

    /// <summary>
    /// What a sale would cost, what stops it, and the change; nothing is saved. The payments of <paramref name="input"/> stand; <paramref name="typed"/> is the one somebody is still typing: it
    /// counts for the change, not for the suggestions.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, and what is wrong with the input itself.</exception>
    public async Task<PosQuoteDto> QuoteAsync(PosSaleInput input, PosTenderInput? typed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Sell);
        using var receipts = _scope.WithReceipts();
        return await _quotes.QuoteAsync(input, typed, ct);
    }

    /// <summary>
    /// Sells: issues the receipt, writes its payments and lets the goods go. The same call with the same <paramref name="clientKey"/> answers with the sale it made; another sale with a key that
    /// was used is refused.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>key_required</c>, <c>key_reused</c>, <c>no_open_shift</c>, <c>total_changed</c>, <c>too_little</c>, <c>too_much</c>, <c>coins</c>, <c>used_item</c>,
    /// <c>price_missing</c>, <c>busy</c>, and what the core of the documents says no to.
    /// </exception>
    public async Task<PosSaleDto> CompleteAsync(PosSaleInput input, string clientKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Sell);
        var key = PosScope.Clean(clientKey, Sale.KeyLength, "Key") ?? throw PosScope.At("key_required", "pos.Error.KeyRequired", "Key");
        if (key.StartsWith(CancelKey, StringComparison.Ordinal))
        {
            throw PosScope.At("invalid", "pos.Error.KeyRequired", "Key");
        }

        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input, BizJson.Options)));
        for (var attempt = 1; ; attempt++)
        {
            if (await ExistingAsync(Db, key, fingerprint, ct) is { } done)
            {
                // the first call may have stopped between the sale and its goods
                await _stock.CatchUpAsync(done, ct: CancellationToken.None);
                return await SavedAsync(done, ct);
            }

            try
            {
                Guid id;
                using (_scope.WithReceipts())
                {
                    id = await Documents.TogetherAsync((work, token) => SellAsync(input, key, fingerprint, work, token), ct);
                }

                // it is sold: a caller who hangs up now does not keep the goods back
                await _stock.CatchUpAsync(id, ct: CancellationToken.None);
                return await SavedAsync(id, ct);
            }
            catch (DbUpdateException ex) when (PosScope.Taken(ex) is not null && attempt < Attempts)
            {
                // the same sale at the same moment at another till was first: the next round finds it
                Db.ChangeTracker.Clear();
            }
            catch (GoodsWaiting waiting)
            {
                // a piece of the same item was sold a moment ago: its number is free or gone only once the stock knows
                Db.ChangeTracker.Clear();
                if (!await _stock.CatchUpAsync(items: waiting.Items, ct: ct) || attempt >= Attempts)
                {
                    throw PosScope.Error("busy", "pos.Error.GoodsWaiting");
                }
            }
        }
    }

    /// <summary>
    /// Takes a whole sale back: a counter receipt with a number of its own, in the shift that is open at the till now; the money goes back the way it came, the goods into the stock. Asked
    /// again it answers with the cancellation that is there.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>not_cancellable</c>, <c>required</c>, <c>too_long</c>, <c>no_open_shift</c>, <c>not_enough_cash</c>, <c>busy</c>.
    /// </exception>
    public async Task<PosSaleDto> CancelAsync(Guid id, PosCancelInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Cancel, PosRights.Sell, PosRights.Read);
        var original = await Db.Sale.AsNoTracking().Include(s => s.Payments).Include(s => s.Register).FirstOrDefaultAsync(s => s.AppId == id, ct) ?? throw NotFound();
        if (original.Kind != TillSaleKind.Sale)
        {
            throw PosScope.Error("not_cancellable", "pos.Error.NotCancellable");
        }

        if (await CancellationOfAsync(Db, original.Id, ct) is { } there)
        {
            return await SavedAsync(there, ct);
        }

        var reason = PosScope.Clean(input.Reason, Sale.ReasonLength, nameof(input.Reason)) ?? throw PosScope.At("required", "pos.Error.CancelReason", nameof(input.Reason));
        if (original.Goods == GoodsState.Pending && !await _stock.CatchUpAsync(original.AppId, ct: ct) && original.TrackedItems.Length > 0 && _scope.Service<IStockBooking>().Available)
        {
            // a piece with a number comes back only once the stock knows that it left
            throw PosScope.Error("busy", "pos.Error.GoodsWaiting");
        }

        var cancellation = await Documents.TogetherAsync((work, token) => TakeBackAsync(original, reason, work, token), ct);
        await _stock.CatchUpAsync(cancellation, ct: CancellationToken.None);
        return await SavedAsync(cancellation, ct);
    }

    /// <summary>Items are named to whoever sells them or puts them on keys.</summary>
    private void DemandItems()
    {
        if (!_scope.May(PosRights.Manage))
        {
            _scope.Demand(PosRights.Sell);
        }
    }

    private async Task<Guid> SellAsync(PosSaleInput input, string key, string fingerprint, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<PosDbContext>(work.Connection, work.Transaction, ct);
        var shift = await OpenShiftAsync(db, r => r.AppId == input.RegisterId, ct);
        if (await ExistingAsync(db, key, fingerprint, ct) is { } done)
        {
            return done;
        }

        var tracked = await HoldTrackedAsync(db, input, ct);
        var basket = await _quotes.BasketAsync(input, ct);
        if (basket.Problems.Count > 0)
        {
            var (_, code, text) = basket.Problems[0];
            throw new BizException(code, "pos.Error.Said", text) { Field = nameof(input.Lines) };
        }

        var (company, now) = (await _scope.CompanyAsync(ct), _scope.Now);
        var language = BizLanguages.Normalize(company.Language);
        using var _ = _work.Begin(new SalePaper { Register = shift.Register.Name, At = HomeClock.Local(new DateTimeOffset(now, TimeSpan.Zero), company.TimeZone) });
        var draft = await Documents.CreateAsync(PosNames.Receipt, basket.Input, ct);
        var payable = draft.Totals.Payable;
        if (draft.Currency != shift.Currency)
        {
            throw PosScope.Error("currency_changed", "pos.Error.CurrencyChanged");
        }

        if (payable < 0m)
        {
            throw PosScope.At("invalid_amount", "pos.Error.Amount", nameof(input.Lines));
        }

        if (input.Total is { } told && told != payable)
        {
            throw PosScope.At("total_changed", "pos.Error.TotalChanged", nameof(input.Total), PosScope.Money(payable, draft.Currency, _scope.Actor.Language));
        }

        var given = input.Payments ?? [];
        if (given.Any(p => !Enum.IsDefined(p.Kind)))
        {
            throw PosScope.At("invalid", "pos.Error.TenderKind", nameof(input.Payments));
        }

        var paid = PosMath.Settle(payable, SaleQuotes.Parts(given), SaleQuotes.CashStep(draft.Currency));
        if (paid.Problem != TenderProblem.None)
        {
            var (code, textKey, args) = _quotes.Refusal(paid, draft.Currency);
            throw PosScope.At(code, textKey, nameof(input.Payments), args);
        }

        var payments = given.Select((p, i) => PosReceiptPrint.Payment(
            p.Kind, paid.Applied[i], p.Amount, PosScope.Clean(p.Reference, SalePayment.ReferenceLength, nameof(p.Reference)), language)).ToList();
        var taxes = SaleQuotes.TaxesOf(draft);
        var started = input.StartedAt is { } at && at.ToUniversalTime() is var utc && utc <= now && utc > now.AddDays(-1) ? utc : now;
        var signature = await SignAsync(shift, TillSaleKind.Sale, null, started, draft.Currency, payable, taxes, payments, ct);
        var training = signature is null && NeedsSignature(company.Country);
        _work.Put(_work.Paper! with
        {
            Payments = payments,
            Change = paid.Change,
            IsTraining = training,
            Signature = signature?.PrintLines ?? [],
            Footer = _scope.Settings.Get(PosModule.ReceiptFooterKey),
        });
        var receipt = await Documents.TransitionAsync(draft.Id, Issue, draft.Revision, ct: ct);
        var sale = new Sale
        {
            AppId = receipt.Id,
            ShiftId = shift.Id,
            RegisterId = shift.RegisterId,
            Kind = TillSaleKind.Sale,
            Number = receipt.Number!,
            ContactAppId = receipt.ContactId,
            ContactName = Cut(receipt.Contact?.Name),
            Currency = receipt.Currency,
            Net = receipt.Totals.Net,
            Tax = receipt.Totals.Tax,
            Rounding = receipt.Totals.Rounding,
            Total = payable,
            Taxes = PosScope.Write(taxes),
            Tendered = paid.Tendered,
            Change = paid.Change,
            StartedDate = started,
            FinishedDate = now,
            ClientKey = key,
            Fingerprint = fingerprint,
            SignatureData = signature is null ? null : PosScope.Write(signature),
            IsTraining = training,
            Goods = await GoodsAsync(input, ct),
            LocationAppId = await _stock.LocationAsync(null, shift.Register.LocationAppId, ct),
            TrackedItems = tracked,
        };
        await AddAsync(db, sale, shift, null, payments, PosEvents.SaleCompleted, ct);
        return sale.AppId;
    }

    private async Task<Guid> TakeBackAsync(Sale original, string reason, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<PosDbContext>(work.Connection, work.Transaction, ct);
        var shift = await OpenShiftAsync(db, r => r.Id == original.RegisterId, ct);
        if (await CancellationOfAsync(db, original.Id, ct) is { } there)
        {
            return there;
        }

        if (shift.Currency != original.Currency)
        {
            throw PosScope.Error("currency_changed", "pos.Error.CurrencyChanged");
        }

        var cash = original.Payments.Where(p => p.Kind == TenderKind.Cash).Sum(p => p.Amount);
        if (cash > 0m && await ShiftService.ExpectedAsync(db, shift, ct) is var drawer && cash > drawer)
        {
            throw PosScope.Error("not_enough_cash", "pos.Error.NotEnoughCash", PosScope.Money(drawer, shift.Currency, _scope.Actor.Language));
        }

        var (company, now) = (await _scope.CompanyAsync(ct), _scope.Now);
        var language = BizLanguages.Normalize(company.Language);
        var payments = original.Payments.OrderBy(p => p.Id).Select(p => PosReceiptPrint.Payment(p.Kind, -p.Amount, -p.Amount, p.Reference, language)).ToList();
        var taxes = PosScope.Read<List<PosTaxDto>>(original.Taxes).ConvertAll(t => t with { Net = -t.Net, Tax = -t.Tax, Gross = -t.Gross });
        var signature = await SignAsync(shift, TillSaleKind.Cancellation, original.AppId, now, original.Currency, -original.Total, taxes, payments, ct);

        // a receipt that was only practice stays practice, also when a device came since
        var training = original.IsTraining || (signature is null && NeedsSignature(company.Country));
        using var _ = _work.Begin(new SalePaper
        {
            Register = shift.Register.Name,
            At = HomeClock.Local(new DateTimeOffset(now, TimeSpan.Zero), company.TimeZone),
            Payments = payments,
            IsTraining = training,
            Signature = signature?.PrintLines ?? [],
            Footer = _scope.Settings.Get(PosModule.ReceiptFooterKey),
            Reason = reason,
        });
        await Documents.TransitionAsync(original.AppId, TakeBack, null, reason, ct);
        var receipt = _work.Issued ?? throw new InvalidOperationException($"The receipt {original.Number} was taken back without a counter receipt.");
        if (receipt.Totals.Payable != -original.Total)
        {
            throw new InvalidOperationException($"The counter receipt of {original.Number} has another total.");
        }

        var number = receipt.Number ?? (await Documents.GetAsync(receipt.Id, ct))!.Number!;
        var sale = new Sale
        {
            AppId = receipt.Id,
            ShiftId = shift.Id,
            RegisterId = shift.RegisterId,
            Kind = TillSaleKind.Cancellation,
            Number = number,
            OriginalId = original.Id,
            ContactAppId = original.ContactAppId,
            ContactName = original.ContactName,
            Currency = original.Currency,
            Net = receipt.Totals.Net,
            Tax = receipt.Totals.Tax,
            Rounding = receipt.Totals.Rounding,
            Total = -original.Total,
            Taxes = PosScope.Write(SaleQuotes.TaxesOf(receipt)),
            Tendered = -original.Total,
            StartedDate = now,
            FinishedDate = now,
            ClientKey = CancelKey + original.AppId.ToString("N"),
            SignatureData = signature is null ? null : PosScope.Write(signature),
            IsTraining = training,
            Reason = reason,
            Goods = original.Goods == GoodsState.None ? GoodsState.None : GoodsState.Pending,
            LocationAppId = await _stock.LocationAsync(original.LocationAppId, shift.Register.LocationAppId, ct),
            TrackedItems = original.TrackedItems,
        };
        await AddAsync(db, sale, shift, original, payments, PosEvents.SaleCancelled, ct);
        return sale.AppId;
    }

    /// <summary>The open shift of a till, held until the transaction ends.</summary>
    private static async Task<Shift> OpenShiftAsync(PosDbContext db, System.Linq.Expressions.Expression<Func<Register, bool>> which, CancellationToken ct)
    {
        var register = await db.Register.AsNoTracking().FirstOrDefaultAsync(which, ct) ?? throw RegisterService.NotFound();
        var shift = await db.Shift.FirstOrDefaultAsync(s => s.RegisterId == register.Id && s.State == TillShiftState.Open, ct);
        if (shift is null || !await db.LockAsync(shift, ct) || shift.State != TillShiftState.Open)
        {
            throw PosScope.Error("no_open_shift", "pos.Error.NoOpenShift", register.Name);
        }

        await db.Entry(shift).Reference(s => s.Register).LoadAsync(ct);
        return shift;
    }

    /// <summary>
    /// Holds the items with serial numbers or batches of a sale: the check whether a number is still there follows the stock, so no other sale of the same item may be on its way to it.
    /// </summary>
    private async Task<Guid[]> HoldTrackedAsync(PosDbContext db, PosSaleInput input, CancellationToken ct)
    {
        var tracking = _scope.Service<ITrackingReader>();
        if (!tracking.Available)
        {
            return [];
        }

        var tracked = new List<Guid>();
        foreach (var item in (input.Lines ?? []).Select(l => l.ItemId).Distinct().Order())
        {
            if (await tracking.ModeAsync(item, ct) != TrackingMode.None)
            {
                tracked.Add(item);
                await db.HoldItemAsync(item, ct);
            }
        }

        var ids = tracked.ToArray();
        return ids.Length > 0 && _scope.Service<IStockBooking>().Available && await db.Sale.AnyAsync(s => s.Goods == GoodsState.Pending && s.TrackedItems.Any(t => ids.Contains(t)), ct)
            ? throw new GoodsWaiting(ids)
            : ids;
    }

    /// <summary>Whether goods of a sale have to leave the stock.</summary>
    private async Task<GoodsState> GoodsAsync(PosSaleInput input, CancellationToken ct) =>
        _scope.Service<IStockBooking>().Available && (await _scope.ItemsAsync(input.Lines.Select(l => l.ItemId), ct)).Values.Any(i => i.TracksStock) ? GoodsState.Pending : GoodsState.None;

    private async Task<ReceiptSignature?> SignAsync(
        Shift shift, TillSaleKind kind, Guid? original, DateTime started, string currency, decimal total, IReadOnlyList<PosTaxDto> taxes, IReadOnlyList<PosPaymentDto> payments, CancellationToken ct)
    {
        var signer = _scope.Service<IReceiptSigner>();
        return !signer.Available ? null : await signer.SignAsync(
            new ReceiptToSign
            {
                RegisterId = shift.Register.AppId,
                RegisterCode = shift.Register.Code,
                ShiftId = shift.AppId,
                Kind = kind,
                OriginalId = original,
                StartedAt = started,
                Currency = currency,
                Total = total,
                Taxes = taxes,
                Payments = payments,
            },
            ct);
    }

    private async Task AddAsync(PosDbContext db, Sale sale, Shift shift, Sale? original, IReadOnlyList<PosPaymentDto> payments, string type, CancellationToken ct)
    {
        foreach (var payment in payments)
        {
            sale.Payments.Add(new SalePayment { AppId = Guid.CreateVersion7(), Kind = payment.Kind, Amount = payment.Amount, Given = payment.Given, Reference = payment.Reference });
        }

        db.Add(sale);
        db.Publish(type, 1, new PosSaleEvent
        {
            Id = sale.AppId,
            Number = sale.Number,
            Kind = sale.Kind,
            OriginalId = original?.AppId,
            OriginalNumber = original?.Number,
            RegisterId = shift.Register.AppId,
            RegisterName = shift.Register.Name,
            ShiftId = shift.AppId,
            ContactId = sale.ContactAppId,
            Total = sale.Total,
            Currency = sale.Currency,
            FinishedAt = sale.FinishedDate,
            IsTraining = sale.IsTraining,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The sale a key made.</summary>
    /// <exception cref="BizException"><c>key_reused</c>: the key belongs to another sale.</exception>
    private static async Task<Guid?> ExistingAsync(PosDbContext db, string key, string fingerprint, CancellationToken ct) =>
        await db.Sale.AsNoTracking().Where(s => s.ClientKey == key).Select(s => new { s.AppId, s.Fingerprint }).FirstOrDefaultAsync(ct) is not { } sale ? null
            : sale.Fingerprint == fingerprint ? sale.AppId
            : throw PosScope.At("key_reused", "pos.Error.KeyReused", "Key");

    private static Task<Guid?> CancellationOfAsync(PosDbContext db, long original, CancellationToken ct) =>
        db.Sale.AsNoTracking().Where(s => s.OriginalId == original).Select(s => (Guid?)s.AppId).FirstOrDefaultAsync(ct);

    private static bool NeedsSignature(string? country) => string.Equals(country ?? TaxProfiles.Germany.Country, TaxProfiles.Germany.Country, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>The definition of the list in the language of the caller, with the tills one can choose.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default)
    {
        _scope.Actor.Demand(PosRights.Read);
        return SaleList.Definition(_scope.Actor.Language, await PosLists.RegistersAsync(Db, ct));
    }

    /// <summary>A page of the sales and cancellations, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<PosSaleListItem>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(PosRights.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<PosSaleListItem>([], 0, 0, 1, SaleList.PageSize);
        }

        var page = await ListRunner.RunAsync(Db.Sale.AsNoTracking(), request, await SpecAsync(request, ct), s => s.Id, ct);
        return new PageResult<PosSaleListItem>(await RowsAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>A sale with its receipt; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PosSaleDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(PosRights.Read);
        return await SaleAsync(id, ct);
    }

    /// <summary>A sale with its receipt, for whoever may read it or has just made it.</summary>
    private async Task<PosSaleDto?> SaleAsync(Guid id, CancellationToken ct)
    {
        var canCancel = _scope.Actor.Has(PosRights.Cancel) && _scope.Actor.Has(PosRights.Sell) && _scope.Actor.Has(PosRights.Read);
        var sale = await Db.Sale.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == id, ct);
        using var receipts = _scope.WithReceipts();
        if (sale is null || await Documents.GetAsync(id, ct) is not { } receipt)
        {
            return null;
        }

        var row = (await RowsAsync([sale.Id], ct))[0];
        return new PosSaleDto
        {
            Id = row.Id,
            Kind = row.Kind,
            Number = row.Number,
            RegisterId = row.RegisterId,
            RegisterName = row.RegisterName,
            ShiftId = row.ShiftId,
            ContactId = row.ContactId,
            ContactName = row.ContactName,
            FinishedAt = row.FinishedAt,
            Currency = row.Currency,
            Total = row.Total,
            Payments = row.Payments,
            OriginalId = row.OriginalId,
            OriginalNumber = row.OriginalNumber,
            CancelledById = row.CancelledById,
            CancelledByNumber = row.CancelledByNumber,
            IsTraining = row.IsTraining,
            Cashier = (await _scope.PeopleAsync([sale.CreateUserId], ct)).Values.FirstOrDefault(),
            StartedAt = sale.StartedDate,
            Net = sale.Net,
            Tax = sale.Tax,
            Rounding = sale.Rounding,
            Tendered = sale.Tendered,
            Change = sale.Change,
            Reason = sale.Reason,
            Lines = receipt.Lines,
            Taxes = PosScope.Read<List<PosTaxDto>>(sale.Taxes),
            Notes = SaleQuotes.NotesOf(receipt),
            StockPending = sale.Goods == GoodsState.Pending,
            CanCancel = row is { Kind: TillSaleKind.Sale, CancelledById: null } && canCancel,
        };
    }

    /// <summary>Whether the one who acts gets the receipt of a sale: every one with the right to read, else those of the own sales.</summary>
    public async Task<bool> MayPrintAsync(Guid id, CancellationToken ct = default) =>
        _scope.May(PosRights.Read) || (_scope.May(PosRights.Sell) && _scope.Actor.PersonId is { } me && await Db.Sale.AnyAsync(s => s.AppId == id && s.CreateUserId == me, ct));

    /// <summary>The receipt as a PDF on the roll of a till, 80 mm wide. Whoever sells hands out the receipts of the own sales; those of others need the right to read.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<DocumentFile> ReceiptPdfAsync(Guid id, CancellationToken ct = default)
    {
        if (!await MayPrintAsync(id, ct))
        {
            _scope.Demand(PosRights.Read);
        }

        using var receipts = _scope.WithReceipts();
        return await Db.Sale.AnyAsync(s => s.AppId == id, ct) ? await _scope.Service<IDocumentOutput>().PdfAsync(id, ct: ct) : throw NotFound();
    }

    // ------------------------------------------------------------------------------------------------------------- inside the module

    /// <summary>Every sale of a request, page after page (the export).</summary>
    internal async IAsyncEnumerable<PosSaleListItem> AllAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        _scope.Demand(PosRights.Read);
        foreach (var ids in (await ListRunner.AllAsync(Db.Sale.AsNoTracking(), request, await SpecAsync(request, ct), s => s.Id).ToListAsync(ct)).Chunk(500))
        {
            foreach (var row in await RowsAsync(ids, ct))
            {
                yield return row;
            }
        }
    }

    /// <summary>What a day took in: the sum and how many sales, without the cancelled ones.</summary>
    internal async Task<(decimal Total, int Sales)> DayAsync(DateOnly day, string currency, CancellationToken ct)
    {
        _scope.Demand(PosRights.Read);
        var zone = (await _scope.CompanyAsync(ct)).TimeZone;
        var (from, to) = (HomeClock.StartOfDayUtc(day, zone).UtcDateTime, HomeClock.StartOfDayUtc(day.AddDays(1), zone).UtcDateTime);
        var rows = Db.Sale.AsNoTracking().Where(s => s.FinishedDate >= from && s.FinishedDate < to && s.Currency == currency);
        return (await rows.SumAsync(s => s.Total, ct), await rows.CountAsync(s => s.Kind == TillSaleKind.Sale && !Db.Sale.Any(c => c.OriginalId == s.Id), ct));
    }

    private async Task<ListSpec<Sale>> SpecAsync(ListRequest request, CancellationToken ct) =>
        SaleList.Spec(request.Filters.GetValueOrDefault(PosLists.RegisterFilter), await _scope.TodayAsync(ct), (await _scope.CompanyAsync(ct)).TimeZone);

    private async Task<IReadOnlyList<PosSaleListItem>> RowsAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var rows = await Db.Sale.AsNoTracking().Include(s => s.Payments).Include(s => s.Register).Include(s => s.Shift).Include(s => s.Original).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var taken = await Db.Sale.AsNoTracking().Where(s => s.OriginalId != null && ids.Contains(s.OriginalId.Value)).ToDictionaryAsync(s => s.OriginalId!.Value, ct);
        var language = _scope.Actor.Language;
        return
        [
            .. ids.Where(rows.ContainsKey).Select(id => rows[id]).Select(s => new PosSaleListItem
            {
                Id = s.AppId,
                Kind = s.Kind,
                Number = s.Number,
                RegisterId = s.Register.AppId,
                RegisterName = s.Register.Name,
                ShiftId = s.Shift.AppId,
                ContactId = s.ContactAppId,
                ContactName = s.ContactName,
                FinishedAt = s.FinishedDate,
                Currency = s.Currency,
                Total = s.Total,
                Payments = [.. s.Payments.OrderBy(p => p.Id).Select(p => PosReceiptPrint.Payment(p.Kind, p.Amount, p.Given, p.Reference, language))],
                OriginalId = s.Original?.AppId,
                OriginalNumber = s.Original?.Number,
                CancelledById = taken.GetValueOrDefault(s.Id)?.AppId,
                CancelledByNumber = taken.GetValueOrDefault(s.Id)?.Number,
                IsTraining = s.IsTraining,
            }),
        ];
    }

    private async Task<PosSaleDto> SavedAsync(Guid id, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        return await SaleAsync(id, ct) ?? throw NotFound();
    }

    private static string? Cut(string? text) => text is { Length: > Sale.TextLength } ? text[..Sale.TextLength] : text;

    private static BizException NotFound() => new("not_found", "pos.Error.SaleNotFound");

    /// <summary>Goods of an item with numbers are still on their way out of the stock; nothing is saved, the caller tries again.</summary>
    private sealed class GoodsWaiting(IReadOnlyCollection<Guid> items) : Exception
    {
        public IReadOnlyCollection<Guid> Items => items;
    }
}
