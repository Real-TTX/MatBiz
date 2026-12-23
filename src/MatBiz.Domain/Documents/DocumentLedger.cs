namespace MatBiz.Domain.Documents;

/// <summary>An item line of a document as its chain sees it: its quantity, the line it was made from, and the document it stands on.</summary>
public sealed record ChainLine
{
    /// <summary>The id of the line.</summary>
    public required Guid Id { get; init; }

    /// <summary>The line it was made from; on a counter document the line it takes back.</summary>
    public Guid? Before { get; init; }

    /// <summary>The quantity: negative for a deduction, and on a counter document with the other sign than the line it takes back.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>The id of its document.</summary>
    public required Guid Document { get; init; }

    /// <summary>The type of its document.</summary>
    public required string TypeId { get; init; }

    /// <summary>Whether its document is a regular one or a counter document.</summary>
    public DocumentKind Kind { get; init; }

    /// <summary>The phase of its document.</summary>
    public DocumentPhase Phase { get; init; }

    /// <summary>When its document was issued; null for a draft.</summary>
    public DateTime? IssuedAt { get; init; }

    /// <summary>The order in which the documents were made: it decides between two that were issued at the same moment.</summary>
    public long Order { get; init; }
}

/// <summary>
/// What is left of lines for documents of one type (V-04), while one document takes from them. What a line gives is gone from it and from every
/// line before it, so a piece reaches a bill once, whichever way it goes: straight from the order, through one delivery or through two. All
/// quantities have the sign of their line (a deduction of -1 has -1 open).
/// </summary>
/// <remarks>
/// Three things limit what a line has open: the line itself less its counter documents and less what was taken; the same for every line before
/// it; and what counter documents leave of those (<c>Standing</c>). A counter document takes back what is still free first: what was ordered or
/// delivered before a correction still stands, but the correction leaves nothing beside it.
/// </remarks>
public sealed class DocumentLedger
{
    private const int MaxDepth = 32;

    private readonly Dictionary<Guid, ChainLine> _lines;
    private readonly ILookup<Guid, ChainLine> _after;
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly string _targetTypeId;
    private readonly Guid? _document;

    /// <summary>A ledger for documents of <paramref name="targetTypeId"/>.</summary>
    /// <param name="lines">The lines asked for with every line before them and every line made from one of those, counter documents too.</param>
    /// <param name="targetTypeId">The type of the documents that take.</param>
    /// <param name="document">The document at hand, when it is among the lines: what it takes is told with <see cref="Take"/>.</param>
    public DocumentLedger(IEnumerable<ChainLine> lines, string targetTypeId, Guid? document = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrEmpty(targetTypeId);
        _lines = lines.DistinctBy(l => l.Id).ToDictionary(l => l.Id);
        _after = _lines.Values.Where(l => l.Before is not null).ToLookup(l => l.Before!.Value);
        _targetTypeId = targetTypeId;
        _document = document;
    }

    /// <summary>Whether the ledger has the line.</summary>
    public bool Knows(Guid line) => _lines.ContainsKey(line);

    /// <summary>Whether the document of the line is cancelled: it has nothing open.</summary>
    public bool IsCancelled(Guid line) => _lines.TryGetValue(line, out var found) && found.Phase == DocumentPhase.Cancelled;

    /// <summary>The direction of the line: 1, -1 for a deduction, 0 for a line without a quantity or one the ledger does not have.</summary>
    public int Sign(Guid line) => _lines.TryGetValue(line, out var found) ? Math.Sign(found.Quantity) : 0;

    /// <summary>What issued documents of the type took of the line, directly or through others, less their issued counter documents.</summary>
    public decimal Taken(Guid line) => Find(line)?.Taken ?? 0m;

    /// <summary>The same for drafts; one made from a cancelled document takes nothing of the lines before that one, for it is never issued.</summary>
    public decimal Drafted(Guid line) => Find(line)?.Drafted ?? 0m;

    /// <summary>What is taken, drafted, and taken by the document at hand.</summary>
    public decimal Used(Guid line) => Find(line)?.Used ?? 0m;

    /// <summary>What counter documents of its own document take back of the line (drafts too): with the other sign.</summary>
    public decimal Countered(Guid line) => Find(line)?.Countered ?? 0m;

    /// <summary>The part of <see cref="Countered"/> that only drafts take back, after the issued ones: at most what those leave.</summary>
    public decimal CounterDrafted(Guid line) => Find(line)?.CounterDrafted ?? 0m;

    /// <summary>The lines of the documents that took from the line (issued less their counter documents, and drafts), one entry per line.</summary>
    public IReadOnlyList<(Guid Document, decimal Quantity)> Targets(Guid line) => [.. (Find(line)?.Targets ?? []).Select(t => (t.Document, t.Quantity))];

    /// <summary>What may still be taken of the line.</summary>
    public decimal Open(Guid line)
    {
        var path = Path(line);
        if (path.Count == 0 || IsCancelled(line))
        {
            return 0m;
        }

        var self = path[0];
        var open = self.Size(self.Line.Quantity + self.Countered - self.Used);
        foreach (var before in path.Skip(1))
        {
            open = Math.Min(open, before.Size(before.Standing - before.Used));
        }

        return self.Sign * open;
    }

    /// <summary>Takes <paramref name="quantity"/> off the line and every line before it; a quantity that goes the other way takes nothing.</summary>
    public void Take(Guid line, decimal quantity)
    {
        foreach (var entry in Path(line))
        {
            entry.Used += entry.Sign * entry.Size(quantity);
        }
    }

    /// <summary>
    /// The chain as the discount of a document sees it (<see cref="DiscountShare"/>), <paramref name="lines"/> being its item lines: without the
    /// drafts made from it that are wrong, their pieces and with them their money. A draft is wrong when it has more than the issued documents
    /// leave of a line it goes back to, up to the document at hand (100 pieces of an order of 10, whose quote has 1000), or none of the pieces
    /// of the document: typed over or turned around by hand, its amount belongs to another quantity than the one it shows. When drafts have too
    /// much of a line only together, one of them is wrong and nobody can tell which: all that hold pieces of it are left out. Only the
    /// discount leaves them out; what is open is asked of this ledger, where every draft counts. In the new one nothing is taken yet
    /// (<see cref="Take"/>).
    /// </summary>
    public DocumentLedger ForDiscount(IReadOnlySet<Guid> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var pieces = _lines.Values
            .Where(l => l.Phase == DocumentPhase.Draft && l.Kind == DocumentKind.Regular && l.TypeId == _targetTypeId)
            .SelectMany(l => Way(l).Select((before, step) => new DraftPieces(l.Document, before, step == 0, before.Size(l.Quantity))))
            .ToList();
        var wrong = pieces.GroupBy(p => p.Document).Where(d => d.All(p => p.Size == 0m) || TooMany(d).Any()).Select(d => d.Key).ToHashSet();
        var together = TooMany(pieces.Where(p => !wrong.Contains(p.Document))).SelectMany(l => l.Where(p => p.Size > 0m)).Select(p => p.Document).ToList();
        wrong.UnionWith(together);
        return new DocumentLedger(_lines.Values.Where(l => !wrong.Contains(l.Document)), _targetTypeId, _document);

        // the lines before a line up to the one of the document at hand; none when it does not go back there, or through a cancelled document
        List<Entry> Way(ChainLine line)
        {
            var path = line.Before is { } before ? Path(before) : [];
            var way = path[..(path.FindIndex(e => lines.Contains(e.Line.Id)) + 1)];
            return way.Exists(e => e.Line.Phase == DocumentPhase.Cancelled) ? [] : way;
        }

        // the lines of which some drafts have more than the issued documents leave
        static IEnumerable<IGrouping<Entry, DraftPieces>> TooMany(IEnumerable<DraftPieces> pieces) =>
            pieces.GroupBy(p => p.Before).Where(l => l.Sum(p => p.Size) > Left(l.Key, l.All(p => p.Direct)));

        // counter documents of the line count for what is taken from it directly; what was delivered before them still stands, as in Open
        static decimal Left(Entry line, bool direct)
        {
            var left = line.Size(line.Line.Quantity + line.Countered - line.CounterDrafted - line.Taken);
            return direct ? left : Math.Max(left, line.Size(line.Standing - line.Taken));
        }
    }

    /// <summary>What may still be taken back of a line of an original: its quantity less its counter documents, drafts too, but for <paramref name="document"/>.</summary>
    public static decimal CounterOpen(ChainLine line, IEnumerable<ChainLine> after, Guid? document = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(after);
        var entry = new Entry(line);
        var back = after.Where(l => l.Before == line.Id && IsCounter(l) && l.Document != document).Sum(l => entry.Size(-l.Quantity));
        return entry.Sign * Math.Max(0m, Math.Abs(line.Quantity) - back);
    }

    /// <summary>A line of a counter document that counts: a cancelled one took nothing back.</summary>
    private static bool IsCounter(ChainLine line) => line.Kind != DocumentKind.Regular && line.Phase != DocumentPhase.Cancelled;

    /// <summary>Whether the document of <paramref name="line"/> was issued before the one of <paramref name="other"/>; a draft comes last.</summary>
    private static bool IsBefore(ChainLine line, ChainLine other) => Moment(line).CompareTo(Moment(other)) < 0;

    private static (DateTime, long) Moment(ChainLine line) => (line.IssuedAt ?? DateTime.MaxValue, line.Order);

    /// <summary>The line and the lines before it, back to the first document.</summary>
    private List<Entry> Path(Guid line)
    {
        var path = new List<Entry>();
        Guid? current = line;
        while (path.Count < MaxDepth && current is { } id && Find(id) is { } entry)
        {
            path.Add(entry);
            current = entry.Line.Before;
        }

        return path;
    }

    private Entry? Find(Guid line) => _lines.TryGetValue(line, out var found) ? EntryOf(found, 0) : null;

    private Entry EntryOf(ChainLine line, int depth)
    {
        if (!_entries.TryGetValue(line.Id, out var entry))
        {
            _entries[line.Id] = entry = Read(line, depth);
        }

        return entry;
    }

    private Entry Read(ChainLine line, int depth)
    {
        var entry = new Entry(line);
        var held = new List<(ChainLine Line, decimal Size)>();
        foreach (var child in _after[line.Id].Where(l => l.Kind == DocumentKind.Regular && l.Document != _document))
        {
            if (child.TypeId != _targetTypeId)
            {
                if (depth < MaxDepth)
                {
                    // a document of another type holds what stands of it, or what was taken through it before it was taken back
                    var through = EntryOf(child, depth + 1);
                    entry.Taken += through.Taken;
                    if (child.Phase != DocumentPhase.Cancelled)
                    {
                        entry.Drafted += through.Drafted;
                        entry.Targets.AddRange(through.Targets);
                    }
                    else
                    {
                        // a draft made from it can never be issued any more
                        entry.Targets.AddRange(through.Targets.Where(t => !t.IsDraft));
                    }

                    held.Add((child, Math.Max(entry.Size(through.Standing), entry.Size(through.Taken))));
                }
            }
            else if (child.Phase == DocumentPhase.Issued)
            {
                var back = _after[child.Id].Where(l => IsCounter(l) && l.Phase == DocumentPhase.Issued).Sum(l => l.Quantity);
                var quantity = entry.Sign * entry.Size(child.Quantity + back);
                entry.Taken += quantity;
                entry.Targets.Add((child.Document, quantity, false));
            }
            else if (child.Phase == DocumentPhase.Draft)
            {
                var quantity = entry.Sign * entry.Size(child.Quantity);
                entry.Drafted += quantity;
                entry.Targets.Add((child.Document, quantity, true));
            }
        }

        // the most that ever goes out of the line: its quantity, and after each correction what is left or what others held of it by then
        var left = Math.Abs(line.Quantity);
        var limit = left;
        foreach (var counter in _after[line.Id].Where(IsCounter).OrderBy(Moment))
        {
            var back = Math.Min(left, entry.Size(-counter.Quantity));
            left -= back;
            entry.CounterDrafted -= counter.Phase == DocumentPhase.Draft ? entry.Sign * back : 0m;
            limit = Math.Min(limit, Math.Max(left, held.Where(h => IsBefore(h.Line, counter)).Sum(h => h.Size)));
        }

        entry.Countered = entry.Sign * (left - Math.Abs(line.Quantity));
        entry.Standing = entry.Sign * Math.Max(line.Phase == DocumentPhase.Issued ? left : 0m, Math.Min(limit, held.Sum(h => h.Size)));
        entry.Used = entry.Taken + entry.Drafted;
        return entry;
    }

    /// <summary>What a line of a draft has of a line it goes back to, made from it directly or through others.</summary>
    private sealed record DraftPieces(Guid Document, Entry Before, bool Direct, decimal Size);

    private sealed class Entry(ChainLine line)
    {
        public ChainLine Line { get; } = line;

        public int Sign { get; } = Math.Sign(line.Quantity);

        public decimal Taken { get; set; }

        public decimal Drafted { get; set; }

        public decimal Countered { get; set; }

        public decimal CounterDrafted { get; set; }

        /// <summary>What the lines after this one may take in all: what is left after its counter documents, or what others hold of it, when that is more.</summary>
        public decimal Standing { get; set; }

        public decimal Used { get; set; }

        public List<(Guid Document, decimal Quantity, bool IsDraft)> Targets { get; } = [];

        /// <summary>How much <paramref name="quantity"/> is in the direction of the line; nothing when it goes the other way.</summary>
        public decimal Size(decimal quantity) => Math.Max(0m, Sign * quantity);
    }
}
