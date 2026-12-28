namespace MatBiz.Domain.Tax;

/// <summary>What a line of a document sells, for the proposal of its tax case.</summary>
/// <param name="Kind">Goods or a service, as its item says; null when nobody knows (a line without an item, or whose item is gone).</param>
/// <param name="OwnCase">The tax case of the line itself; null when it follows the document.</param>
public sealed record SupplyLine(SupplyKind? Kind, string? OwnCase);

/// <summary>
/// The two tax cases <see cref="TaxEngine.Suggest"/> has for one partner: for goods and for services. The proposal follows what the document sells:
/// services alone make the case of the document the one for services, everything else (nothing known yet, goods, both) the one for goods, and a line
/// that sells the other kind has its own case. Whatever fits no proposal was chosen by a person or a module and is left alone. Nothing is remembered
/// for this: it is read off the lines.
/// </summary>
/// <param name="Goods">The case for goods.</param>
/// <param name="Service">The case for services; the same as <paramref name="Goods"/> where the difference changes nothing (a customer at home).</param>
public sealed record SupplyCases(string Goods, string Service)
{
    /// <summary>The cases for the partner of <paramref name="situation"/>; what it says about the supply does not count.</summary>
    public static SupplyCases Of(TaxProfile profile, TaxSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);
        return new(
            TaxEngine.Suggest(profile, situation with { Supply = SupplyKind.Goods }),
            TaxEngine.Suggest(profile, situation with { Supply = SupplyKind.Service }));
    }

    /// <summary>Whether goods and services are taxed differently for this partner.</summary>
    public bool Differ => Goods != Service;

    /// <summary>The case for <paramref name="kind"/>.</summary>
    public string For(SupplyKind kind) => kind == SupplyKind.Service ? Service : Goods;

    /// <summary>The case proposed for a document with <paramref name="lines"/>: for services when everything known of it is a service.</summary>
    public string ForDocument(IReadOnlyCollection<SupplyLine> lines)
    {
        var known = lines.Where(IsKnown).ToList();
        return known.Count > 0 && known.All(l => l.Kind == SupplyKind.Service) ? Service : Goods;
    }

    /// <summary>
    /// The own case of a new line of <paramref name="kind"/> in a document of <paramref name="head"/> with <paramref name="lines"/>; null when it
    /// follows the document: the case fits, or a person chose the one of the document.
    /// </summary>
    public string? ForLine(string? head, SupplyKind? kind, IReadOnlyCollection<SupplyLine> lines) =>
        Differ && kind is { } sold && IsProposed(head, lines) && For(sold) != head ? For(sold) : null;

    /// <summary>
    /// <paramref name="head"/> and <paramref name="lines"/> written the short way: when every known line has the other case for what it sells, that is
    /// the case of the document, and the lines follow it. No line changes its tax by this; so a line of unknown kind that follows the document keeps
    /// everything as it is.
    /// </summary>
    public (string? Head, IReadOnlyList<SupplyLine> Lines) Settle(string? head, IReadOnlyList<SupplyLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (!Differ || !Has(head) || lines.Any(l => l.OwnCase is null))
        {
            return (head, lines);
        }

        var other = head == Goods ? Service : Goods;
        var known = lines.Where(IsKnown).ToList();
        return known.Count > 0 && known.All(l => l.OwnCase == other && For(l.Kind!.Value) == other)
            ? (other, [.. lines.Select(l => IsKnown(l) ? l with { OwnCase = null } : l)])
            : (head, lines);
    }

    /// <summary>
    /// <paramref name="lines"/> of a document that had the partner of these cases until now, without the own cases proposed for it; one that is no
    /// proposal stays.
    /// </summary>
    public IReadOnlyList<SupplyLine> Cleared(IReadOnlyList<SupplyLine> lines) =>
        Differ ? [.. lines.Select(l => l.Kind is { } kind && l.OwnCase == For(kind) ? l with { OwnCase = null } : l)] : lines;

    /// <summary>
    /// <paramref name="lines"/> with an own case for each that sells the other kind than <paramref name="head"/> is for; as they are when
    /// <paramref name="head"/> is not what is proposed for them.
    /// </summary>
    public IReadOnlyList<SupplyLine> Spread(string? head, IReadOnlyList<SupplyLine> lines) =>
        Differ && head == ForDocument(lines) ? [.. lines.Select(l => l is { Kind: { } kind, OwnCase: null } && For(kind) != head ? l with { OwnCase = For(kind) } : l)] : lines;

    /// <summary>
    /// The own case of <paramref name="line"/> for another partner (<paramref name="now"/>), line by line, where the case of the document is not worked out
    /// from its lines (a subscription). A line that had what is proposed for its kind under these cases, as its own or as the one of the document, gets
    /// what is proposed now; null when that is the case of the document. Every other case stays.
    /// </summary>
    /// <param name="now">The cases of the partner from now on.</param>
    /// <param name="line">The line.</param>
    /// <param name="before">The case the document had; null when a person chose it: the lines that follow it go on doing so.</param>
    /// <param name="after">The case the document has now.</param>
    public string? Moved(SupplyCases now, SupplyLine line, string? before, string? after)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind is not { } kind || !(line.OwnCase is { } own ? Differ && own == For(kind) : before == For(kind)))
        {
            return line.OwnCase;
        }

        return now.For(kind) == after ? null : now.For(kind);
    }

    /// <summary>
    /// Whether nobody can tell from <paramref name="lines"/> that <paramref name="head"/> is right: the case for goods for lines none of which is known
    /// to be goods, or the case for services when all that is known are goods.
    /// </summary>
    public bool IsUnclear(string? head, IReadOnlyCollection<SupplyLine> lines)
    {
        if (!Differ || !Has(head))
        {
            return false;
        }

        var follow = lines.Where(l => l.OwnCase is null).ToList();
        return head == Goods
            ? follow.Count > 0 && follow.All(l => l.Kind != SupplyKind.Goods)
            : follow.Any(l => l.Kind == SupplyKind.Goods) && lines.Where(IsKnown).All(l => l.Kind == SupplyKind.Goods);
    }

    /// <summary>Whether <paramref name="head"/> can be the proposal: no known line follows it against its kind, and without a known line it is the one for goods.</summary>
    private bool IsProposed(string? head, IReadOnlyCollection<SupplyLine> lines)
    {
        var known = lines.Where(IsKnown).ToList();
        return Has(head) && (known.Count == 0 ? head == Goods : known.All(l => l.OwnCase is not null || For(l.Kind!.Value) == head));
    }

    private bool Has(string? key) => key == Goods || key == Service;

    /// <summary>A line whose kind is known and whose case is one of these two; one with another case (exempt, margin scheme) says nothing about them.</summary>
    private bool IsKnown(SupplyLine line) => line.Kind is not null && (line.OwnCase is null || Has(line.OwnCase));
}
