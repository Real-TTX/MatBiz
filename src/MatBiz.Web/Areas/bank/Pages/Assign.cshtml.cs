using MatBiz.Bank.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>
/// Assigns a movement (<c>/bank/Assign?id=</c>) in two steps: first the invoices, ticked, then how much goes to each, the oldest due first, with the cash discount it allows. A
/// suggestion leads to the second step at once (<c>&amp;item=</c>). Only the last button books, and the same form sent twice books once.
/// </summary>
[RequireRight(BankRights.Match)]
public sealed class AssignModel(MatchingService matching, IBizHost host) : BankPage(host)
{
    /// <summary>The invoices the first step shows; the search finds the others.</summary>
    private const int Shown = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The search of the first step.</summary>
    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Query { get; set; }

    /// <summary>The ticked invoices, in the second step in the order of the amounts.</summary>
    [BindProperty]
    public List<Guid> Items { get; set; } = [];

    /// <summary>What each is.</summary>
    [BindProperty]
    public List<BankItemKind> Kinds { get; set; } = [];

    /// <summary>What goes to each.</summary>
    [BindProperty]
    public List<string?> Amounts { get; set; } = [];

    /// <summary>The cash discount of each.</summary>
    [BindProperty]
    public List<string?> Discounts { get; set; } = [];

    /// <summary>The names of the assignments: the form sent twice books once.</summary>
    [BindProperty]
    public List<Guid> Keys { get; set; } = [];

    /// <summary>What is left stays as a credit of the customer.</summary>
    [BindProperty]
    public bool Credit { get; set; }

    /// <summary>The movement.</summary>
    public BankTransactionDto Movement { get; private set; } = null!;

    /// <summary>The first step: what there is to choose.</summary>
    public IReadOnlyList<BankMatchDto> Matches { get; private set; } = [];

    /// <summary>There is more than the page shows.</summary>
    public bool HasMore { get; private set; }

    /// <summary>The second step; null in the first.</summary>
    public BankProposalDto? Proposal { get; private set; }

    public Task<IActionResult> OnGetAsync([FromQuery] Guid? item, CancellationToken ct) => RunAsync(
        async () =>
        {
            if (item is not { } chosen)
            {
                return await ChooseAsync(ct);
            }

            Items = [chosen];
            return await ProposeAsync(ct);
        },
        () => ChooseAsync(ct));

    /// <summary>The first step again with other invoices; the ticked ones stay.</summary>
    public Task<IActionResult> OnPostSearchAsync(CancellationToken ct) => RunAsync(() => ChooseAsync(ct), () => ChooseAsync(ct));

    /// <summary>The second step: what the movement would settle. Nothing is booked.</summary>
    public Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => RunAsync(() => ProposeAsync(ct), () => ChooseAsync(ct));

    /// <summary>Books what the person saw.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (Read() is not { } parts)
            {
                return await AgainAsync(ct);
            }

            if (Credit && await matching.FindAsync(Id, ct) is { } movement)
            {
                // the credit is what the amounts leave, whatever the page showed before they were changed; a form that came twice says what it said first
                var before = movement.Allocations.FirstOrDefault(a => a.Id == parts[^1].Id);
                parts[^1] = parts[^1] with { Credit = before?.Credit ?? Math.Max(0m, movement.Rest - parts.Sum(p => p.Amount)) };
            }

            var done = await matching.AssignAsync(Id, parts, ct);
            Flash(done.State == BankTransactionState.Matched ? Text.T("bank.Flash.Assigned") : Text.T("bank.Flash.Assigned.Rest", BankView.Money(done.Rest, done.Currency)));
            return Redirect(Has(BankRights.Read) ? BankView.Transaction(Id) : "/");
        },
        () => AgainAsync(ct));

    /// <summary>The parts as typed; null with an error at the field that is no amount.</summary>
    private List<BankAllocationInput>? Read()
    {
        var parts = new List<BankAllocationInput>();
        for (var i = 0; i < Items.Count; i++)
        {
            var typed = Amounts.ElementAtOrDefault(i);
            if (!DocumentFormat.TryRead(typed, Language, out var amount))
            {
                AddError($"Amounts[{i}]", Text.T("bank.Error.InvalidAmount"));
                return null;
            }

            var discount = 0m;
            if (Discounts.ElementAtOrDefault(i) is { } said && !string.IsNullOrWhiteSpace(said) && !DocumentFormat.TryRead(said, Language, out discount))
            {
                AddError($"Discounts[{i}]", Text.T("bank.Error.InvalidAmount"));
                return null;
            }

            if (amount == 0m && discount == 0m)
            {
                // nothing for this one after all
                continue;
            }

            parts.Add(new BankAllocationInput { Id = Keys.ElementAtOrDefault(i) is var key && key != Guid.Empty ? key : null, Kind = Kinds.ElementAtOrDefault(i), ItemId = Items[i], Amount = amount, Discount = discount });
        }

        if (parts.Count == 0)
        {
            AddError("Amounts[0]", Text.T("bank.Error.InvalidAmount"));
            return null;
        }

        return parts;
    }

    private async Task<IActionResult> ChooseAsync(CancellationToken ct)
    {
        Proposal = null;
        if (await matching.FindAsync(Id, ct) is not { } movement)
        {
            return NotFound();
        }

        Movement = movement;
        if (movement.State != BankTransactionState.Open)
        {
            // somebody was faster
            return Leave(BankView.Transaction(Id));
        }

        var all = await matching.CandidatesAsync(Id, all: true, Query, ct);

        // what is ticked stays on the page, whatever the search finds
        var others = all.Where(m => !Items.Contains(m.ItemId)).ToList();
        var ticked = Items.Count == 0 ? [] : (string.IsNullOrWhiteSpace(Query) ? all : await matching.CandidatesAsync(Id, all: true, ct: ct)).Where(m => Items.Contains(m.ItemId)).ToList();
        Matches = [.. ticked, .. others.Take(Shown)];
        HasMore = others.Count > Shown;
        return Page();
    }

    private async Task<IActionResult> ProposeAsync(CancellationToken ct)
    {
        if (await matching.FindAsync(Id, ct) is not { } movement)
        {
            return NotFound();
        }

        Movement = movement;
        if (movement.State != BankTransactionState.Open)
        {
            return Leave(BankView.Transaction(Id));
        }

        Proposal = await matching.ProposeAsync(Id, Items, ct: ct);
        Amounts = [.. Proposal.Items.Select(i => (string?)DocumentFormat.Amount(i.SuggestedAmount, Language))];
        Discounts = [.. Proposal.Items.Select(i => i.SuggestedDiscount == 0m ? null : DocumentFormat.Amount(i.SuggestedDiscount, Language))];
        Keys = [.. Proposal.Items.Select(_ => Guid.CreateVersion7())];
        Items = [.. Proposal.Items.Select(i => i.ItemId)];
        Credit = Proposal.CanCredit;
        ModelState.Clear();
        return Page();
    }

    /// <summary>The second step with what was typed; the first one when an invoice is paid by now.</summary>
    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        var (amounts, discounts, keys, items) = (Amounts, Discounts, Keys, Items);
        if (await matching.FindAsync(Id, ct) is not { } movement)
        {
            return NotFound();
        }

        Movement = movement;
        if (movement.State != BankTransactionState.Open)
        {
            return Leave(BankView.Transaction(Id));
        }

        try
        {
            Proposal = await matching.ProposeAsync(Id, items, ct: ct);
        }
        catch (BizException)
        {
            Items = [];
            return await ChooseAsync(ct);
        }

        // the items may stand in another order now: each keeps what was typed for it
        string? Of(List<string?> of, Guid item) => items.IndexOf(item) is >= 0 and var at ? of.ElementAtOrDefault(at) : null;
        Amounts = [.. Proposal.Items.Select(i => Of(amounts, i.ItemId))];
        Discounts = [.. Proposal.Items.Select(i => Of(discounts, i.ItemId))];
        Keys = [.. Proposal.Items.Select(i => items.IndexOf(i.ItemId) is >= 0 and var at && keys.ElementAtOrDefault(at) is var key && key != Guid.Empty ? key : Guid.CreateVersion7())];
        Items = [.. Proposal.Items.Select(i => i.ItemId)];
        return Page();
    }
}
