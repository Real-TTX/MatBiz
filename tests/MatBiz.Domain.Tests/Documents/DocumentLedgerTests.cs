using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>What is open of a line, case by case; <see cref="ChainWalkTests"/> goes through what nobody thought of.</summary>
public sealed class DocumentLedgerTests
{
    private readonly List<ChainLine> _lines = [];

    [Fact]
    public void An_order_written_again_does_not_open_what_is_billed_already()
    {
        // note 10, order 10, bill 10; the order is taken back and written again: its 10 pieces are the ones that are billed
        var note = Line("note", null, 10m);
        var order = Line("order", note, 10m);
        var bill = Line("bill", order, 10m);
        Back(order, 10m);
        var again = Line("order", note, 10m);
        Assert.Equal((0m, 0m), (Open(again), Open(note)));

        // the bill is taken back as well: they can be billed again, once
        Back(bill, 10m);
        Assert.Equal((10m, 10m), (Open(again), Open(note)));
        Line("bill", note, 10m);
        Assert.Equal((0m, 0m), (Open(again), Open(note)));
    }

    [Fact]
    public void A_part_that_is_billed_or_delivered_is_missing_in_the_order_written_again()
    {
        var note = Line("note", null, 10m);
        var order = Line("order", note, 10m);
        Line("bill", order, 4m);
        Back(order, 10m);
        var again = Line("order", note, 10m);
        Assert.Equal(6m, Open(again));

        // 5 of 10 were delivered from the first order, 10 from the second: 10 are billed, not 15
        var other = Line("note", null, 10m);
        var first = Line("order", other, 10m);
        var five = Line("slip", first, 5m);
        Back(first, 10m);
        var second = Line("order", other, 10m);
        var ten = Line("slip", second, 5m);
        Assert.Equal((5m, 5m, 0m), (Open(five), Open(ten), Open(second, "slip")));
        Line("bill", five, 5m);
        Assert.Equal((5m, 5m, 5m), (Open(ten), Open(second), Open(other)));
        Line("bill", second, 5m);
        Assert.Equal((0m, 0m, 0m), (Open(ten), Open(second), Open(other)));
    }

    [Fact]
    public void Two_orders_at_once_share_the_pieces_of_the_note()
    {
        var note = Line("note", null, 10m);
        var one = Line("order", note, 5m);
        var two = Line("order", note, 5m);
        Line("bill", one, 5m);
        Back(one, 5m);
        var three = Line("order", note, 5m);
        Assert.Equal((5m, 5m), (Open(two), Open(three)));
        Line("bill", three, 5m);
        Assert.Equal((0m, 0m, 0m), (Open(two), Open(three), Open(note)));
    }

    [Fact]
    public void What_is_ordered_after_a_correction_is_no_more_than_the_correction_left()
    {
        // note 10, 4 taken back, order 6, bill 6; the order is written again: 6 pieces are left of the note and all are billed
        var note = Line("note", null, 10m);
        Back(note, 4m);
        var order = Line("order", note, 6m);
        Line("bill", order, 6m);
        Back(order, 6m);
        var again = Line("order", note, 6m);
        Assert.Equal((0m, 0m), (Open(again), Open(note)));
    }

    [Fact]
    public void What_was_ordered_before_a_correction_still_stands()
    {
        // 3 of the 5 of the one are billed, both orders stand when the note is taken back: the 5 of the other are billed too
        var note = Line("note", null, 10m);
        var one = Line("order", note, 5m);
        var two = Line("order", note, 5m);
        Line("bill", one, 3m);
        Back(one, 5m);
        Back(note, 10m);
        Assert.Equal((5m, 0m, 0m), (Open(two), Open(one), Open(note)));

        // 4 of 10 ordered, 6 taken back: 4 in all, whichever way they go
        var other = Line("note", null, 10m);
        var order = Line("order", other, 4m);
        Back(other, 6m);
        Assert.Equal((4m, 4m), (Open(order), Open(other)));
        Line("bill", other, 4m);
        Assert.Equal((0m, 0m), (Open(order), Open(other)));
    }

    [Fact]
    public void A_withdrawn_document_leaves_what_others_hold_of_it()
    {
        // 10 ordered, 5 of them delivered, 4 billed from the order; then the order is withdrawn: 1 of the delivered pieces is not billed yet
        var order = Line("order", null, 10m);
        var slip = Line("slip", order, 5m);
        Line("bill", order, 4m);
        Change(order, l => l with { Phase = DocumentPhase.Cancelled });
        Assert.Equal((1m, 0m), (Open(slip), Open(order)));
    }

    [Fact]
    public void A_draft_that_goes_the_wrong_way_opens_nothing()
    {
        // changed by hand: a counter draft of +5 and a draft that turns a deduction around. Nothing is open beyond the line itself
        var note = Line("note", null, 10m);
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = note, Quantity = 5m, Document = Guid.NewGuid(), TypeId = "note", Kind = DocumentKind.Correction });
        Assert.Equal(10m, Open(note));
        Assert.Equal(10m, DocumentLedger.CounterOpen(_lines[0], _lines));

        var deduction = Line("note", null, -1m);
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = deduction, Quantity = 1m, Document = Guid.NewGuid(), TypeId = "bill" });
        Assert.Equal(-1m, Open(deduction));
        var ledger = new DocumentLedger(_lines, "bill");
        ledger.Take(deduction, 1m);
        Assert.Equal(-1m, ledger.Open(deduction));
        ledger.Take(deduction, -1m);
        Assert.Equal((0m, -1m), (ledger.Open(deduction), ledger.Used(deduction)));
    }

    [Fact]
    public void What_only_drafts_take_back_is_told_apart_and_never_more_than_the_issued_ones_leave()
    {
        // 3 of 10 taken back; one draft turned around, two over 5 each: 7 are left for them, not 10 and not 5
        var note = Line("note", null, 10m);
        Back(note, 3m);
        Assert.Equal((-3m, 0m), Countered(note));
        foreach (var quantity in new[] { 5m, -5m, -5m })
        {
            _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = note, Quantity = quantity, Document = Guid.NewGuid(), TypeId = "note", Kind = DocumentKind.Correction });
        }

        Assert.Equal((-10m, -7m), Countered(note));

        var deduction = Line("note", null, -4m);
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = deduction, Quantity = 1m, Document = Guid.NewGuid(), TypeId = "note", Kind = DocumentKind.Correction });
        Assert.Equal((1m, 1m), Countered(deduction));

        (decimal All, decimal Drafts) Countered(Guid line)
        {
            var ledger = new DocumentLedger(_lines, "bill");
            return (ledger.Countered(line), ledger.CounterDrafted(line));
        }
    }

    [Fact]
    public void A_wrong_draft_is_left_out_for_the_discount_whole_and_only_there()
    {
        // an order of 10 and 10; of the first line 2 are billed and 1 is taken back, a draft would take back 5 more: 7 are left for drafts of bills
        var first = Line("order", null, 10m);
        var second = Line("order", null, 10m);
        Line("bill", first, 2m);
        Back(first, 1m);
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = first, Quantity = -5m, Document = Guid.NewGuid(), TypeId = "order", Kind = DocumentKind.Correction });

        // right ones count, reduced or whole, one line of them turned around or not
        Assert.Equal((9m, 3m, 2), Counted((first, 7m), (second, 3m)));
        Assert.Equal((2m, 3m, 2), Counted((first, -5m), (second, 3m)));

        // typed over, also in two lines, or with nothing of the order in it: its other pieces and its money do not count either
        Assert.Equal((2m, 0m, 0), Counted((first, 8m), (second, 3m)));
        Assert.Equal((2m, 0m, 0), Counted((first, 4m), (first, 4m)));
        Assert.Equal((2m, 0m, 0), Counted((first, -5m), (second, -3m)));

        // through a delivery of 4 it is wrong with more than the 4, though 7 are left of the order
        var slip = Line("slip", first, 4m);
        Assert.Equal((6m, 0m, 1), Counted((slip, 4m)));
        Assert.Equal((2m, 0m, 0), Counted((slip, 5m)));

        // what is open counts them as before
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = first, Quantity = 8m, Document = Guid.NewGuid(), TypeId = "bill" });
        var ledger = new DocumentLedger(_lines, "bill");
        Assert.Equal((0m, 10m, 2m), (ledger.Open(first), ledger.Used(first), ledger.ForDiscount(new HashSet<Guid> { first, second }).Used(first)));

        (decimal First, decimal Second, int Lines) Counted(params (Guid Line, decimal Quantity)[] draft)
        {
            var document = Guid.NewGuid();
            var lines = draft.Select(d => new ChainLine { Id = Guid.NewGuid(), Before = d.Line, Quantity = d.Quantity, Document = document, TypeId = "bill" });
            var counted = new DocumentLedger(_lines.Concat(lines), "bill").ForDiscount(new HashSet<Guid> { first, second });
            return (counted.Used(first), counted.Used(second), new[] { first, second }.SelectMany(counted.Targets).Count(t => t.Document == document));
        }
    }

    [Fact]
    public void A_draft_of_what_was_delivered_before_a_correction_is_right()
    {
        // 10 ordered and delivered, then 4 of the order taken back: the delivery stands, and a bill of its 10 pieces counts for the discount of the order
        var order = Line("order", null, 10m);
        var slip = Line("slip", order, 10m);
        Back(order, 4m);
        Draft(slip, 10m);
        Assert.Equal(10m, Counted(order));

        // of an order without a delivery only the 6 are left that the correction left
        var other = Line("order", null, 10m);
        Back(other, 4m);
        Draft(other, 10m);
        Assert.Equal(0m, Counted(other));
    }

    [Fact]
    public void Drafts_with_too_many_pieces_only_together_are_all_left_out()
    {
        // two bills of 5 pieces each, 10 typed into the second: it fits the line of 10, but not beside the first. A third draft has none of them
        var line = Line("order", null, 10m);
        var second = Line("order", null, 10m);
        Draft(line, 5m);
        Draft(second, 5m);
        Assert.Equal((5m, 5m), (Counted(line), Counted(second)));
        Draft(line, 10m);
        Assert.Equal((0m, 5m), (Counted(line), Counted(second)));

        // one that is wrong by itself takes no others with it
        var third = Line("order", null, 10m);
        Draft(third, 5m);
        Draft(third, 100m);
        Assert.Equal(5m, Counted(third));
    }

    [Fact]
    public void Drafts_count_and_the_document_at_hand_does_not()
    {
        var note = Line("note", null, 10m);
        var draft = new ChainLine { Id = Guid.NewGuid(), Before = note, Quantity = 6m, Document = Guid.NewGuid(), TypeId = "bill" };
        _lines.Add(draft);
        var ledger = new DocumentLedger(_lines, "bill");
        Assert.Equal((0m, 6m, 4m), (ledger.Taken(note), ledger.Drafted(note), ledger.Open(note)));
        Assert.Equal(10m, new DocumentLedger(_lines, "bill", draft.Document).Open(note));
        Assert.Equal((false, 0m), (ledger.Knows(Guid.NewGuid()), ledger.Open(Guid.NewGuid())));
    }

    [Fact]
    public void The_direction_of_a_line_stays_when_nothing_is_open()
    {
        var (goods, deduction) = (Line("order", null, 10m), Line("order", null, -1m));
        Line("bill", goods, 10m);
        Line("bill", deduction, -1m);
        var ledger = new DocumentLedger(_lines, "bill");
        Assert.Equal((0m, 0m), (ledger.Open(goods), ledger.Open(deduction)));
        Assert.Equal((1, -1, 0), (ledger.Sign(goods), ledger.Sign(deduction), ledger.Sign(Guid.NewGuid())));
    }

    [Fact]
    public void A_draft_of_a_cancelled_document_takes_nothing_of_what_came_before_it()
    {
        var order = Line("order", null, 10m);
        var wrong = Line("note", order, 10m);
        Draft(wrong, 10m);
        Assert.Equal((0m, 10m), (Open(order), Counted(order)));

        // the note was wrong and comes anew: the draft made from it can never be issued, so all of the new one is open
        Change(wrong, l => l with { Phase = DocumentPhase.Cancelled });
        var right = Line("note", order, 10m);
        var ledger = new DocumentLedger(_lines, "bill");
        Assert.Equal((0m, 10m, 10m), (ledger.Open(wrong), ledger.Open(right), ledger.Open(order)));
        Assert.Equal((0m, 0), (ledger.Drafted(order), ledger.Targets(order).Count));
        Assert.Equal(0m, Counted(order));
        Draft(right, 4m);
        Assert.Equal((6m, 6m, 4m), (Open(right), Open(order), Counted(order)));
    }

    /// <summary>What the bills have of a line, as the discount of its document counts them.</summary>
    private decimal Counted(Guid line) => new DocumentLedger(_lines, "bill").ForDiscount(new HashSet<Guid> { line }).Used(line);

    /// <summary>A draft of a bill with one line.</summary>
    private void Draft(Guid before, decimal quantity) =>
        _lines.Add(new ChainLine { Id = Guid.NewGuid(), Before = before, Quantity = quantity, Document = Guid.NewGuid(), TypeId = "bill" });

    private Guid Line(string type, Guid? before, decimal quantity) => Add(type, before, quantity, DocumentKind.Regular);

    /// <summary>An issued counter document over a part of a line; the document of the line is cancelled when nothing is left.</summary>
    private void Back(Guid line, decimal quantity)
    {
        var original = _lines.Single(l => l.Id == line);
        if (DocumentLedger.CounterOpen(original, _lines) == quantity)
        {
            Change(line, l => l with { Phase = DocumentPhase.Cancelled });
        }

        Add(original.TypeId, line, -quantity, DocumentKind.Correction);
    }

    private Guid Add(string type, Guid? before, decimal quantity, DocumentKind kind)
    {
        var line = new ChainLine
        {
            Id = Guid.NewGuid(),
            Before = before,
            Quantity = quantity,
            Document = Guid.NewGuid(),
            TypeId = type,
            Kind = kind,
            Phase = DocumentPhase.Issued,
            IssuedAt = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc),
            Order = _lines.Count,
        };
        _lines.Add(line);
        return line.Id;
    }

    private void Change(Guid line, Func<ChainLine, ChainLine> change)
    {
        var index = _lines.FindIndex(l => l.Id == line);
        _lines[index] = change(_lines[index]);
    }

    private decimal Open(Guid line, string type = "bill") => new DocumentLedger(_lines, type).Open(line);
}
