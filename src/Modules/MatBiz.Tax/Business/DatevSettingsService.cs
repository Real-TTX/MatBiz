using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Fields;
using MatBiz.Tax.Data;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>The settings and accounts of a company as the export and other modules use them, read once per call.</summary>
/// <param name="Setting">The settings; the defaults when nothing was saved.</param>
/// <param name="Rows">Every place that ever had an account.</param>
/// <param name="Plan">Where an amount goes.</param>
/// <param name="InputTax">Whether the tax of a supplier was taken off on a day.</param>
internal sealed record DatevBook(DatevSetting Setting, IReadOnlyList<DatevAccount> Rows, DatevAccountPlan Plan, Func<DateOnly, DatevInputTax> InputTax)
{
    /// <summary>The accounts there are.</summary>
    public IEnumerable<DatevAccount> Accounts => Rows.Where(r => r.Account.Length > 0);
}

/// <summary>
/// The numbers of the tax adviser and the accounts of the company (S-02). The list has a place for everything the company can meet now (its tax cases and rates, cost categories, methods of payment);
/// what is empty shows as empty. Whoever exports may read them, changing needs <see cref="TaxModule.Manage"/>.
/// </summary>
public sealed class DatevSettingsService
{
    /// <summary>The value list of the cost categories; the module purchasing owns it.</summary>
    private const string CostCategories = "purchasing.costCategory";

    /// <summary>The value list of the ways to pay suppliers; its keys are those of <see cref="PaymentsNames.MethodLookup"/> as far as they mean the same.</summary>
    private const string SupplierMethods = "purchasing.paymentMethod";

    /// <summary>The cost category charts have accounts of their own for, per rate.</summary>
    private const string Goods = "goods";

    private const int MostRows = 1000;

    private readonly TaxScope _scope;

    internal DatevSettingsService(TaxScope scope) => _scope = scope;

    // ------------------------------------------------------------------------------------------------------------- settings

    /// <summary>The settings.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<DatevSettingsDto> GetAsync(CancellationToken ct = default)
    {
        DemandReading();
        var book = await BookAsync(ct);
        return new DatevSettingsDto
        {
            Consultant = book.Setting.Consultant, Client = book.Setting.Client, FiscalYearStartMonth = book.Setting.FiscalYearStartMonth, AccountLength = book.Setting.AccountLength,
            Chart = book.Setting.Chart, PartyMode = book.Setting.PartyMode, DebtorFrom = book.Setting.DebtorFrom, CreditorFrom = book.Setting.CreditorFrom, TaxDayColumns = book.Setting.TaxDayColumns,
            Accounts = book.Accounts.Count(), ToCheck = book.Accounts.Count(a => !a.Confirmed), Parties = await _scope.Db.DatevParty.CountAsync(ct), Revision = book.Setting.Revision,
            AccountsRevision = book.Rows.Sum(r => r.Revision),
        };
    }

    /// <summary>Changes the settings. Accounts of another length take the entered accounts along: zeros come to their end or go from it.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, at their fields <c>consultant_invalid</c>, <c>client_invalid</c>, <c>month_invalid</c>, <c>length_invalid</c>, <c>length_fixed</c> (customers have numbers of their own),
    /// <c>length_too_short</c> (an account does not end with a zero), <c>number_out_of_range</c>, <c>conflict</c>.
    /// </exception>
    public async Task<DatevSettingsDto> SaveAsync(DatevSettingsInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Manage);
        if (input.Consultant is < 1001 or > 9_999_999)
        {
            throw Error("consultant_invalid", "tax.Datev.Error.Consultant", nameof(input.Consultant));
        }

        if (input.Client is < 1 or > 99_999)
        {
            throw Error("client_invalid", "tax.Datev.Error.Client", nameof(input.Client));
        }

        if (input.FiscalYearStartMonth is < 1 or > 12)
        {
            throw Error("month_invalid", "tax.Datev.Error.Month", nameof(input.FiscalYearStartMonth));
        }

        if (input.AccountLength is < 4 or > 8)
        {
            throw Error("length_invalid", "tax.Datev.Error.Length", nameof(input.AccountLength));
        }

        var debtor = NumberOf(input.DebtorFrom, DatevRole.Debtor, input.AccountLength, nameof(input.DebtorFrom));
        var creditor = NumberOf(input.CreditorFrom, DatevRole.Creditor, input.AccountLength, nameof(input.CreditorFrom));
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            var row = await HoldAsync(ct);
            if (_scope.Db.Entry(row).State != EntityState.Added)
            {
                _scope.Db.ExpectRevision(row, revision);
            }

            if (row.AccountLength != input.AccountLength)
            {
                await RefitAsync(input.AccountLength, ct);
            }

            (row.Consultant, row.Client, row.FiscalYearStartMonth, row.AccountLength) = (input.Consultant, input.Client, input.FiscalYearStartMonth, input.AccountLength);
            (row.PartyMode, row.DebtorFrom, row.CreditorFrom, row.TaxDayColumns) = (input.PartyMode, debtor, creditor, input.TaxDayColumns);
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await ReadBackAsync(() => GetAsync(ct));
    }

    // ------------------------------------------------------------------------------------------------------------- accounts

    /// <summary>Every place of the assignment with its account, or without one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<DatevAccountDto>> AccountsAsync(CancellationToken ct = default)
    {
        DemandReading();
        var book = await BookAsync(ct);
        var names = await NamesAsync(ct);
        var rows = book.Rows.Select(a => (Slot: DatevSlot.Parse(a.Slot), Row: a)).Where(a => a.Slot is not null).ToDictionary(a => a.Slot!, a => a.Row);
        var places = await PlacesAsync(names, ct);
        return
        [
            .. places.Union(rows.Where(r => r.Value.Account.Length > 0).Select(r => r.Key)).Order(Comparer<DatevSlot>.Create((a, b) => Compare(names, a, b)))
                .Select(slot => Dto(names, book.Setting, slot, rows.GetValueOrDefault(slot))),
        ];
    }

    /// <summary>One place, also one the list has not: a gap of the export names it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<DatevAccountDto> AccountAsync(string key, CancellationToken ct = default)
    {
        DemandReading();
        var book = await BookAsync(ct);
        var names = await NamesAsync(ct);
        var slot = SlotOf(names, key) ?? throw TaxScope.NotFound();
        return Dto(names, book.Setting, slot, book.Rows.FirstOrDefault(a => a.Slot == slot.Key));
    }

    /// <summary>Saves accounts, each as confirmed by the one who saves it; one without a number is taken away. All of them or none.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>too_many</c>, at their fields <c>place_unknown</c>, <c>account_invalid</c>, <c>account_taken</c> (a customer or supplier has the number of a collective account),
    /// <c>key_invalid</c>, <c>key_and_automatic</c>, <c>rate_missing</c> (an automatic account or a key holds for one rate only), <c>conflict</c>.
    /// </exception>
    public async Task<IReadOnlyList<DatevAccountDto>> SaveAccountsAsync(IReadOnlyList<DatevAccountInput> accounts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Manage);
        if (accounts.Count > MostRows)
        {
            throw Error("too_many", "tax.Datev.Error.TooMany", null, MostRows);
        }

        var names = await NamesAsync(ct);
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            var setting = await HoldAsync(ct);
            var rows = await _scope.Db.DatevAccount.ToDictionaryAsync(a => a.Slot, StringComparer.Ordinal, ct);
            var taken = await TakenAsync(ct);
            foreach (var input in accounts)
            {
                var slot = SlotOf(names, input?.Key) ?? throw Error("place_unknown", "tax.Datev.Error.Place", nameof(input.Key));
                var row = rows.GetValueOrDefault(slot.Key);
                if (row is null && input!.Revision > 0)
                {
                    throw new BizConflictException(null);
                }

                if (row is not null && _scope.Db.Entry(row).State != EntityState.Added)
                {
                    _scope.Db.ExpectRevision(row, input!.Revision);
                }

                var number = input!.Account?.Trim();
                if (string.IsNullOrEmpty(number))
                {
                    row?.Clear();
                    continue;
                }

                var key = input.TaxKey?.Trim() is { Length: > 0 } entered ? entered : null;
                Check(new DatevAccountRow(slot, number, input.Automatic, key), names.Profile, setting.AccountLength);
                if (IsTaken(slot, number, taken))
                {
                    throw Error("account_taken", "tax.Datev.Error.Taken", nameof(input.Account), number);
                }

                if (row is null)
                {
                    rows[slot.Key] = row = new DatevAccount { Slot = slot.Key };
                    _scope.Db.Add(row);
                }

                (row.Account, row.Automatic, row.TaxKey, row.Confirmed) = (number, input.Automatic, key?.PadLeft(4, '0'), true);
            }

            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await ReadBackAsync(() => AccountsAsync(ct));
    }

    /// <summary>
    /// Takes the accounts of a template in place of all there are, and its chart into the settings: nothing else changes the chart. None of them is confirmed. <see cref="DatevChart.None"/> takes every
    /// account away. A collective account whose number a customer or supplier has is left out.
    /// </summary>
    /// <param name="chart">The template.</param>
    /// <param name="revision">What <see cref="DatevSettingsDto.AccountsRevision"/> was when one saw the accounts; null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>conflict</c>.</exception>
    public async Task<IReadOnlyList<DatevAccountDto>> ApplyTemplateAsync(DatevChart chart, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Manage);
        var profile = await _scope.ProfileAsync(ct);
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            var setting = await HoldAsync(ct);
            var rows = await _scope.Db.DatevAccount.ToDictionaryAsync(a => a.Slot, StringComparer.Ordinal, ct);
            if (revision is { } seen && rows.Values.Sum(r => r.Revision) is var now && now != seen)
            {
                throw new BizConflictException(now);
            }

            // in place, so that the revision of a place rises and a form from before does not fit any more
            foreach (var row in rows.Values)
            {
                row.Clear();
            }

            var taken = await TakenAsync(ct);
            foreach (var account in DatevCharts.Of(chart))
            {
                var number = DatevAccountPlan.Fit(account.Account, setting.AccountLength + (DatevAccountPlan.IsPersonal(account.Slot.Purpose) ? 1 : 0))!;
                if (DatevAccountPlan.Check(new DatevAccountRow(account.Slot, number, account.Automatic), profile, setting.AccountLength) != DatevAccountError.None || IsTaken(account.Slot, number, taken))
                {
                    continue;
                }

                if (!rows.TryGetValue(account.Slot.Key, out var row))
                {
                    row = new DatevAccount { Slot = account.Slot.Key };
                    _scope.Db.Add(row);
                }

                (row.Account, row.Automatic) = (number, account.Automatic);
            }

            setting.Chart = chart;
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await ReadBackAsync(() => AccountsAsync(ct));
    }

    // ------------------------------------------------------------------------------------------------------------- for the module

    /// <summary>The settings and the accounts of now.</summary>
    internal async Task<DatevBook> BookAsync(CancellationToken ct)
    {
        _scope.RequireCompany();
        var setting = await _scope.Db.DatevSetting.AsNoTracking().FirstOrDefaultAsync(ct) ?? new DatevSetting();
        var accounts = await _scope.Db.DatevAccount.AsNoTracking().ToListAsync(ct);
        var rows = accounts.Where(a => a.Account.Length > 0).Select(a => (Slot: DatevSlot.Parse(a.Slot), Row: a)).Where(a => a.Slot is not null)
            .Select(a => new DatevAccountRow(a.Slot!, a.Row.Account, a.Row.Automatic, a.Row.TaxKey, a.Row.Confirmed));
        return new DatevBook(setting, accounts, new DatevAccountPlan(rows, await _scope.ProfileAsync(ct)), await InputTaxAsync(ct));
    }

    /// <summary>
    /// Whether the tax of a supplier was taken off on a day. The switch "small business" of the company has no date (S-04): a period whose return was kept goes by what it was kept with, as the return
    /// itself does. For the others a company that is no small business now takes it off; one that is may have done so before.
    /// </summary>
    private async Task<Func<DateOnly, DatevInputTax>> InputTaxAsync(CancellationToken ct)
    {
        var small = (await _scope.CompanyAsync(ct)).SmallBusiness;
        var kept = (await _scope.Db.Return.AsNoTracking().Select(r => new { r.Year, r.Period, r.Sequence, r.NoInputTax }).ToListAsync(ct))
            .GroupBy(r => (r.Year, r.Period)).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Sequence)!.NoInputTax);
        return day =>
        {
            foreach (var kind in day.Year is < 2000 or > 2999 ? [] : Enum.GetValues<TaxPeriodKind>())
            {
                if (kept.TryGetValue((day.Year, TaxPeriod.Of(day, kind).Key), out var none))
                {
                    return none ? DatevInputTax.None : DatevInputTax.Deducted;
                }
            }

            return small ? DatevInputTax.Unknown : DatevInputTax.Deducted;
        };
    }

    /// <summary>What a place is called: "Erloese: Steuerpflichtig, 19 %".</summary>
    internal async Task<Func<DatevSlot, string>> NamerAsync(CancellationToken ct)
    {
        var names = await NamesAsync(ct);
        return slot => IsAlone(slot.Purpose) ? NameOf(names, slot) : _scope.T("tax.Datev.Purpose." + slot.Purpose) + ": " + NameOf(names, slot);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The words for the parts of a place, and the order the company gave its lists; values switched off are among them, for old documents have them.</summary>
    private sealed record SlotNames(TaxProfile Profile, IReadOnlyDictionary<string, string> Categories, IReadOnlyList<string> CategoryOrder, IReadOnlyDictionary<string, string> Methods, IReadOnlyList<string> MethodOrder);

    private async Task<SlotNames> NamesAsync(CancellationToken ct)
    {
        var lookups = _scope.Services.GetRequiredService<ILookups>();
        var categories = await lookups.ValuesAsync(CostCategories, true, ct);

        // the ways to pay suppliers are a list of their own: what both call the same is one place
        var methods = (await lookups.ValuesAsync(PaymentsNames.MethodLookup, true, ct)).Concat(await lookups.ValuesAsync(SupplierMethods, true, ct)).DistinctBy(m => m.Key).ToList();
        return new SlotNames(await _scope.ProfileAsync(ct), categories.ToDictionary(c => c.Key, c => c.Label, StringComparer.Ordinal), [.. categories.Select(c => c.Key)],
            methods.ToDictionary(m => m.Key, m => m.Label, StringComparer.Ordinal), [.. methods.Select(m => m.Key)]);
    }

    /// <summary>The places the company can meet now: its active tax cases with the rates of today, its cost categories and its methods of payment.</summary>
    private async Task<List<DatevSlot>> PlacesAsync(SlotNames names, CancellationToken ct)
    {
        var profile = names.Profile;
        var today = await _scope.TodayAsync(ct);
        var rates = profile.Rates.Where(r => r.Country == profile.Country && r.Percent > 0m && r.Applies(today)).Select(r => r.Percent).Distinct().OrderDescending().ToList();
        var cases = profile.Cases.Where(c => c.Active).ToList();
        IEnumerable<DatevSlot> PerRate(DatevPurpose purpose, TaxCase taxCase) =>
            taxCase.RateRule is TaxRateRule.None or TaxRateRule.Destination ? [new DatevSlot(purpose, taxCase.Key)] : rates.Select(rate => new DatevSlot(purpose, taxCase.Key, rate));

        var sales = cases.Where(c => c.Direction == TaxDirection.Output).ToList();
        var purchases = cases.Where(c => c.Direction == TaxDirection.Input).ToList();
        return
        [
            .. sales.SelectMany(c => PerRate(DatevPurpose.Revenue, c)),
            .. names.CategoryOrder.Append(string.Empty).Select(c => new DatevSlot(DatevPurpose.Expense, CostCategory: c)),
            .. rates.Where(_ => names.Categories.ContainsKey(Goods)).Select(rate => new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.Input, rate, Goods)),
            .. purchases.Where(c => c.SelfAssessed).SelectMany(c => PerRate(DatevPurpose.Expense, c)),
            .. names.MethodOrder.Append(string.Empty).Select(m => new DatevSlot(DatevPurpose.Money, PaymentMethod: m)),
            new DatevSlot(DatevPurpose.DiscountGranted),
            .. sales.Where(c => c.RateRule != TaxRateRule.None).SelectMany(c => PerRate(DatevPurpose.DiscountGranted, c)),
            new DatevSlot(DatevPurpose.DiscountReceived),
            .. purchases.Where(c => c.RateRule != TaxRateRule.None).SelectMany(c => PerRate(DatevPurpose.DiscountReceived, c)),
            new DatevSlot(DatevPurpose.DebtorCollective), new DatevSlot(DatevPurpose.CreditorCollective), new DatevSlot(DatevPurpose.Rounding), new DatevSlot(DatevPurpose.WriteOff), new DatevSlot(DatevPurpose.Fee),
        ];
    }

    private DatevAccountDto Dto(SlotNames names, DatevSetting setting, DatevSlot slot, DatevAccount? row)
    {
        var usual = slot is { CaseKey: { } key, Percent: { } percent } ? names.Profile.Case(key)?.DatevKey(percent)?.PadLeft(4, '0') : null;
        return new DatevAccountDto
        {
            Key = slot.Key, Purpose = slot.Purpose, Name = NameOf(names, slot), CaseKey = slot.CaseKey, Percent = slot.Percent, CostCategory = slot.CostCategory, PaymentMethod = slot.PaymentMethod,
            Account = row is { Account.Length: > 0 } ? row.Account : null, Automatic = row?.Automatic ?? false, TaxKey = row?.TaxKey, UsualTaxKey = usual, Confirmed = row?.Confirmed ?? false,
            Source = row is { Confirmed: false, Account.Length: > 0 } ? DatevCharts.Of(setting.Chart).FirstOrDefault(a => a.Slot == slot)?.Source : null,

            // without the first two something is left out; the others only say more exactly what a wider place says already
            Optional = slot.Purpose is DatevPurpose.WriteOff or DatevPurpose.Fee || (slot.CaseKey is not null && (slot.CostCategory is not null || slot.Purpose is DatevPurpose.DiscountGranted or DatevPurpose.DiscountReceived)),
            Revision = row?.Revision ?? 0,
        };
    }

    private static bool IsAlone(DatevPurpose purpose) => purpose is DatevPurpose.DebtorCollective or DatevPurpose.CreditorCollective or DatevPurpose.Rounding or DatevPurpose.Fee;

    private string NameOf(SlotNames names, DatevSlot slot)
    {
        if (IsAlone(slot.Purpose))
        {
            return _scope.T("tax.Datev.Purpose." + slot.Purpose);
        }

        if (slot.PaymentMethod is { } method)
        {
            return method.Length == 0 ? _scope.T("tax.Datev.NoMethod") : names.Methods.GetValueOrDefault(method) ?? method;
        }

        List<string> parts = [];
        if (slot.CostCategory is { } category)
        {
            parts.Add(category.Length == 0 ? _scope.T("tax.Datev.NoCategory") : names.Categories.GetValueOrDefault(category) ?? category);
        }

        if (slot.CaseKey is { } taxCase)
        {
            parts.Add(_scope.CaseName(names.Profile, taxCase));
        }

        if (slot.Percent is { } percent)
        {
            parts.Add(percent.ToString("0.##", Kernel.Home.HomeClock.CultureOf(_scope.Language)) + "\u00a0%");
        }

        return parts.Count == 0 ? _scope.T("tax.Datev.General") : string.Join(", ", parts);
    }

    /// <summary>By purpose, then in the order of the tax cases, categories and methods; what holds for everything comes first.</summary>
    private static int Compare(SlotNames names, DatevSlot a, DatevSlot b)
    {
        var (first, second) = (Rank(a), Rank(b));
        for (var i = 0; i < first.Length; i++)
        {
            if (first[i].CompareTo(second[i]) is not 0 and var order)
            {
                return order;
            }
        }

        return string.CompareOrdinal(a.Key, b.Key);

        decimal[] Rank(DatevSlot slot) =>
        [
            (int)slot.Purpose, Place(names.CategoryOrder, slot.CostCategory, slot.Purpose == DatevPurpose.Expense), Place(names.MethodOrder, slot.PaymentMethod, false),
            slot.CaseKey is { } key ? names.Profile.Case(key)?.Sort ?? int.MaxValue : -1, -(slot.Percent ?? 1000m),
        ];

        static decimal Place(IReadOnlyList<string> order, string? key, bool lastWithout)
        {
            for (var i = 0; i < order.Count; i++)
            {
                if (order[i] == key)
                {
                    return i;
                }
            }

            return key is null ? lastWithout ? order.Count + 1 : -1 : order.Count;
        }
    }

    /// <summary>The place a key names, as the list writes it; null for one that is none, or names something nobody has.</summary>
    private static DatevSlot? SlotOf(SlotNames names, string? key)
    {
        if (DatevSlot.Parse(key) is not { } slot
            || (slot.CostCategory is { Length: > 0 } category && !names.Categories.ContainsKey(category))
            || (slot.PaymentMethod is { Length: > 0 } method && !names.Methods.ContainsKey(method)))
        {
            return null;
        }

        // a case without a rate, or with the rate of another country, has one account
        if (slot.CaseKey is { } name && names.Profile.Case(name) is { RateRule: TaxRateRule.None or TaxRateRule.Destination })
        {
            slot = slot with { Percent = null };
        }

        return slot.Key.Length <= DatevAccount.SlotLength
            && DatevAccountPlan.Check(new DatevAccountRow(slot, DatevAccountPlan.IsPersonal(slot.Purpose) ? "10000" : "1000"), names.Profile, 4) == DatevAccountError.None ? slot : null;
    }

    private static void Check(DatevAccountRow row, TaxProfile profile, int length)
    {
        var digits = length + (DatevAccountPlan.IsPersonal(row.Slot.Purpose) ? 1 : 0);
        var error = DatevAccountPlan.Check(row, profile, length) switch
        {
            DatevAccountError.None => null,
            DatevAccountError.AccountInvalid => Error("account_invalid", "tax.Datev.Error.Account", nameof(DatevAccountInput.Account), digits),
            DatevAccountError.KeyInvalid => Error("key_invalid", "tax.Datev.Error.Key", nameof(DatevAccountInput.TaxKey)),
            DatevAccountError.KeyAndAutomatic => Error("key_and_automatic", "tax.Datev.Error.KeyAndAutomatic", nameof(DatevAccountInput.TaxKey)),
            DatevAccountError.RateMissing => Error("rate_missing", "tax.Datev.Error.Rate", row.Automatic ? nameof(DatevAccountInput.Automatic) : nameof(DatevAccountInput.TaxKey)),
            _ => Error("place_unknown", "tax.Datev.Error.Place", nameof(DatevAccountInput.Key)),
        };
        if (error is not null)
        {
            throw error;
        }
    }

    /// <summary>The settings held until the transaction ends: everything about the accounts changes one after another, and an export waits.</summary>
    internal async Task<DatevSetting> HoldAsync(CancellationToken ct)
    {
        await _scope.Db.LockAllAsync<DatevExport>(ct);
        var row = await _scope.Db.DatevSetting.FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new DatevSetting();
            _scope.Db.Add(row);
        }

        return row;
    }

    /// <summary>The numbers customers and suppliers have for good.</summary>
    private async Task<HashSet<int>> TakenAsync(CancellationToken ct) => [.. await _scope.Db.DatevParty.AsNoTracking().Select(p => p.Account).ToListAsync(ct)];

    /// <summary>Whether a collective account would be the account of one customer or supplier: everybody without a contact would be booked on it.</summary>
    private static bool IsTaken(DatevSlot slot, string number, HashSet<int> taken) => DatevAccountPlan.IsPersonal(slot.Purpose) && taken.Contains(int.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture));

    private async Task RefitAsync(int length, CancellationToken ct)
    {
        if (await _scope.Db.DatevParty.AnyAsync(ct))
        {
            throw Error("length_fixed", "tax.Datev.Error.LengthFixed", nameof(DatevSettingsInput.AccountLength));
        }

        foreach (var row in await _scope.Db.DatevAccount.Where(a => a.Account != string.Empty).ToListAsync(ct))
        {
            var digits = length + (DatevSlot.Parse(row.Slot) is { } slot && DatevAccountPlan.IsPersonal(slot.Purpose) ? 1 : 0);
            row.Account = DatevAccountPlan.Fit(row.Account, digits) ?? throw Error("length_too_short", "tax.Datev.Error.LengthShort", nameof(DatevSettingsInput.AccountLength), row.Account);
        }
    }

    private static int NumberOf(int? from, DatevRole role, int length, string field)
    {
        var (first, last) = DatevCharts.RangeOf(role, length);
        if (from is not { } entered)
        {
            return first;
        }

        // a number for accounts of another length follows them
        var number = entered > 0 && DatevAccountPlan.Fit(entered.ToString(CultureInfo.InvariantCulture), length + 1) is { } fitted ? int.Parse(fitted, CultureInfo.InvariantCulture) : entered;
        return number >= first && number <= last ? number
            : throw Error("number_out_of_range", "tax.Datev.Error.Range", field, first.ToString(CultureInfo.InvariantCulture), last.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Whoever exports sees what it goes by, and whoever changes it.</summary>
    private void DemandReading()
    {
        _scope.Demand(TaxModule.Read);
        if (!_scope.Actor.Has(TaxModule.Manage))
        {
            _scope.Demand(TaxModule.Export);
        }
    }

    private async Task<T> ReadBackAsync<T>(Func<Task<T>> read)
    {
        _scope.Db.ChangeTracker.Clear();
        return await read();
    }

    private static BizException Error(string code, string text, string? field, params object[] args) => new(code, text, args) { Field = field };
}
