using System.Globalization;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>
/// Records a payment (<c>/payments/Payments/New?item=</c> or <c>?contact=</c>) in two steps, for no amount is typed inside a table: first the amount, the day and the
/// invoices it is for (ticked), then what it would settle, the oldest due first, with the cash discount it allows. Only the second button books. Another split:
/// leave the rest unallocated and give it to an invoice on its own page.
/// </summary>
[RequireRight(PaymentsModule.Record)]
public sealed class NewModel(PaymentService payments, OpenItemService items, IContactReader contacts, ILookups lookups, ICompanyClock clock, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>The invoice the person came from.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Item { get; set; }

    /// <summary>The contact who paid.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Contact { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    /// <summary>The ticked invoices.</summary>
    [BindProperty]
    public List<Guid> Items { get; set; } = [];

    /// <summary>The cash discount of the proposal is taken.</summary>
    [BindProperty]
    public bool Discount { get; set; }

    /// <summary>What the person saw and books: <c>item|amount|discount</c> each.</summary>
    [BindProperty]
    public List<string> Split { get; set; } = [];

    /// <summary>The invoices to tick, the oldest due first.</summary>
    public IReadOnlyList<OpenItemDto> Open { get; private set; } = [];

    /// <summary>The invoice the person came from when nothing is open of it any more; null else.</summary>
    public OpenItemDto? Settled { get; private set; }

    /// <summary>What the payment would settle: the second step; null in the first.</summary>
    public PaymentProposalDto? Proposal { get; private set; }

    /// <summary>The name of the contact, for whoever may read it.</summary>
    public string? ContactName { get; private set; }

    /// <summary>The methods of payment.</summary>
    public IReadOnlyList<Choice> Methods { get; private set; } = [];

    /// <summary>Whether the person first says who paid.</summary>
    public bool AsksContact => Item is null && Contact is null;

    /// <summary>Whether the person may choose a contact.</summary>
    public bool MayChooseContact => May(ContactNames.Read) && contacts.Available;

    /// <summary>The currency of the money, as the second step showed it.</summary>
    [BindProperty]
    public string? Currency { get; set; }

    /// <summary>The currency of the invoices there are to pay, else that of the one the person came from; null when there is none.</summary>
    public string? OpenCurrency => Settled?.Currency ?? Open.FirstOrDefault()?.Currency;

    /// <summary>Where the form leads back.</summary>
    public string BackHref => Item is not null && Open.FirstOrDefault(i => i.Id == Item) is { } item ? PaymentView.Item(item.DocumentAppId) : PaymentsModule.OpenItemPages;

    /// <summary>The names of the methods.</summary>
    public string? MethodName => Methods.FirstOrDefault(m => m.Value == Method)?.Label;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (!May(OpenItemService.ReadInvoices, PaymentsModule.Read))
            {
                return Forbidden();
            }

            await LoadAsync(ct);
            if (AsksContact)
            {
                return Page();
            }

            // the invoice the person came from is ticked and its amount stands there, less the cash discount it still allows
            Items = Item is { } item && Open.Any(i => i.Id == item) ? [item] : Item is null && Open.Count == 1 ? [Open[0].Id] : [];
            if (Settled is { } settled)
            {
                AddError(null, Text.T("payments.Error.NothingOpen", settled.DocumentNumber ?? string.Empty));
            }

            if (Items.Count > 0)
            {
                var proposal = await payments.ProposeAsync(new PaymentProposalQuery(Contact, null, Date, Items), ct);
                Amount = DocumentFormat.Amount(proposal.Amount, Language);
            }

            return Page();
        },
        () => Task.FromResult<IActionResult>(Page()));

    /// <summary>The second step: what the payment would settle. Nothing is booked.</summary>
    public Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            await LoadAsync(ct);
            if (Input() is not { } amount)
            {
                return Page();
            }

            // invoices that are ticked say the currency themselves
            Proposal = await payments.ProposeAsync(new PaymentProposalQuery(Contact, amount, Date, Items, Items.Count > 0 ? null : OpenCurrency), ct);
            Currency = Proposal.Currency;
            Discount = Proposal.Items.Any(i => i.Discount > 0m);
            if (Proposal.ContactId is null && Contact is null && Proposal.Rest > 0m)
            {
                Proposal = null;
                AddError(nameof(Amount), Text.T("payments.Error.ContactRequired"));
            }

            return Page();
        },
        () => AgainAsync(ct));

    /// <summary>Back to the first step with what was entered.</summary>
    public async Task<IActionResult> OnPostChangeAsync(CancellationToken ct) => await AgainAsync(ct);

    /// <summary>Books what the person saw.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (Input() is not { } amount)
            {
                return await AgainAsync(ct);
            }

            var payment = await payments.RecordAsync(
                new PaymentInput
                {
                    Id = Key,
                    Date = Date!.Value,
                    Amount = amount,
                    Currency = Currency,
                    Method = Method,
                    Reference = Reference,
                    ContactId = Contact,
                    Allocations = [.. Split.Select(Read).OfType<AllocationInput>().Select(a => Discount ? a : a with { Discount = 0m })],
                },
                ct);
            Flash(Text.T("payments.Flash.Recorded"));
            return Redirect(PaymentView.Payment(payment.Id));
        },
        () => AgainAsync(ct),
        () => PaymentView.Payment(Key));

    /// <summary>An allocation as the form carries it.</summary>
    public static string Write(ProposedAllocationDto allocation)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        return string.Create(CultureInfo.InvariantCulture, $"{allocation.Item.Id:D}|{allocation.Amount}|{allocation.Discount}");
    }

    private static AllocationInput? Read(string text)
    {
        var parts = text.Split('|');
        return parts.Length == 3
            && Guid.TryParse(parts[0], CultureInfo.InvariantCulture, out var item)
            && decimal.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && decimal.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var discount)
            ? new AllocationInput(item, amount, discount)
            : null;
    }

    private decimal? Input()
    {
        if (Date is null)
        {
            AddError(nameof(Date), Text.T("payments.Error.DateMissing"));
        }

        var amount = ReadAmount(Amount, nameof(Amount));
        return Date is null ? null : amount;
    }

    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        Proposal = null;
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        NewKey();
        Date ??= await clock.TodayAsync(ct);
        Methods = [new Choice(string.Empty, Text.T("payments.Method.None")), .. (await lookups.ValuesAsync(PaymentsNames.MethodLookup, ct: ct)).Select(v => new Choice(v.Key, v.Label))];
        if (AsksContact)
        {
            return;
        }

        Open = await items.PayableAsync(Contact, Item, ct: ct);
        if (Item is { } asked && Open.All(i => i.Id != asked))
        {
            // somebody was faster, or the page the person came from is old: the money still belongs to that customer
            Settled = (await items.GetAsync(asked, ct))?.Item;
        }

        Contact ??= Settled?.ContactAppId ?? Open.FirstOrDefault(i => i.Id == Item)?.ContactAppId;
        ContactName = Open.FirstOrDefault()?.ContactName ?? (Contact is { } id && MayChooseContact ? (await contacts.FindAsync(id, ct))?.Name : null);
    }
}
