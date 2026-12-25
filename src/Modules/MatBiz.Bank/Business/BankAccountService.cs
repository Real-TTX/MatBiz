using MatBiz.Bank.Data;
using MatBiz.Bank.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Domain.Companies;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Bank.Business;

/// <summary>The bank accounts whose movements are read (E-06). Reading needs <see cref="BankRights.Read"/>, changing <see cref="BankRights.Manage"/>.</summary>
public sealed class BankAccountService
{
    private readonly BankScope _scope;

    internal BankAccountService(BankScope scope) => _scope = scope;

    private BankDbContext Db => _scope.Db;

    /// <summary>The accounts, the active ones first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<StatementAccountDto>> ListAsync(CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        return _scope.Actor.CompanyId is null ? [] : await LoadAsync(Db.BankAccount.OrderByDescending(a => a.IsActive).ThenBy(a => a.Id), ct);
    }

    /// <summary>An account; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<StatementAccountDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        return (await LoadAsync(Db.BankAccount.Where(a => a.AppId == id), ct)).FirstOrDefault();
    }

    /// <summary>The names of the active accounts, for whoever may read files into them.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<(Guid Id, string Name)>> ChoicesAsync(CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Import);
        return [.. (await Db.BankAccount.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Id).Select(a => new { a.AppId, a.Name }).ToListAsync(ct)).Select(a => (a.AppId, a.Name))];
    }

    /// <summary>
    /// Creates or changes an account. A new one with an id of the caller is created once: the same call again answers with it. <paramref name="create"/> says whether an
    /// unknown id is a new account.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>invalid_iban</c>, <c>invalid_bic</c>, <c>invalid_currency</c>, <c>currency_fixed</c>, <c>iban_fixed</c>, <c>taken</c>, <c>conflict</c>.
    /// </exception>
    public async Task<StatementAccountDto> SaveAsync(StatementAccountInput input, long? revision = null, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(BankRights.Manage);
        var name = BankText.Clean(input.Name, BankAccount.NameLength, nameof(input.Name)) ?? throw At("required", "bank.Error.NameRequired", nameof(input.Name));
        var iban = Iban.Normalize(input.Iban) is { Length: > 0 } typed ? typed : null;
        if (iban is not null && !Iban.IsValid(iban))
        {
            throw At("invalid_iban", "bank.Error.Iban", nameof(input.Iban));
        }

        var bic = Bic.Normalize(input.Bic) is { Length: > 0 } code ? code : null;
        if (bic is not null && !Bic.IsValid(bic))
        {
            throw At("invalid_bic", "bank.Error.Bic", nameof(input.Bic));
        }

        var bank = BankText.Clean(input.BankName, BankAccount.NameLength, nameof(input.BankName));
        var currency = input.Currency?.Trim().ToUpperInvariant() is { Length: > 0 } said ? said : null;
        if (currency is not null && (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)))
        {
            throw At("invalid_currency", "bank.Error.Currency", nameof(input.Currency));
        }

        var account = input.Id is { } id ? await Db.BankAccount.FirstOrDefaultAsync(a => a.AppId == id, ct) : null;
        if (account is null)
        {
            if (input.Id is not null && !create)
            {
                throw NotFound();
            }

            Db.Add(account = new BankAccount { AppId = input.Id ?? Guid.CreateVersion7(), Currency = currency ?? await _scope.CompanyCurrencyAsync(ct) });
        }
        else if (create)
        {
            return (await FindSavedAsync(account.AppId, ct))!;
        }
        else
        {
            Db.ExpectRevision(account, revision);
            var used = await Db.BankTransaction.AnyAsync(t => t.BankAccountId == account.Id, ct);
            if (used && currency is not null && currency != account.Currency)
            {
                throw At("currency_fixed", "bank.Error.CurrencyFixed", nameof(input.Currency));
            }

            // its movements belong to the account they were read from
            if (used && account.Iban is not null && iban != account.Iban)
            {
                throw At("iban_fixed", "bank.Error.IbanFixed", nameof(input.Iban));
            }

            account.Currency = currency ?? account.Currency;
        }

        (account.Name, account.Iban, account.Bic, account.BankName, account.IsActive) = (name, iban, bic, bank, input.IsActive);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            Db.ChangeTracker.Clear();
            if (unique.ConstraintName == BankDbContext.IbanIndex)
            {
                throw At("taken", "bank.Error.IbanTaken", nameof(input.Iban));
            }

            // the same call at the same moment was first; an id of another company is nobody's business
            return await FindSavedAsync(account.AppId, ct) ?? throw At("id_taken", "bank.Error.IdTaken", nameof(input.Id));
        }

        catch (BizException ex) when (create && ex.Code == "id_taken")
        {
            Db.ChangeTracker.Clear();
            return await FindSavedAsync(account.AppId, ct) ?? throw At("id_taken", "bank.Error.IdTaken", nameof(input.Id));
        }

        return (await FindSavedAsync(account.AppId, ct))!;
    }

    /// <summary>Switches an account off: nothing is read for it any more, its movements stay.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<StatementAccountDto> DeactivateAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Manage);
        var account = await Db.BankAccount.FirstOrDefaultAsync(a => a.AppId == id, ct) ?? throw NotFound();
        Db.ExpectRevision(account, revision);
        account.IsActive = false;
        await Db.SaveChangesAsync(ct);
        return (await FindSavedAsync(id, ct))!;
    }

    /// <summary>The business account of the company as the first account, when the company has none here yet.</summary>
    internal async Task EnsureFirstAsync(CancellationToken ct)
    {
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<BankAccount>(ct);
        if (_scope.Actor.CompanyId is null || await Db.BankAccount.AnyAsync(ct))
        {
            return;
        }

        var company = await _scope.Service<Contracts.Companies.ICompanyReader>().CurrentAsync(ct);
        if (company.DefaultBankAccount is not { } own || !Iban.IsValid(own.Iban))
        {
            return;
        }

        Db.Add(new BankAccount
        {
            AppId = Guid.CreateVersion7(),
            Name = Cut(own.Label ?? own.BankName ?? Kernel.Texts.Text.In(_scope.Actor.Language, "bank.Account.Default"), BankAccount.NameLength),
            Iban = Iban.Normalize(own.Iban),
            Bic = Bic.IsValid(own.Bic) ? Bic.Normalize(own.Bic) : null,
            BankName = own.BankName is null ? null : Cut(own.BankName, BankAccount.NameLength),
            Currency = company.Currency,
        });
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    internal static BizException NotFound() => new("not_found", "bank.Error.AccountNotFound");

    private async Task<StatementAccountDto?> FindSavedAsync(Guid id, CancellationToken ct) => (await LoadAsync(Db.BankAccount.Where(a => a.AppId == id), ct)).FirstOrDefault();

    private async Task<List<StatementAccountDto>> LoadAsync(IQueryable<BankAccount> accounts, CancellationToken ct) => await accounts.AsNoTracking().Select(a => new StatementAccountDto
    {
        Id = a.AppId,
        Revision = a.Revision,
        Name = a.Name,
        Iban = a.Iban,
        Bic = a.Bic,
        BankName = a.BankName,
        Currency = a.Currency,
        Balance = a.Balance,
        BalanceDate = a.BalanceDate,
        IsActive = a.IsActive,
        OpenCount = Db.BankTransaction.Count(t => t.BankAccountId == a.Id && t.State == BankTransactionState.Open),
        LastBooking = Db.BankTransaction.Where(t => t.BankAccountId == a.Id).Max(t => (DateOnly?)t.BookingDate),
    }).ToListAsync(ct);

    private static string Cut(string text, int length) => text.Length > length ? text[..length] : text;

    private static BizException At(string code, string textKey, string field) => new(code, textKey) { Field = field };
}
