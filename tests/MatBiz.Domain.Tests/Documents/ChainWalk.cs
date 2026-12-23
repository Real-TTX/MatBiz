using System.Globalization;
using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>
/// The documents a <see cref="ChainWalk"/> goes through: the rules alone (<see cref="RuleBook"/>), or the server with its database (MatBiz.Tests
/// takes this file as a link), so that both are held against the same walks.
/// </summary>
internal interface IChainBook
{
    /// <summary>An issued note.</summary>
    Task<WalkDocument> NoteAsync(IReadOnlyList<WalkPosition> positions, decimal? discountPercent, decimal? discountAmount);

    /// <summary>What each line has open for documents of a type, in the order of the lines.</summary>
    Task<IReadOnlyList<decimal>> OpenAsync(WalkDocument document, string type);

    /// <summary>An issued document made from <paramref name="sources"/>: the quantities per line, or everything that is open.</summary>
    Task<WalkDocument> SuccessorAsync(string type, IReadOnlyList<WalkDocument> sources, IReadOnlyDictionary<Guid, decimal>? quantities);

    /// <summary>An issued counter document: the quantities per line, or everything that is left.</summary>
    Task<WalkDocument> CounterAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities);

    /// <summary>A draft of a counter document, some of its quantities then changed by hand (both with the sign of the line it takes back).</summary>
    Task<WalkDocument> CounterDraftAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities, IReadOnlyDictionary<Guid, decimal>? byHand);

    /// <summary>A draft of a document made from <paramref name="source"/>: the quantities per line, or everything that is open.</summary>
    Task<WalkDocument> SuccessorDraftAsync(string type, WalkDocument source, IReadOnlyDictionary<Guid, decimal>? quantities);

    /// <summary>
    /// Saves a draft of a successor with quantities typed in by hand (per line of the draft), its discount as it was; and whether it cannot be issued now.
    /// </summary>
    Task<(WalkDocument Draft, bool Wrong)> ByHandAsync(WalkDocument draft, IReadOnlyDictionary<Guid, decimal> quantities);

    /// <summary>Issues a draft.</summary>
    Task<WalkDocument> IssueAsync(WalkDocument draft);

    /// <summary>Deletes a draft.</summary>
    Task DeleteAsync(WalkDocument draft);

    /// <summary>Takes an issued note out of use, without a counter document.</summary>
    Task WithdrawAsync(WalkDocument note);
}

/// <summary>A line of a note to write.</summary>
internal sealed record WalkPosition(decimal Quantity, decimal Price, decimal DiscountPercent, bool Reduced);

/// <summary>A line of a document of a walk.</summary>
internal sealed record WalkLine(Guid Id, Guid? Before, decimal Quantity);

/// <summary>A document of a walk with its totals.</summary>
internal sealed record WalkDocument(Guid Id, string Type, IReadOnlyList<WalkLine> Lines, decimal? DiscountAmount, decimal Net, decimal Tax);

/// <summary>The drafts that lie around on a <see cref="ChainWalk"/>.</summary>
internal enum WalkDrafts
{
    /// <summary>None: every document is issued as it is made.</summary>
    None,

    /// <summary>Drafts of counter documents: right ones, some turned around by hand, and some that take back the same pieces as another.</summary>
    Counters,

    /// <summary>Those and drafts of bills: right ones, and some typed over, turned around or reduced by hand.</summary>
    Bills,
}

/// <summary>
/// One random chain of documents: one or two notes, orders and deliveries in parts, bills from any of them, corrections and cancellations of
/// each, then everything that is still open is billed. The walk keeps its own account of the pieces and of the money and holds after every
/// step that no piece stands billed twice, and at the end that the bills less their corrections give the total of the notes less theirs.
/// With <see cref="WalkDrafts"/>, drafts lie around for a while too, until they are issued or deleted. A bill typed over or turned around is set
/// right again before its issue; a reduced one is issued with the discount it had, which the bills after it catch up with.
/// </summary>
internal sealed class ChainWalk
{
    public const string NoteType = "test.note";
    public const string OrderType = "test.order";
    public const string SlipType = "test.slip";
    public const string BillType = "test.bill";

    private readonly IChainBook _book;
    private readonly Random _random;
    private readonly List<Paper> _papers = [];
    private readonly List<Position> _notes = [];
    private readonly List<(Paper Paper, WalkDocument Document, int Number)> _drafts = [];
    private readonly List<BillDraft> _bills = [];
    private readonly WalkDrafts _with;
    private bool _reduced;
    private int _numbers;
    private bool _amount;
    private decimal _step = 1m;

    private ChainWalk(IChainBook book, int seed, WalkDrafts drafts)
    {
        _book = book;
        _random = new Random(seed);
        _with = drafts;
    }

    /// <summary>What happened, one line per document: the same for the rules and for the server.</summary>
    public List<string> Log { get; } = [];

    /// <summary>How many cents the bills are off the notes, and how many documents were written.</summary>
    public (decimal Off, int Documents) Result { get; private set; }

    /// <summary>
    /// Walks the chain of <paramref name="seed"/> with up to <paramref name="steps"/> documents before everything is billed, with
    /// <paramref name="drafts"/> among them or without.
    /// </summary>
    public static async Task<ChainWalk> RunAsync(IChainBook book, int seed, int steps = 12, WalkDrafts drafts = WalkDrafts.None)
    {
        var walk = new ChainWalk(book, seed, drafts);
        try
        {
            await walk.WalkAsync(steps);
        }
        catch (Exception e) when (e is not ChainWalkException)
        {
            throw new ChainWalkException($"Chain {seed}: {e.Message}\n{string.Join('\n', walk.Log)}", e);
        }

        return walk;
    }

    private async Task WalkAsync(int steps)
    {
        await WriteNotesAsync();
        for (var i = _random.Next(3, steps + 1); i > 0; i--)
        {
            await StepAsync();
            Check();
        }

        // bill whatever is open, in any order; then what the drafts held, once they are issued or deleted
        await BillAllAsync();
        if (_drafts.Count + _bills.Count > 0)
        {
            while (_drafts.Count > 0)
            {
                await SettleAsync();
                Check();
            }

            while (_bills.Count > 0)
            {
                await SettleBillAsync();
                Check();
            }

            await BillAllAsync();
        }

        Finish();
    }

    private async Task BillAllAsync()
    {
        for (var bills = 0; await BillAsync(all: true); bills++)
        {
            Check();
            Hold(bills < 200, "the billing never ends");
        }
    }

    // ------------------------------------------------------------------------------------------------------------- steps

    private async Task WriteNotesAsync()
    {
        // whole prices with a percent, for a percent is rounded on each document; cents with an amount
        _amount = _random.Next(3) > 0;
        decimal? percent = !_amount && _random.Next(2) == 0 ? _random.Next(1, 40) : null;
        _step = !_amount && _random.Next(3) == 0 ? 0.5m : 1m;
        for (var notes = _amount ? 1 : _random.Next(1, 3); notes > 0; notes--)
        {
            List<WalkPosition> positions;
            decimal total;
            do
            {
                positions = [.. Enumerable.Range(0, _random.Next(1, 4)).Select(_ => PositionOf(percent is null))];
                total = positions.Sum(p => DocumentMath.LineAmount(p.Quantity, p.Price, p.DiscountPercent));
            }
            while (total <= 0m);

            decimal? amount = _amount ? Math.Max(0.01m, Math.Round(total * _random.Next(1, 1001) / (_random.Next(4) == 0 ? 1000m : 3000m), 2)) : null;
            var note = await _book.NoteAsync(positions, percent, amount);
            var paper = Add(note, []);
            paper.Percent = percent ?? 0m;
            paper.Amount = amount;
            foreach (var (line, position) in paper.Lines.Zip(positions))
            {
                line.Price = position;
                _notes.Add(line);
            }

            Log[^1] += $" prices {string.Join(' ', positions.Select(p => Text(p.Price) + (p.DiscountPercent > 0m ? "-" + Text(p.DiscountPercent) + "%" : string.Empty) + (p.Reduced ? "r" : string.Empty)))}, percent {Text(percent)}";
        }
    }

    private WalkPosition PositionOf(bool ownDiscount)
    {
        var whole = !_amount || _random.Next(2) == 0;
        var price = whole ? 2m * _random.Next(1, 300) : _random.Next(1, 40_000) / 100m;
        decimal discount = whole && ownDiscount && _random.Next(3) == 0 ? (_random.Next(2) == 0 ? 10m : 50m) : 0m;
        var deduction = _random.Next(5) == 0;
        return new WalkPosition(deduction ? -_random.Next(1, 4) : _step * _random.Next(1, 25), price, discount, _random.Next(3) == 0);
    }

    private async Task StepAsync()
    {
        switch (_random.Next(_with switch { WalkDrafts.None => 12, WalkDrafts.Counters => 18, _ => 26 }))
        {
            case >= 18 and <= 22:
                await BillDraftAsync();
                break;
            case >= 23:
                await SettleBillAsync();
                break;
            case 12 or 13 or 14 or 15:
                await DraftAsync();
                break;
            case 16 or 17:
                await SettleAsync();
                break;
            case 0 or 1 or 2:
                await BillAsync(all: false);
                break;
            case 3 or 4 or 5:
                await SuccessorAsync(OrderType, Standing(NoteType));
                break;
            case 6:
                await SuccessorAsync(SlipType, Standing(OrderType));
                break;
            case 7 or 8:
                await CounterAsync(BillType);
                break;
            case 9 or 10:
                await CounterAsync(_random.Next(3) == 0 ? SlipType : OrderType);
                break;
            default:
                if (_random.Next(5) > 0 || Standing(NoteType) is not { Count: > 0 } notes || _reduced)
                {
                    await CounterAsync(NoteType);
                }
                else
                {
                    var note = notes[_random.Next(notes.Count)];
                    await _book.WithdrawAsync(note.Document);
                    note.Withdrawn = true;
                    note.Lines.ForEach(l => l.Left = 0m);
                    Log.Add($"note {note.Number} withdrawn");
                }

                break;
        }
    }

    private async Task<bool> BillAsync(bool all) => await SuccessorAsync(BillType, Standing(NoteType, OrderType, SlipType), all);

    /// <summary>A document from one source, or from two when no discount is an amount; false when nothing is open.</summary>
    private async Task<bool> SuccessorAsync(string type, List<Paper> standing, bool all = false)
    {
        if (_reduced && type != BillType)
        {
            return false;
        }

        // the guids of two books differ: whatever is chosen goes by the order of the documents
        foreach (var first in standing.OrderBy(_ => _random.Next()).ToList())
        {
            var open = await OpenAsync(first, type);
            if (open.Count == 0)
            {
                continue;
            }

            List<Paper> sources = [first];
            if (!_amount && standing.Count > 1 && _random.Next(3) == 0)
            {
                sources.Add(standing.Where(p => p != first).ElementAt(_random.Next(standing.Count - 1)));
            }

            // some of the lines of the first one, each in part or whole
            var quantities = !all && _random.Next(3) > 0 ? PartOf(open) : null;
            Add(await _book.SuccessorAsync(type, [.. sources.Select(s => s.Document)], quantities), sources);
            return true;
        }

        return false;
    }

    /// <summary>
    /// A draft of a bill: as it is made, one of its lines typed over with more than its source ever had, the whole turned around, or one of its
    /// lines reduced. The first ones are set right again later, the reduced one stays. Typed over with a quantity that fits the line, but not beside
    /// the other drafts there, it is set right as soon as another bill is made: with one of the others gone it would be right as it is.
    /// </summary>
    private async Task BillDraftAsync()
    {
        var standing = _reduced ? [] : Standing(NoteType, OrderType, SlipType);
        foreach (var source in standing.OrderBy(_ => _random.Next()).ToList())
        {
            var open = await OpenAsync(source, BillType);
            if (open.Count == 0)
            {
                continue;
            }

            var made = await _book.SuccessorDraftAsync(BillType, source.Document, _random.Next(3) > 0 ? PartOf(open) : null);
            var line = made.Lines[_random.Next(made.Lines.Count)];
            var size = Math.Abs(line.Quantity);
            var most = source.Lines.Single(l => l.Id == line.Before).Size;
            var kind = _random.Next(4);
            if (kind == 1 && _random.Next(2) == 0 && TooManyTogether(source, source.Lines.Single(l => l.Id == line.Before)) is { } typed)
            {
                var (over, wrong) = await _book.ByHandAsync(made, new Dictionary<Guid, decimal> { [line.Id] = Math.Sign(line.Quantity) * typed });
                Hold(wrong, "too many pieces beside the other drafts");
                Log.Add($"bill draft {++_numbers} from [{source.Number}] [{Quantities(source, made)}] for a moment [{Quantities(source, over)}] discount {Text(made.DiscountAmount)}");
                await BillAsync(all: false);
                (made, _) = await _book.ByHandAsync(over, made.Lines.ToDictionary(l => l.Id, l => l.Quantity));
                _bills.Add(new BillDraft(source, made, made, _numbers));
                return;
            }

            Dictionary<Guid, decimal>? byHand = kind switch
            {
                1 => new() { [line.Id] = Math.Sign(line.Quantity) * (most + (_step * _random.Next(1, (int)(9m * most / _step) + 1))) },
                2 => made.Lines.ToDictionary(l => l.Id, l => -l.Quantity),
                3 when size > _step && MayReduce() => new() { [line.Id] = Math.Sign(line.Quantity) * _step * _random.Next(1, (int)(size / _step)) },
                _ => null,
            };

            var bill = new BillDraft(source, made, made, ++_numbers);
            if (byHand is not null)
            {
                var (draft, wrong) = await _book.ByHandAsync(made, byHand);
                Hold(wrong == (kind is 1 or 2), "a draft typed over or turned around cannot be issued, a reduced one can");
                _reduced |= kind == 3;
                bill = bill with { Right = kind == 3 ? draft : made, Now = draft };
            }

            _bills.Add(bill);
            Log.Add($"bill draft {bill.Number} from [{source.Number}] [{Quantities(source, made)}] now [{Quantities(source, bill.Now)}] discount {Text(made.DiscountAmount)}");
            return;
        }
    }

    /// <summary>A quantity that is left of a line after the issued bills, but not beside the drafts that are there, each as it was made; null for none.</summary>
    private decimal? TooManyTogether(Paper source, Position line)
    {
        var left = line.Left - Billed(line);
        var others = _bills.Where(b => b.Source == source && b.Now == b.Right).SelectMany(b => b.Now.Lines).Where(l => l.Before == line.Id).Sum(l => Math.Abs(l.Quantity));
        return others == 0m || others > left ? null : left - (_step * _random.Next(0, (int)(others / _step)));
    }

    /// <summary>
    /// A bill with less pieces keeps the discount it had, and the bills after it from the same document catch up with that. Nobody does when its rest
    /// is taken back instead, or billed through an order, which has a discount of its own; and with a deduction the share of the last bill may go the
    /// other way, which is cut at nothing. Another draft beside it has its amount already and catches up with nothing more. So a bill is reduced only
    /// where notes of goods are billed directly and no other draft of a bill lies around, and after it bills are made and issued at once.
    /// </summary>
    private bool MayReduce() =>
        _bills.Count == 0
        && _notes.All(n => n.Sign > 0)
        && _papers.All(p => p.Document.Type is NoteType or BillType)
        && _drafts.All(d => d.Paper.Document.Type == BillType);

    /// <summary>Sets a draft of a bill right again, then issues it when its pieces are still there, or deletes it.</summary>
    private async Task SettleBillAsync()
    {
        if (_bills.Count == 0)
        {
            return;
        }

        var bill = _bills[_random.Next(_bills.Count)];
        _bills.Remove(bill);
        var (draft, wrong) = await _book.ByHandAsync(bill.Now, bill.Right.Lines.ToDictionary(l => l.Id, l => l.Quantity));
        if (!wrong && _random.Next(3) > 0)
        {
            Log.Add($"bill draft {bill.Number} issued");
            Add(await _book.IssueAsync(draft), [bill.Source]);
        }
        else
        {
            await _book.DeleteAsync(draft);
            Log.Add($"bill draft {bill.Number} deleted{(wrong ? ", its pieces are gone" : string.Empty)}");
        }
    }

    private static string Quantities(Paper source, WalkDocument made) =>
        string.Join(' ', made.Lines.Select(l => $"{source.Lines.FindIndex(p => p.Id == l.Before)}:{Text(l.Quantity)}"));

    /// <summary>Some of the lines that have something open, each in part or whole; null for none.</summary>
    private Dictionary<Guid, decimal>? PartOf(List<(Position Line, decimal Size)> open)
    {
        var quantities = new Dictionary<Guid, decimal>();
        foreach (var (line, size) in open)
        {
            var part = _step * _random.Next(0, (int)(size / _step) + 1);
            if (part > 0m)
            {
                quantities[line.Id] = line.Sign * part;
            }
        }

        return quantities.Count == 0 ? null : quantities;
    }

    private async Task<List<(Position Line, decimal Size)>> OpenAsync(Paper paper, string type)
    {
        var open = await _book.OpenAsync(paper.Document, type);
        Hold(open.Count == paper.Lines.Count, "an open quantity per line");
        var result = new List<(Position, decimal)>();
        foreach (var (line, quantity) in paper.Lines.Zip(open))
        {
            Hold(quantity * line.Sign >= 0m && Math.Abs(quantity) <= line.Size, $"{Text(quantity)} open of {Text(line.Sign * line.Size)}");
            if (quantity != 0m)
            {
                result.Add((line, Math.Abs(quantity)));
            }
        }

        return result;
    }

    private async Task CounterAsync(string type)
    {
        if (ToTakeBack(type) is not { } paper)
        {
            return;
        }

        var quantities = _random.Next(3) > 0 ? PartOf(paper) : null;
        TakeBack(paper, await _book.CounterAsync(paper.Document, quantities));
        Hold(quantities is not null || paper.Lines.All(l => Free(l) == 0m), "a cancellation takes back everything");
    }

    /// <summary>
    /// A draft of a counter document: as it is made, or one of its lines turned around or set to any quantity up to twice the line, so that it
    /// takes back what another one takes back as well.
    /// </summary>
    private async Task DraftAsync()
    {
        if (ToTakeBack(NoteType, OrderType, SlipType, BillType) is not { } paper || PartOf(paper) is not { } quantities)
        {
            return;
        }

        Dictionary<Guid, decimal>? byHand = null;
        var kind = _random.Next(3);
        if (kind > 0)
        {
            var line = paper.Lines.Where(l => quantities.ContainsKey(l.Id)).ElementAt(_random.Next(quantities.Count));
            byHand = new() { [line.Id] = kind == 1 ? -quantities[line.Id] : line.Sign * _step * _random.Next(1, (int)(2m * line.Size / _step) + 1) };
        }

        var draft = await _book.CounterDraftAsync(paper.Document, quantities, byHand);
        _drafts.Add((paper, draft, ++_numbers));
        Log.Add($"draft {_numbers}: {Taking(paper, draft)}");
    }

    /// <summary>Issues a draft that takes back what is there to take back, or deletes it.</summary>
    private async Task SettleAsync()
    {
        if (_drafts.Count == 0)
        {
            return;
        }

        var draft = _drafts[_random.Next(_drafts.Count)];
        _drafts.Remove(draft);
        var right = !draft.Paper.Withdrawn && draft.Paper.Lines.All(l => draft.Document.Lines.Where(d => d.Before == l.Id).All(d => d.Quantity * l.Sign < 0m && Math.Abs(d.Quantity) <= Free(l)));
        if (right && _random.Next(3) > 0)
        {
            Log.Add($"draft {draft.Number} issued");
            TakeBack(draft.Paper, await _book.IssueAsync(draft.Document));
        }
        else
        {
            await _book.DeleteAsync(draft.Document);
            Log.Add($"draft {draft.Number} deleted");
        }
    }

    /// <summary>A document with something left to take back, the drafts apart.</summary>
    private Paper? ToTakeBack(params string[] types)
    {
        var standing = Standing(types).Where(p => p.Lines.Any(l => Free(l) > 0m) && (!_reduced || p.Document.Type == BillType)).ToList();
        return standing.Count == 0 ? null : standing[_random.Next(standing.Count)];
    }

    /// <summary>Some of what is left of the lines of a document; null for nothing.</summary>
    private Dictionary<Guid, decimal>? PartOf(Paper paper)
    {
        var quantities = new Dictionary<Guid, decimal>();
        foreach (var line in paper.Lines.Where(l => Free(l) > 0m))
        {
            var part = _step * _random.Next(0, (int)(Free(line) / _step) + 1);
            if (part > 0m)
            {
                quantities[line.Id] = line.Sign * part;
            }
        }

        return quantities.Count == 0 ? null : quantities;
    }

    /// <summary>What neither issued counter documents nor drafts of them take back of a line; a draft turned around takes nothing.</summary>
    private decimal Free(Position line) =>
        Math.Max(0m, line.Left - _drafts.SelectMany(d => d.Document.Lines).Where(l => l.Before == line.Id).Sum(l => Math.Max(0m, -l.Quantity * line.Sign)));

    private void TakeBack(Paper paper, WalkDocument counter)
    {
        foreach (var back in counter.Lines)
        {
            var line = paper.Lines.Single(l => l.Id == back.Before);
            Hold(back.Quantity * line.Sign < 0m && Math.Abs(back.Quantity) <= line.Left, "a counter document takes back what is left");
            line.Left -= Math.Abs(back.Quantity);
        }

        paper.Net += counter.Net;
        paper.Tax += counter.Tax;
        paper.Counters.Add(Lever([.. counter.Lines.Select(l => paper.Lines.Single(p => p.Id == l.Before).Value(Math.Abs(l.Quantity)))]));
        Log.Add(Taking(paper, counter));
    }

    private static string Taking(Paper paper, WalkDocument counter) =>
        $"{Short(paper.Document.Type)} {paper.Number} takes back [{string.Join(' ', counter.Lines.Select(l => $"{paper.Lines.FindIndex(p => p.Id == l.Before)}:{Text(l.Quantity)}"))}] discount {Text(counter.DiscountAmount)} = {Text(counter.Net)}";

    // ------------------------------------------------------------------------------------------------------------- the account of the walk

    /// <summary>The documents of the types that are not taken back whole.</summary>
    private List<Paper> Standing(params string[] types) => [.. _papers.Where(p => types.Contains(p.Document.Type) && !p.Withdrawn && p.Lines.Any(l => l.Left > 0m))];

    private Paper Add(WalkDocument document, IReadOnlyList<Paper> sources)
    {
        var paper = new Paper(document, _papers.Count, document.Net, document.Tax);
        foreach (var line in document.Lines)
        {
            var before = sources.SelectMany(s => s.Lines).SingleOrDefault(l => l.Id == line.Before);
            var position = new Position(line.Id, paper, line.Quantity) { Price = before?.Price };
            before?.After.Add(position);
            paper.Lines.Add(position);
            Hold(sources.Count == 0 || (before is not null && line.Quantity * before.Sign > 0m), "a line goes back to a line of a source");
        }

        _papers.Add(paper);
        Log.Add($"{Short(document.Type)} {paper.Number} from [{string.Join(' ', sources.Select(s => s.Number))}] [{string.Join(' ', document.Lines.Select(l => (sources.Count == 0 ? string.Empty : Place(l.Before, sources) + ":") + Text(l.Quantity)))}] discount {Text(document.DiscountAmount)} = {Text(document.Net)}");
        return paper;

        static string Place(Guid? before, IReadOnlyList<Paper> sources) =>
            sources.Select(s => (s.Number, Line: s.Lines.FindIndex(l => l.Id == before))).Where(x => x.Line >= 0).Select(x => $"{x.Number}.{x.Line}").Single();
    }

    /// <summary>
    /// No piece stands billed twice. The pieces a line can still answer for only become fewer: they are what is left of it after its counter
    /// documents, or what stands of what was made from it, when that is more (what was ordered before a correction is still billed).
    /// </summary>
    private void Check()
    {
        foreach (var line in _papers.Where(p => p.Document.Type != BillType).SelectMany(p => p.Lines))
        {
            var billed = Billed(line);
            Hold(billed <= line.Size, $"{Text(billed)} billed of {Text(line.Size)} on {Short(line.Paper.Document.Type)} {line.Paper.Number}");
            Hold(billed <= line.Pieces, $"{Text(billed)} billed where {Text(line.Pieces)} stand on {Short(line.Paper.Document.Type)} {line.Paper.Number}");
        }

        foreach (var note in _notes)
        {
            Renew(note);
        }

        static void Renew(Position line)
        {
            line.After.ForEach(Renew);
            line.Pieces = Math.Min(line.Pieces, Math.Max(line.Left, line.After.Sum(Held)));
        }

        static decimal Held(Position line) => line.Paper.Document.Type == BillType ? line.Left : Math.Max(line.Left, Math.Min(line.Pieces, line.After.Sum(Held)));
    }

    private static decimal Billed(Position line) => line.After.Sum(l => l.Paper.Document.Type == BillType ? l.Left : Billed(l));

    /// <summary>Everything is billed: nothing is forgotten, and the money of the bills is the money of the notes, each less its corrections.</summary>
    private void Finish()
    {
        foreach (var note in _notes)
        {
            Hold(Billed(note) >= note.Left, $"{Text(Billed(note))} billed, {Text(note.Left)} left on note {note.Paper.Number}");
        }

        var bills = _papers.Where(p => p.Document.Type == BillType).ToList();
        var net = bills.Sum(p => p.Net);
        var documents = _papers.Count + _papers.Sum(p => p.Counters.Count);

        // a discount stands on whole cents: on a document whose goods and deductions nearly cancel, a cent weighs more on a part of it
        var cent = _amount ? 0.01m : 0m;
        var lever = $"(a cent weighs {Text(_papers.Select(p => Lever(p)).Concat(_papers.SelectMany(p => p.Counters)).Max())} times)";
        if (_notes.All(n => Billed(n) == n.Left) && _papers.All(p => !p.Withdrawn))
        {
            var notes = _papers.Where(p => p.Document.Type == NoteType).ToList();
            Hold(Math.Abs(net - notes.Sum(p => p.Net)) <= 0.02m, $"{Text(net)} billed of {Text(notes.Sum(p => p.Net))} {lever}");

            // every document rounds its tax for itself, once per rate, and spreads its discount over the rates; a reduced one has that of others
            var tax = 0.02m + (0.01m * documents) + (0.19m * cent * _papers.Sum(p => Lever(p) + p.Counters.Sum()));
            Hold(_reduced || Math.Abs(bills.Sum(p => p.Tax) - notes.Sum(p => p.Tax)) <= tax, $"tax {Text(bills.Sum(p => p.Tax))} billed of {Text(notes.Sum(p => p.Tax))} {lever}");
        }

        // orders from before a correction still stand, so more than the rest of the note is billed: each piece at its price less its discount
        var value = _notes.GroupBy(n => n.Paper).Sum(g =>
        {
            var billed = g.Sum(n => n.Value(Billed(n)));
            return (billed * (1m - (g.Key.Percent / 100m))) - (g.Key.Amount is { } amount ? amount * (billed / g.Sum(n => n.Value(n.Size))) : 0m);
        });
        Result = (Math.Abs(net - value), documents);
        Hold(Result.Off <= 0.02m + (cent * _papers.Where(p => p.Document.Type is OrderType or SlipType).Sum(p => Lever(p))), $"{Text(net)} billed for pieces worth {Text(value)} {lever}");
    }

    /// <summary>
    /// How much a cent of the discount of a document weighs on a part of it: 1 without deductions. 354.00 and -356.00 have -0.30 of a discount
    /// that is -0.3007 by value; billed whole that is nothing, but when a correction leaves only the deduction, the rounding weighs 178 times.
    /// </summary>
    private static decimal Lever(IReadOnlyCollection<decimal> values)
    {
        var worth = Math.Abs(values.Sum());
        return worth == 0m ? 1_000_000m : values.Sum(v => Math.Abs(v)) / worth;
    }

    private static decimal Lever(Paper paper) => Lever([.. paper.Lines.Select(l => l.Value(l.Size))]);

    private void Hold(bool holds, string what)
    {
        if (!holds)
        {
            throw new InvalidOperationException(what);
        }
    }

    private static string Short(string type) => type["test.".Length..];

    private static string Text(decimal? amount) => amount is { } a ? a.ToString("0.###", CultureInfo.InvariantCulture) : "-";

    /// <summary>A draft of a bill: as it was made, as it is issued one day, and as it is now.</summary>
    private sealed record BillDraft(Paper Source, WalkDocument Right, WalkDocument Now, int Number);

    /// <summary>A regular document in the account: its money less that of its counter documents.</summary>
    private sealed class Paper(WalkDocument document, int number, decimal net, decimal tax)
    {
        public WalkDocument Document { get; } = document;

        public int Number { get; } = number;

        public List<Position> Lines { get; } = [];

        public decimal Net { get; set; } = net;

        public decimal Tax { get; set; } = tax;

        public decimal Percent { get; set; }

        public decimal? Amount { get; set; }

        /// <summary>The <see cref="Lever(Paper)"/> of each of its counter documents.</summary>
        public List<decimal> Counters { get; } = [];

        public bool Withdrawn { get; set; }
    }

    /// <summary>A line in the account, its quantities without the sign.</summary>
    private sealed class Position(Guid id, Paper paper, decimal quantity)
    {
        public Guid Id { get; } = id;

        public Paper Paper { get; } = paper;

        public int Sign { get; } = Math.Sign(quantity);

        public decimal Size { get; } = Math.Abs(quantity);

        /// <summary>What its counter documents left.</summary>
        public decimal Left { get; set; } = Math.Abs(quantity);

        /// <summary>The most that may stand billed of it.</summary>
        public decimal Pieces { get; set; } = Math.Abs(quantity);

        public List<Position> After { get; } = [];

        public WalkPosition? Price { get; set; }

        public decimal Value(decimal size) => DocumentMath.LineAmount(Sign * size, Price!.Price, Price.DiscountPercent);
    }
}

/// <summary>A chain that breaks a rule, with everything that led there.</summary>
internal sealed class ChainWalkException(string message, Exception inner) : Exception(message, inner);
