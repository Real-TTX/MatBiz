using System.Text;
using System.Text.Json;
using MatBiz.Bank.Data;
using MatBiz.Bank.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Files;
using MatBiz.Domain.Banking;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Files;
using MatBiz.Kernel.Files;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Bank.Business;

/// <summary>
/// Reads statement files into an account (E-06): first a preview (<see cref="PreviewAsync"/>), then the import. A booking the account has already is counted and never
/// stored twice, whether the same file comes again, an overlapping one, or the same one twice at the same moment.
/// </summary>
public sealed class StatementImportService
{
    /// <summary>The bookings a preview shows.</summary>
    public const int PreviewLines = 10;

    /// <summary>What the stored files are for (<c>IFiles</c>).</summary>
    public const string FilePurpose = "bank-statement";

    private readonly BankScope _scope;
    private readonly MatchingService _matching;

    internal StatementImportService(BankScope scope, MatchingService matching)
    {
        _scope = scope;
        _matching = matching;
    }

    private BankDbContext Db => _scope.Db;

    /// <summary>
    /// What <paramref name="content"/> would bring: its kind, its first bookings, how many are new, and what is wrong with it. A problem of the file is an answer and no
    /// exception. The file waits an hour for <see cref="ImportAsync(Guid, StatementImportInput, CancellationToken)"/>.
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="content">The file; one above <see cref="StatementLimits.Bytes"/> is a problem.</param>
    /// <param name="fileName">Its name.</param>
    /// <param name="mapping">The columns of a CSV file; null for those of the last file with the same headers, else those its headers say.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>inactive</c>.</exception>
    public async Task<StatementPreviewDto> PreviewAsync(Guid accountId, byte[] content, string? fileName, CsvMappingDto? mapping = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var account = await AccountAsync(accountId, ct);
        var preview = await PreviewAsync(account, content, fileName, mapping, ct);

        // a file without a usable column waits too: the person chooses the columns next
        return content.Length == 0 || content.Length > StatementLimits.Bytes || (!preview.CanImport && preview.Headers.Count == 0)
            ? preview
            : preview with { Token = await Store.SaveAsync(_scope.RequireCompany(), new WaitingStatement(accountId, preview.FileName, content), ct) };
    }

    /// <summary>The preview of a file that waits, with other columns.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>inactive</c>, <c>file_gone</c>.</exception>
    public async Task<StatementPreviewDto> PreviewAsync(Guid accountId, string? token, CsvMappingDto? mapping = null, CancellationToken ct = default)
    {
        var account = await AccountAsync(accountId, ct);
        var file = await WaitingAsync(accountId, token, ct);
        return await PreviewAsync(account, file.Content, file.FileName, mapping, ct) with { Token = token };
    }

    /// <summary>Takes the file of a preview over.</summary>
    /// <exception cref="BizException">As the other one, and <c>file_gone</c>.</exception>
    public async Task<StatementImportDto> ImportAsync(Guid accountId, StatementImportInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await AccountAsync(accountId, ct);
        var file = await WaitingAsync(accountId, input.Token, ct);
        return await ImportAsync(accountId, file.Content, file.FileName, input.Mapping, ct);
    }

    /// <summary>
    /// Takes a file over: new bookings become movements, known ones are counted, the balance and a missing IBAN are taken from it, the columns are remembered for files with
    /// the same headers, and the file itself is kept. Then clear matches are booked, when the setting says so and the one who acts may.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>inactive</c>, and the code of the problem of a file that cannot be read.</exception>
    public async Task<StatementImportDto> ImportAsync(Guid accountId, byte[] content, string? fileName, CsvMappingDto? mapping = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var account = await AccountAsync(accountId, ct);
        var readFor = account.Iban;
        var file = Read(account, content, mapping);
        if (await RefusalAsync(account, file, ct) is { } refusal)
        {
            throw refusal;
        }

        var stored = await KeepAsync(file.Format, content, fileName, ct);
        var import = new BankImport
        {
            AppId = Guid.CreateVersion7(), Source = Format(file.Format), FileName = stored.Name, FileId = stored.Id, ImportDate = _scope.Now,
        };
        var added = new List<BankTransaction>();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            // of two imports at the same moment the second waits here and then finds the movements of the first
            if (!await Db.LockAsync(account, ct))
            {
                throw BankAccountService.NotFound();
            }

            if (account.Iban != readFor)
            {
                // the account got its IBAN in the meantime: now it can be told whether the file belongs to it
                file = Read(account, content, mapping);
            }

            if (await RefusalAsync(account, file, ct) is { } late)
            {
                throw late;
            }

            var keys = StatementDedup.Keys(file.Lines);
            var (known, twins) = await StoredAsync(account, file.Lines, keys, ct);
            (import.BankAccount, import.Total) = (account, file.Lines.Count);
            Db.Add(import);
            for (var i = 0; i < keys.Count; i++)
            {
                if (known.Contains(i))
                {
                    continue;
                }

                var line = file.Lines[i];
                added.Add(new BankTransaction
                {
                    AppId = Guid.CreateVersion7(),
                    BankAccount = account,
                    BankImport = import,
                    BookingDate = line.BookingDate,
                    ValueDate = line.ValueDate,
                    Amount = line.Amount,
                    Currency = line.Currency,
                    CounterpartyName = line.CounterpartyName,
                    CounterpartyIban = line.CounterpartyIban,
                    Purpose = line.Purpose,
                    EndToEndId = line.EndToEndId,
                    ImportKey = keys[i],
                    BatchTotal = line.BatchTotal,
                    MaybeTwice = twins.MayHave(line),
                    State = BankTransactionState.Open,
                });
            }

            Db.AddRange(added);
            (import.Added, import.Duplicates) = (added.Count, file.Lines.Count - added.Count);
            if (file.Info.Balance is { } balance && file.Info.BalanceDate is { } day && !(account.BalanceDate > day))
            {
                // an older file read later does not turn the balance back
                (account.Balance, account.BalanceDate) = (balance, day);
            }

            account.Iban ??= file.Info.Iban is { } iban && Iban.IsValid(iban) ? iban : null;
            if (file is { Table: { } table, Mapping: { } used })
            {
                account.CsvMapping = JsonSerializer.Serialize(new KeptMapping([.. table.Headers], ToDto(used)), BizJson.Options);
            }

            Db.Publish(BankEvents.StatementImported, 1, new BankStatementEvent
            {
                ImportId = import.AppId, AccountId = account.AppId, Source = import.Source, Total = import.Total, Added = import.Added, Duplicates = import.Duplicates,
                Balance = account.Balance, BalanceDate = account.BalanceDate, Currency = account.Currency,
            });
            try
            {
                await Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BankDbContext.IbanIndex })
            {
                throw new BizException("taken", "bank.Error.IbanTaken");
            }
        }

        Db.ChangeTracker.Clear();
        if (added.Count > 0 && _scope.AutoMatch && _scope.Actor.Has(BankRights.Match))
        {
            var matched = await _matching.AutoMatchAsync([.. added.Select(t => t.AppId)], ct: ct);
            if (matched.Matched > 0)
            {
                import.Matched = matched.Matched;
                await Db.BankImport.Where(i => i.AppId == import.AppId).ExecuteUpdateAsync(s => s.SetProperty(i => i.Matched, matched.Matched), ct);
            }
        }

        return ToDto(import, accountId);
    }

    /// <summary>The files taken over into an account, the newest first; at most <paramref name="max"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<StatementImportDto>> ImportsAsync(Guid accountId, int max = 100, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Read);
        if (!await Db.BankAccount.AnyAsync(a => a.AppId == accountId, ct))
        {
            throw BankAccountService.NotFound();
        }

        return [.. (await Db.BankImport.AsNoTracking().Where(i => i.BankAccount.AppId == accountId).OrderByDescending(i => i.Id).Take(Math.Clamp(max, 1, 500)).ToListAsync(ct)).Select(i => ToDto(i, accountId))];
    }

    /// <summary>The file of an import; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<FileContent?> OpenFileAsync(Guid importId, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Read);
        return await Db.BankImport.AsNoTracking().FirstOrDefaultAsync(i => i.AppId == importId, ct) is { FileId: { } file } ? await _scope.Service<IFiles>().OpenAsync(file, ct) : null;
    }

    // ------------------------------------------------------------------------------------------------------------- reading a file

    private StatementStore Store => new(_scope.Host.DataDirectory, _scope.Host.Clock);

    private async Task<BankAccount> AccountAsync(Guid id, CancellationToken ct)
    {
        _scope.Demand(BankRights.Import);
        var account = await Db.BankAccount.FirstOrDefaultAsync(a => a.AppId == id, ct) ?? throw BankAccountService.NotFound();
        return account.IsActive ? account : throw new BizException("inactive", "bank.Error.Inactive");
    }

    private async Task<WaitingStatement> WaitingAsync(Guid accountId, string? token, CancellationToken ct) =>
        await Store.ReadAsync(_scope.RequireCompany(), token, ct) is { } file && file.AccountId == accountId ? file : throw new BizException("file_gone", "bank.Error.FileGone") { Field = "file" };

    private async Task<StatementPreviewDto> PreviewAsync(BankAccount account, byte[] content, string? fileName, CsvMappingDto? mapping, CancellationToken ct)
    {
        var language = _scope.Actor.Language;
        var file = Read(account, content, mapping);
        var refusal = await RefusalAsync(account, file, ct);
        var keys = StatementDedup.Keys(file.Lines);
        var (known, twins) = await StoredAsync(account, file.Lines, keys, ct);
        var fresh = file.Lines.Where((_, i) => !known.Contains(i)).ToList();
        var problems = file.Problems.Select(p => BankText.Problem(p, language)).ToList();
        if (refusal is not null && !problems.Exists(p => p.Code == refusal.Code))
        {
            problems.Insert(0, new StatementProblemDto(refusal.Code, Kernel.Texts.Text.In(language, refusal.TextKey, [.. refusal.Args])));
        }

        return new StatementPreviewDto
        {
            FileName = string.IsNullOrWhiteSpace(fileName) ? null : FileNames.Clean(fileName),
            Format = Format(file.Format),
            Headers = file.Table?.Headers.Select(h => h.Length > 100 ? h[..100] : h).ToList() ?? [],
            Mapping = file.Mapping is null ? null : ToDto(file.Mapping),
            Lines = [.. file.Lines.Take(PreviewLines).Select((l, i) => new StatementLineDto(l.BookingDate, l.ValueDate, l.Amount, l.Currency, l.CounterpartyName, l.CounterpartyIban, l.Purpose, known.Contains(i)))],
            Total = file.Lines.Count,
            Added = fresh.Count,
            Duplicates = file.Lines.Count - fresh.Count,
            Similar = twins.Count(fresh),
            Iban = file.Info.Iban,
            Balance = file.Info.Balance,
            BalanceDate = file.Info.BalanceDate,
            Problems = problems,
            CanImport = refusal is null,
        };
    }

    private static StatementFile Read(BankAccount account, byte[] content, CsvMappingDto? mapping)
    {
        if (mapping is null && account.CsvMapping is { } json && JsonSerializer.Deserialize<KeptMapping>(json, BizJson.Options) is { } kept)
        {
            // the columns of the last file, as long as the bank writes the same headers
            var file = StatementFile.Read(content, FromDto(kept.Mapping), account.Iban, account.Currency);
            if (file.Table is null || file.Table.Headers.SequenceEqual(kept.Headers, StringComparer.Ordinal))
            {
                return file;
            }
        }

        return StatementFile.Read(content, mapping is null ? null : FromDto(mapping), account.Iban, account.Currency);
    }

    /// <summary>Why the file cannot be taken over at all; null when it can. Single rows that cannot be read are no reason.</summary>
    private async Task<BizException?> RefusalAsync(BankAccount account, StatementFile file, CancellationToken ct)
    {
        if (file.Lines.Count == 0)
        {
            var (key, arguments) = StatementProblem.Split(file.Problems.FirstOrDefault() ?? StatementProblem.NoLines);
            return new BizException(BankText.Code(key), key, [.. arguments]) { Field = "file" };
        }

        if (file.Info.HasSeveral)
        {
            return new BizException("several_accounts", "bank.problem.SeveralAccounts") { Field = "file" };
        }

        // an account without an IBAN cannot say no itself: another one of the company may say that the file is its own
        if (file.Info.IsOther
            || (file.Info.Accounts.Count > 0 && !file.Info.Names(account.Iban) && (await Db.BankAccount.AsNoTracking().Where(a => a.Id != account.Id && a.Iban != null).Select(a => a.Iban).ToListAsync(ct)).Exists(file.Info.Names)))
        {
            return new BizException("wrong_account", "bank.problem.WrongAccount", file.Info.Iban is { } iban ? Iban.Format(iban) : file.Info.Accounts[0]) { Field = "file" };
        }

        return file.Lines.FirstOrDefault(l => l.Currency != account.Currency) is { } foreign
            ? new BizException("wrong_currency", "bank.problem.WrongCurrency", foreign.Currency, account.Currency) { Field = "file" }
            : null;
    }

    /// <summary>
    /// Which bookings of a file the account has, by their place, and what others may be there already. The own IBAN beside the counterparty is taken out, but a booking read while the account was not
    /// known yet was stored with it: then the key with the IBAN left in counts too. Every stored movement stands for one booking of the file, so of two that differ in nothing else none is lost.
    /// </summary>
    private async Task<(HashSet<int> Known, Twins Twins)> StoredAsync(BankAccount account, IReadOnlyList<StatementLine> lines, IReadOnlyList<string> keys, CancellationToken ct)
    {
        var before = lines.Any(l => l.OwnIban is not null) ? StatementDedup.Keys([.. lines.Select(l => l with { CounterpartyIban = l.OwnIban ?? l.CounterpartyIban })]) : keys;
        var all = ReferenceEquals(before, keys) ? keys : [.. keys.Union(before, StringComparer.Ordinal)];
        var stored = await KnownAsync(account, all, ct);
        var (known, taken) = (new HashSet<int>(), new HashSet<string>(StringComparer.Ordinal));
        Take(before, i => lines[i].OwnIban is not null);
        Take(keys, _ => true);
        Take(before, _ => true);
        return (known, await TwinsAsync(account, lines, taken, ct));

        void Take(IReadOnlyList<string> of, Func<int, bool> which)
        {
            foreach (var i in Enumerable.Range(0, of.Count).Where(i => !known.Contains(i) && which(i) && stored.Remove(of[i])))
            {
                known.Add(i);
                taken.Add(of[i]);
            }
        }
    }

    private async Task<HashSet<string>> KnownAsync(BankAccount account, IReadOnlyList<string> keys, CancellationToken ct) =>
        keys.Count == 0 ? [] : (await Db.BankTransaction.AsNoTracking().Where(t => t.BankAccountId == account.Id && keys.Contains(t.ImportKey)).Select(t => t.ImportKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The movements of other files that this one does not have. The same bank writes the same booking differently from export to export (another format,
    /// other columns, a cut purpose), so a new booking of such a day and amount may be one of them. A movement this file has too is no such sign: then it is a second payment.
    /// </summary>
    private async Task<Twins> TwinsAsync(BankAccount account, IReadOnlyList<StatementLine> lines, HashSet<string> taken, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return new Twins([], []);
        }

        var (from, to) = (lines.Min(l => l.BookingDate), lines.Max(l => l.BookingDate));
        var others = (await Db.BankTransaction.AsNoTracking().Where(t => t.BankAccountId == account.Id && t.BookingDate >= from && t.BookingDate <= to)
            .Select(t => new { t.BookingDate, t.Amount, t.BatchTotal, t.ImportKey }).ToListAsync(ct)).Where(t => !taken.Contains(t.ImportKey)).ToList();
        return new Twins(
            others.GroupBy(t => (t.BookingDate, t.Amount)).ToDictionary(g => g.Key, g => g.Count()),
            others.Where(t => t.BatchTotal is not null).Select(t => (t.BookingDate, t.BatchTotal!.Value)).ToHashSet());
    }

    /// <summary>What may be there already, for the preview and the import alike.</summary>
    /// <param name="Same">How many movements of a day and amount are there.</param>
    /// <param name="Batches">The day and the total of the batches whose parts are there.</param>
    private sealed record Twins(Dictionary<(DateOnly Day, decimal Amount), int> Same, HashSet<(DateOnly Day, decimal Total)> Batches)
    {
        /// <summary>Whether a new booking may be there already: written differently, in one sum, or in its parts.</summary>
        public bool MayHave(StatementLine line) => Same.ContainsKey((line.BookingDate, line.Amount)) || InBatch(line);

        /// <summary>How many of the new bookings may be there already: every part of a batch, and of equal ones not more than there are.</summary>
        public int Count(IReadOnlyCollection<StatementLine> fresh) => fresh.Count(InBatch)
            + fresh.Where(l => !InBatch(l)).GroupBy(l => (l.BookingDate, l.Amount)).Sum(g => Math.Min(g.Count(), Same.GetValueOrDefault(g.Key)));

        private bool InBatch(StatementLine line) => Batches.Contains((line.BookingDate, line.Amount)) || (line.BatchTotal is { } total && Same.ContainsKey((line.BookingDate, total)));
    }

    // ------------------------------------------------------------------------------------------------------------- keeping the file

    /// <summary>
    /// Keeps the file of the bank. A text in the old Windows code page is kept as UTF-8 (the files of MatBiz take no other text), and MT940 as <c>.txt</c>. When the
    /// installation does not take the kind of file at all, the import goes on without it.
    /// </summary>
    private async Task<(Guid? Id, string? Name)> KeepAsync(StatementFormat format, byte[] content, string? fileName, CancellationToken ct)
    {
        var name = FileNames.Clean(fileName);
        var ending = format switch { StatementFormat.Camt => ".xml", StatementFormat.Mt940 => ".txt", _ => ".csv" };
        if (!string.Equals(Path.GetExtension(name), ending, StringComparison.OrdinalIgnoreCase) && !(format == StatementFormat.Csv && string.Equals(Path.GetExtension(name), ".txt", StringComparison.OrdinalIgnoreCase)))
        {
            name = (name.Length > 200 ? name[..200] : name) + ending;
        }

        var files = _scope.Service<IFiles>();
        try
        {
            return ((await files.SaveAsync(new FileUpload(name, content.LongLength, new MemoryStream(content, writable: false)), FilePurpose, ct)).Id, name);
        }
        catch (BizException) when (format != StatementFormat.Camt)
        {
            var text = Encoding.UTF8.GetBytes(new string([.. CsvStatement.Decode(content).Where(c => !char.IsControl(c) || c is '\n' or '\r' or '\t')]));
            try
            {
                return ((await files.SaveAsync(new FileUpload(name, text.LongLength, new MemoryStream(text, writable: false)), FilePurpose, ct)).Id, name);
            }
            catch (BizException)
            {
                return (null, name);
            }
        }
        catch (BizException)
        {
            return (null, name);
        }
    }

    private static BankStatementFormat Format(StatementFormat format) => format switch
    {
        StatementFormat.Camt => BankStatementFormat.Camt,
        StatementFormat.Mt940 => BankStatementFormat.Mt940,
        _ => BankStatementFormat.Csv,
    };

    private static CsvMappingDto ToDto(CsvMapping m) => new()
    {
        BookingDate = m.BookingDate, ValueDate = m.ValueDate, Amount = m.Amount, Debit = m.Debit, Credit = m.Credit, DebitCreditMark = m.DebitCreditMark, Name = m.Name, Payee = m.Payee, Iban = m.Iban,
        Purpose = [.. m.Purpose.Distinct().Take(StatementLimits.Columns)], Currency = m.Currency, Reference = m.Reference, Status = m.Status, InvertSign = m.InvertSign,
    };

    private static CsvMapping FromDto(CsvMappingDto m) => new()
    {
        BookingDate = m.BookingDate, ValueDate = m.ValueDate, Amount = m.Amount, Debit = m.Debit, Credit = m.Credit, DebitCreditMark = m.DebitCreditMark, Name = m.Name, Payee = m.Payee, Iban = m.Iban,
        Purpose = [.. m.Purpose ?? []], Currency = m.Currency, Reference = m.Reference, Status = m.Status, InvertSign = m.InvertSign,
    };

    private static StatementImportDto ToDto(BankImport i, Guid account) => new()
    {
        Id = i.AppId, AccountId = account, Source = i.Source, FileName = i.FileName, FileId = i.FileId, ImportDate = DateTime.SpecifyKind(i.ImportDate, DateTimeKind.Utc), Total = i.Total,
        Added = i.Added, Duplicates = i.Duplicates, Matched = i.Matched,
    };

    /// <summary>The columns of the last CSV file of an account and the headers they belong to.</summary>
    private sealed record KeptMapping(string[] Headers, CsvMappingDto Mapping);
}
