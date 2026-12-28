using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Numbers;

namespace MatBiz.Accounting.Business;

/// <summary>A line on its way into the journal.</summary>
internal sealed record NewLine(Account Account, LedgerSides Sides, LedgerTax? Tax);

/// <summary>
/// The one place that writes into the journal, inside the transaction of the caller, who holds it (<see cref="AccountingScope.HoldAsync"/>): the number is taken in the same transaction, both sides come to
/// the same, and no closed month gets anything.
/// </summary>
internal sealed class EntryWriter(AccountingScope scope)
{
    /// <summary>Adds an entry with its lines. The caller saves.</summary>
    /// <param name="entry">The head, without its number and sum.</param>
    /// <param name="lines">The lines.</param>
    /// <param name="closedUntil">The last closed day.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>books_closed</c>, <c>before_start</c>, or what is wrong with the lines (<see cref="Refusal"/>).</exception>
    public async Task<JournalEntry> AddAsync(JournalEntry entry, IReadOnlyList<NewLine> lines, DateOnly? closedUntil, CancellationToken ct)
    {
        var (problem, line) = Ledger.Check([.. lines.Select(l => l.Sides)]);
        if (problem != LedgerProblem.None)
        {
            throw Refusal(problem, line, lines.Select(l => l.Sides));
        }

        if (closedUntil is { } closed && entry.EntryDate <= closed)
        {
            throw Closed(closed);
        }

        entry.AppId = AccountingScope.NewId(entry.AppId);
        entry.Total = lines.Sum(l => l.Sides.Debit);
        entry.Number = await scope.Service<INumbers>().NextAsync(scope.Db, AccountingModule.EntryRange, entry.EntryDate, ct);
        var position = 0;
        foreach (var l in lines)
        {
            entry.Lines.Add(new JournalLine
            {
                Position = ++position, Account = l.Account, Debit = l.Sides.Debit, Credit = l.Sides.Credit, TaxRole = l.Tax?.Role, TaxCase = l.Tax?.TaxCase, TaxPercent = l.Tax?.Percent,
            });
        }

        scope.Db.Add(entry);
        scope.Db.Publish(AccountingEvents.EntryPosted, 1, new JournalEntryEvent
        {
            Id = entry.AppId, Number = entry.Number, EntryDate = entry.EntryDate, Text = entry.Text, Source = entry.Source, ReferenceType = entry.ReferenceType, ReferenceId = entry.ReferenceId,
            ReferenceLabel = entry.ReferenceLabel, ReversesId = entry.Reverses?.AppId, Total = entry.Total, Currency = (await scope.CompanyAsync(ct)).Currency,
        });
        return entry;
    }

    public static BizException Closed(DateOnly until) => AccountingScope.At(nameof(PostingInput.EntryDate), "books_closed", "accounting.Error.BooksClosed", until);

    /// <summary>What is wrong with the lines, for the one who wrote them.</summary>
    public static BizException Refusal(LedgerProblem problem, int? line, IEnumerable<LedgerSides> lines)
    {
        var error = problem switch
        {
            LedgerProblem.TooFewLines => new BizException("too_few_lines", "accounting.Error.TooFewLines"),
            LedgerProblem.NotBalanced => new BizException("not_balanced", "accounting.Error.NotBalanced", Math.Abs(Ledger.Difference(lines))),
            LedgerProblem.BothSides => new BizException("both_sides", "accounting.Error.BothSides"),
            LedgerProblem.TooFine => new BizException("too_fine", "accounting.Error.TooFine"),
            LedgerProblem.TooLarge => new BizException("too_large", "accounting.Error.TooLarge"),
            LedgerProblem.Negative => new BizException("negative", "accounting.Error.Negative"),
            _ => new BizException("no_amount", "accounting.Error.NoAmount"),
        };
        if (line is { } index)
        {
            error.Field = $"{nameof(PostingInput.Lines)}[{index}]";
        }

        return error;
    }
}
