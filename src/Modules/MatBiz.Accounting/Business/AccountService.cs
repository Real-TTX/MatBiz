using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>The accounts of the books (E-11). What was booked on keeps its number, kind and VAT: they decide how the entries of the past are read.</summary>
public sealed class AccountService
{
    private readonly AccountingScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal AccountService(AccountingScope scope) => _scope = scope;

    /// <summary>What the list offers, in the language of the one who acts.</summary>
    public ListDefinitionDto ListDefinition() => AccountList.Spec.Describe(_scope.Language);

    /// <summary>One page of the accounts by number.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<LedgerAccountDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(AccountingRights.Read);
        var page = await ListRunner.RunAsync(_scope.Db.Account.AsNoTracking(), request, AccountList.Spec, a => a, ct);
        return new PageResult<LedgerAccountDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>An account; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<LedgerAccountDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await _scope.Db.Account.AsNoTracking().FirstOrDefaultAsync(a => a.AppId == id, ct) is { } account ? (await ToDtosAsync([account], ct))[0] : null;
    }

    /// <summary>The account with a number; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<LedgerAccountDto?> ByNumberAsync(string? number, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        var clean = number?.Trim();
        return await _scope.Db.Account.AsNoTracking().FirstOrDefaultAsync(a => a.Number == clean, ct) is { } account ? (await ToDtosAsync([account], ct))[0] : null;
    }

    /// <summary>Accounts whose number starts with, or whose name has <paramref name="text"/>; without a text the first ones.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<LedgerAccountDto>> SearchAsync(string? text, int max, bool activeOnly = false, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        var all = _scope.Db.Account.AsNoTracking().Where(a => a.IsActive || !activeOnly);
        if (!string.IsNullOrWhiteSpace(text))
        {
            all = AccountList.Spec.Search!(all, text.Trim());
        }

        return await ToDtosAsync(await all.OrderBy(a => a.Number.Length).ThenBy(a => a.Number).Take(max).ToListAsync(ct), ct);
    }

    /// <summary>The tax cases an account can stand for, with their names.</summary>
    public async Task<IReadOnlyList<(string Key, string Name)>> CasesAsync(string? keep = null, CancellationToken ct = default)
    {
        var profile = await _scope.ProfileAsync(ct);
        return [.. profile.Offered(TaxDirection.Output, keep).Concat(profile.Offered(TaxDirection.Input, keep)).Select(c => (c.Key, AccountingScope.CaseLabel(c.Key, null, profile, _scope.Language)))];
    }

    /// <summary>Makes an account, or changes the one with <paramref name="id"/>.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_set_up</c>, <c>not_found</c>, <c>conflict</c>, <c>id_taken</c>, <c>account_used</c>, at their fields <c>required</c>, <c>too_long</c>, <c>number_invalid</c>, <c>number_taken</c>,
    /// <c>tax_case</c>, <c>percent</c>.
    /// </exception>
    public async Task<LedgerAccountDto> SaveAsync(LedgerAccountInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(AccountingRights.Read, AccountingRights.Manage);

        // the chart brings its accounts when the books are set up: one that is there before would be in its way
        await _scope.RequireBooksAsync(ct);
        var number = input.Number?.Trim() ?? string.Empty;
        if (number.Length is 0 or > Account.NumberLength || !number.All(char.IsAsciiDigit))
        {
            throw AccountingScope.At(nameof(input.Number), "number_invalid", "accounting.Error.NumberInvalid", Account.NumberLength);
        }

        var name = AccountingScope.Require(input.Name, Account.NameLength, nameof(input.Name), "accounting.Error.NameRequired");
        var tax = await TaxOfAsync(input, ct);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // nobody books on it while its kind changes
        await _scope.HoldAsync(ct);
        Account account;
        if (id is { } known)
        {
            account = await db.Account.FirstOrDefaultAsync(a => a.AppId == known, ct) ?? throw AccountingScope.NotFound();
            db.ExpectRevision(account, input.Revision);
            if ((account.Number != number || account.Type != input.Type || account.Tax != tax) && await IsUsedAsync(account.Id, ct))
            {
                throw new BizException("account_used", "accounting.Error.AccountUsed");
            }
        }
        else
        {
            account = new Account { AppId = AccountingScope.NewId(input.Id) };
            if (await db.Account.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(a => a.AppId == account.AppId, ct))
            {
                throw AccountingScope.Taken();
            }

            db.Add(account);
        }

        if (await db.Account.AnyAsync(a => a.Number == number && a.AppId != account.AppId, ct))
        {
            throw AccountingScope.At(nameof(input.Number), "number_taken", "accounting.Error.NumberTaken", number);
        }

        (account.Number, account.Name, account.Type, account.IsActive) = (number, name, input.Type, input.IsActive);
        (account.TaxRole, account.TaxCase, account.TaxPercent) = (tax?.Role, tax?.TaxCase, tax?.Percent);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await ToDtosAsync([account], ct))[0];
    }

    private async Task<LedgerTax?> TaxOfAsync(LedgerAccountInput input, CancellationToken ct)
    {
        if (input.TaxRole is not { } role)
        {
            return null;
        }

        var found = (await _scope.ProfileAsync(ct)).Case(input.TaxCase);

        // the company owes the tax of its sales, and that of purchases it taxes itself
        var fits = found is not null && (role is LedgerTaxRole.PurchaseBase or LedgerTaxRole.PurchaseTax ? found.Direction == TaxDirection.Input
            : found.Direction == TaxDirection.Output || (role == LedgerTaxRole.SaleTax && found.SelfAssessed));
        return !fits ? throw AccountingScope.At(nameof(input.TaxCase), "tax_case", "accounting.Error.TaxCase")
            : input.TaxPercent is < 0m or > 100m || (input.TaxPercent is { } p && decimal.Round(p, 2) != p) ? throw AccountingScope.At(nameof(input.TaxPercent), "percent", "accounting.Error.Percent")
            : new LedgerTax(role, found!.Key, input.TaxPercent);
    }

    /// <summary>Takes an account away nobody needs. One of the chart stays, and one something was booked on; both can be switched off.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>account_system</c>, <c>account_used</c>, <c>account_in_rule</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Manage);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await _scope.HoldAsync(ct);
        var account = await db.Account.FirstOrDefaultAsync(a => a.AppId == id, ct) ?? throw AccountingScope.NotFound();
        db.ExpectRevision(account, revision);
        if (account.IsSystem)
        {
            throw new BizException("account_system", "accounting.Error.AccountSystem");
        }

        if (await IsUsedAsync(account.Id, ct) || await db.EntryDraftLine.AnyAsync(l => l.AccountId == account.Id, ct))
        {
            throw new BizException("account_used", "accounting.Error.AccountUsedDelete");
        }

        if (await db.PostingRule.AnyAsync(r => r.AccountId == account.Id, ct))
        {
            throw new BizException("account_in_rule", "accounting.Error.AccountInRule");
        }

        account.UpdateState = UpdateState.Deleted;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private Task<bool> IsUsedAsync(long id, CancellationToken ct) => _scope.Db.JournalLine.AnyAsync(l => l.AccountId == id, ct);

    private async Task<IReadOnlyList<LedgerAccountDto>> ToDtosAsync(IReadOnlyList<Account> accounts, CancellationToken ct)
    {
        if (accounts.Count == 0)
        {
            return [];
        }

        var ids = accounts.Select(a => a.Id).ToList();
        var used = (await _scope.Db.JournalLine.AsNoTracking().Where(l => ids.Contains(l.AccountId)).Select(l => l.AccountId).Distinct().ToListAsync(ct)).ToHashSet();
        var profile = await _scope.ProfileAsync(ct);
        return [.. accounts.Select(a => ToDto(a, used.Contains(a.Id), profile, _scope.Language))];
    }

    internal static LedgerAccountDto ToDto(Account account, bool used, TaxProfile profile, string language) => new()
    {
        Id = account.AppId, Revision = account.Revision, Number = account.Number, Name = account.Name, Type = account.Type, TaxRole = account.TaxRole, TaxCase = account.TaxCase, TaxPercent = account.TaxPercent,
        TaxLabel = account.Tax is { } tax ? AccountingScope.TaxLabel(tax, profile, language) : null, IsSystem = account.IsSystem, IsActive = account.IsActive, IsUsed = used,
    };
}

/// <summary>
/// Which account takes a tax (E-11). It is the one thing the DATEV settings do not know, for DATEV works the tax out itself; every other account comes from there, so that journal and export name the same.
/// </summary>
public sealed class PostingRuleService
{
    private readonly AccountingScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal PostingRuleService(AccountingScope scope) => _scope = scope;

    /// <summary>Every tax the company can meet, and what has an account though it cannot any more.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PostingRuleDto>> ListAsync(CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        var profile = await _scope.ProfileAsync(ct);
        var rules = await _scope.Db.PostingRule.AsNoTracking().Include(r => r.Account).ToDictionaryAsync(r => r.Place, StringComparer.Ordinal, ct);
        var places = Places(profile, await _scope.TodayAsync(ct));
        var order = profile.Cases.Select((c, i) => (c.Key, i)).ToDictionary(c => c.Key, c => c.i, StringComparer.Ordinal);
        return
        [
            .. places.Concat(rules.Keys.Select(LedgerTax.Parse).OfType<LedgerTax>()).Distinct()
                .OrderBy(t => t.Role).ThenBy(t => order.GetValueOrDefault(t.TaxCase, int.MaxValue)).ThenByDescending(t => t.Percent ?? -1m)
                .Select(t => ToDto(t, rules.GetValueOrDefault(t.Key), profile)),
        ];
    }

    /// <summary>The account of a tax, also of one the list has not: a gap names it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<PostingRuleDto> GetAsync(string? key, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        var profile = await _scope.ProfileAsync(ct);
        var tax = PlaceOf(key, profile) ?? throw AccountingScope.NotFound();
        return ToDto(tax, await _scope.Db.PostingRule.AsNoTracking().Include(r => r.Account).FirstOrDefaultAsync(r => r.Place == tax.Key, ct), profile);
    }

    /// <summary>Says which account takes a tax from now on; an empty number takes it away. What is booked stays where it is.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_set_up</c>, <c>not_found</c>, <c>conflict</c>, <c>account_unknown</c>, <c>account_closed</c>.</exception>
    public async Task<PostingRuleDto> SaveAsync(string? key, PostingRuleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(AccountingRights.Read, AccountingRights.Manage);
        await _scope.RequireBooksAsync(ct);
        var tax = PlaceOf(key, await _scope.ProfileAsync(ct)) ?? throw AccountingScope.NotFound();
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await _scope.HoldAsync(ct);
        var rule = await db.PostingRule.Include(r => r.Account).FirstOrDefaultAsync(r => r.Place == tax.Key, ct);
        if (rule is not null)
        {
            db.ExpectRevision(rule, input.Revision);
        }
        else if (input.Revision is > 0)
        {
            throw new BizConflictException(0);
        }

        if (string.IsNullOrWhiteSpace(input.Account))
        {
            if (rule is not null)
            {
                rule.UpdateState = UpdateState.Deleted;
            }
        }
        else
        {
            var number = input.Account.Trim();
            var account = await db.Account.FirstOrDefaultAsync(a => a.Number == number, ct) ?? throw AccountingScope.At(nameof(input.Account), "account_unknown", "accounting.Error.AccountUnknown", number);
            if (!account.IsActive)
            {
                throw AccountingScope.At(nameof(input.Account), "account_closed", "accounting.Error.AccountClosed", number);
            }

            if (rule is null)
            {
                rule = new PostingRule { Place = tax.Key };
                db.Add(rule);
            }

            rule.Account = account;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(tax.Key, ct);
    }

    /// <summary>The taxes a company can meet: per rate where the case has the rates of the country, once where it has those of another one. A tax of 0 % is none.</summary>
    private static IEnumerable<LedgerTax> Places(TaxProfile profile, DateOnly today)
    {
        var rates = profile.Rates.Where(r => r.Country == profile.Country && r.Percent > 0m && r.Applies(today)).Select(r => r.Percent).Distinct().OrderDescending().ToList();
        foreach (var taxCase in profile.Cases.Where(c => c.Active && c.RateRule != TaxRateRule.None && c.Key != TaxCaseKeys.InputNone))
        {
            LedgerTaxRole[] roles = taxCase.Direction == TaxDirection.Output ? [LedgerTaxRole.SaleTax] : taxCase.SelfAssessed ? [LedgerTaxRole.SaleTax, LedgerTaxRole.PurchaseTax] : [LedgerTaxRole.PurchaseTax];
            foreach (var role in roles)
            {
                if (taxCase.RateRule == TaxRateRule.Destination || taxCase.SelfAssessed)
                {
                    yield return new LedgerTax(role, taxCase.Key);
                }

                if (taxCase.RateRule != TaxRateRule.Destination)
                {
                    foreach (var rate in rates)
                    {
                        yield return new LedgerTax(role, taxCase.Key, rate);
                    }
                }
            }
        }
    }

    private static LedgerTax? PlaceOf(string? key, TaxProfile profile) => LedgerTax.Parse(key) is { IsTax: true } tax && tax.Key == key && tax.Key.Length <= PostingRule.PlaceLength && profile.Case(tax.TaxCase) is not null ? tax : null;

    private PostingRuleDto ToDto(LedgerTax tax, PostingRule? rule, TaxProfile profile) => new()
    {
        Key = tax.Key, Revision = rule?.Revision ?? 0, Role = tax.Role, TaxCase = tax.TaxCase, Percent = tax.Percent, Account = rule?.Account.Number, AccountName = rule?.Account.Name,
        Label = tax.Percent is null ? _scope.T("accounting.Rules.EveryRate", AccountingScope.CaseLabel(tax.TaxCase, null, profile, _scope.Language)) : AccountingScope.CaseLabel(tax.TaxCase, tax.Percent, profile, _scope.Language),
    };
}
