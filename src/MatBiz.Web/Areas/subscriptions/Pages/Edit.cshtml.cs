using System.Globalization;
using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>
/// A subscription (<c>/subscriptions/Edit</c>): a new one, one that goes on from an invoice (<c>?from=</c>) or a stored one with its lines, each on its own page
/// (<c>/subscriptions/Line</c>). Every button of the lines saves the head first, so nothing typed is lost.
/// </summary>
[RequireRight(SubscriptionsModule.Write)]
public sealed class EditModel(
    SubscriptionService subscriptions, IDocuments documents, IPaymentTerms terms, IContactReader contacts, ITaxProfiles taxes, InvoicingDefaults defaults, IBizHost host) : SubscriptionPageModel(host)
{
    /// <summary>The revision of one nobody changed since it was made.</summary>
    private const long Untouched = 1;

    /// <summary>The choice "wie beim Kunden".</summary>
    private const string OfCustomer = "";

    /// <summary>The choice of days that are no term of the company (any more): they stay as they are.</summary>
    private const string Own = "own";

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The invoice a new one goes on from.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? From { get; set; }

    [BindProperty]
    public SubscriptionForm Form { get; set; } = new();

    /// <summary>The discount of the whole document, under the names the card of the totals uses.</summary>
    [BindProperty]
    public DiscountForm Input { get; set; } = new();

    /// <summary>The stored one; null for a new one.</summary>
    public SubscriptionDto? Stored { get; private set; }

    /// <summary>The lines and totals of the stored one, as the editor of a document draws them.</summary>
    public DocumentEditorView? Lines { get; private set; }

    /// <summary>The number of the invoice it goes on from.</summary>
    public string? SourceNumber { get; private set; }

    /// <summary>What it takes over from it.</summary>
    public IReadOnlyList<string> SourceLines { get; private set; } = [];

    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    public IReadOnlyList<Choice> Intervals { get; private set; } = [];

    public IReadOnlyList<Choice> Terms { get; private set; } = [];

    /// <summary>The tax cases of an invoice, the one of the customer first.</summary>
    public IReadOnlyList<Choice> TaxCases { get; private set; } = [];

    /// <summary>The tax case an invoice gets now, while it follows the customer.</summary>
    public string? CaseOfCustomer { get; private set; }

    /// <summary>The tax cases that need a reason, for the field that shows with them.</summary>
    public string CasesWithReason { get; private set; } = string.Empty;

    /// <summary>Whether the reason is asked for whatever is chosen: one is stored, or the case of the customer or of a line needs it.</summary>
    public bool NeedsReason { get; private set; }

    /// <summary>The first date per interval of one that goes on from an invoice; empty for every other one.</summary>
    public IReadOnlyDictionary<RecurrenceInterval, DateOnly> FirstDates { get; private set; } = new Dictionary<RecurrenceInterval, DateOnly>();

    public Task<IActionResult> OnGetAsync(Guid? contact, Guid? focus, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await subscriptions.GetAsync(id, ct) is not { } found)
                {
                    return NotFound();
                }

                if (found.Status == SubscriptionStatus.Ended)
                {
                    return Redirect(SubscriptionView.Details(id));
                }

                Fill(InputOf(found), await terms.ListAsync(ct));
            }
            else
            {
                var input = From is { } from
                    ? await subscriptions.PrepareFromInvoiceAsync(from, new FromInvoiceInput(), ct)
                    : new SubscriptionInput { ContactId = contact, PriceMode = defaults.Invoice.PriceMode };
                Fill(await subscriptions.WithDefaultsAsync(input, ct), await terms.ListAsync(ct));
                Form.Key = Guid.CreateVersion7();
                Form.Proposed = From is null ? null : Form.StartDate;
            }

            return await ShowAsync(focus, ct);
        },
        BackTo(From is { } source ? SubscriptionView.Invoice(source) : SubscriptionsModule.Pages));

    /// <summary>"Speichern": a new one without lines goes on with its first one.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => StoreAsync(
        saved =>
        {
            if (saved.Lines.Count == 0)
            {
                return Task.FromResult<IActionResult>(Redirect(LineHref(saved.Id) + "&new=item"));
            }

            Flash(Text.T("subscriptions.Flash.Saved"));
            return Task.FromResult<IActionResult>(Redirect(SubscriptionView.Details(saved.Id)));
        },
        subscriptions.SaveAsync,
        ct);

    /// <summary>"Position hinzufügen", "Text hinzufügen".</summary>
    public Task<IActionResult> OnPostAddLineAsync(string? kind, CancellationToken ct) =>
        StoreAsync(saved => Redirect(LineHref(saved.Id) + "&new=" + (kind == "text" ? "text" : "item")), ct);

    /// <summary>The page of a line.</summary>
    public Task<IActionResult> OnPostOpenLineAsync(Guid line, CancellationToken ct) => StoreAsync(saved => Redirect(LineHref(saved.Id) + "&line=" + line), ct);

    /// <summary>Moves a line to the place <paramref name="to"/> (from 0).</summary>
    public Task<IActionResult> OnPostMoveLineAsync(Guid line, int to, CancellationToken ct) => StoreAsync(
        async saved =>
        {
            await subscriptions.ChangeLineAsync(saved.Id, saved.Revision, new LineChange(LineChangeKind.Move, line, To: to), ct);
            return Redirect(SubscriptionView.Edit(saved.Id) + "&focus=" + line + "#line-" + line);
        },
        subscriptions.SaveForLineAsync,
        ct);

    /// <summary>Deletes one that made no invoice.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is not { } id)
            {
                return NotFound();
            }

            await subscriptions.DeleteAsync(id, Form.Revision, ct);
            Flash(Text.T("subscriptions.Flash.Deleted"));
            return Redirect(SubscriptionsModule.Pages);
        },
        ex => AgainAsync(ex, ct));

    /// <summary>Saves the head on the way to one of the lines.</summary>
    private Task<IActionResult> StoreAsync(Func<SubscriptionDto, IActionResult> then, CancellationToken ct) => StoreAsync(saved => Task.FromResult(then(saved)), subscriptions.SaveForLineAsync, ct);

    private Task<IActionResult> StoreAsync(Func<SubscriptionDto, Task<IActionResult>> then, Func<SubscriptionInput, long?, CancellationToken, Task<SubscriptionDto>> save, CancellationToken ct) => TryAsync(
        async () =>
        {
            SubscriptionInput basis;
            if (Id is { } id)
            {
                if (await subscriptions.GetAsync(id, ct) is not { } found)
                {
                    return NotFound();
                }

                basis = InputOf(found);
            }
            else
            {
                if (Form.Key != Guid.Empty && await subscriptions.GetAsync(Form.Key, ct) is { } made)
                {
                    return await AgainOverAsync(made, then, save, ct);
                }

                basis = From is { } from
                    ? await subscriptions.PrepareFromInvoiceAsync(from, new FromInvoiceInput(), ct)
                    : new SubscriptionInput { PriceMode = defaults.Invoice.PriceMode };
                basis = basis with { Id = Form.Key == Guid.Empty ? null : Form.Key };
            }

            var input = await ReadAsync(basis, ct);
            return ModelState.IsValid ? await then(await save(input, Form.Revision, ct)) : await ShowAsync(null, ct);
        },
        ex => AgainAsync(ex, ct));

    /// <summary>
    /// The form of a new one sent again, with what the first time made: the same once more changes nothing, something else is saved over it as long as nobody changed it
    /// since; else the page of it says that it is there already, and nothing is said to be saved.
    /// </summary>
    private async Task<IActionResult> AgainOverAsync(
        SubscriptionDto made, Func<SubscriptionDto, Task<IActionResult>> then, Func<SubscriptionInput, long?, CancellationToken, Task<SubscriptionDto>> save, CancellationToken ct)
    {
        var stored = InputOf(made);
        var posted = await ReadAsync(stored, ct);
        if (!ModelState.IsValid)
        {
            return await ShowAsync(null, ct);
        }

        // an empty name was filled in when it was made
        posted = string.IsNullOrWhiteSpace(posted.Name) ? posted with { Name = stored.Name } : posted;
        if (posted == stored)
        {
            return await then(made);
        }

        try
        {
            if (made.Revision == Untouched)
            {
                return await then(await save(posted, made.Revision, ct));
            }
        }
        catch (BizConflictException)
        {
            // somebody was faster just now
        }

        FlashError(Text.T("subscriptions.Error.Made"));
        return Redirect(SubscriptionView.Details(made.Id));
    }

    private async Task<IActionResult> AgainAsync(BizException refused, CancellationToken ct)
    {
        if (refused.Code == "subscription_ended" && Id is { } over)
        {
            FlashError(Said(refused));
            return Redirect(SubscriptionView.Details(over));
        }

        AddError(FieldOf(refused.Field), Said(refused));
        return await ShowAsync(null, ct);
    }

    /// <summary>The field of the page a refusal belongs to; null when it has none.</summary>
    private static string? FieldOf(string? field) => field switch
    {
        null => null,
        nameof(SubscriptionInput.PaymentTermDays) => "Form.Term",
        nameof(SubscriptionInput.DiscountPercent) or nameof(SubscriptionInput.DiscountAmount) => "Input.Discount",
        nameof(SubscriptionInput.DiscountLabel) => "Input.DiscountLabel",
        nameof(SubscriptionInput.Lines) => "Input.Lines",
        _ when typeof(SubscriptionForm).GetProperty(field) is not null => "Form." + field,
        _ => null,
    };

    private static string LineHref(Guid id) => SubscriptionsModule.Pages + "/Line?id=" + id.ToString("D");

    // ------------------------------------------------------------------------------------------------------------- the form

    private static SubscriptionInput InputOf(SubscriptionDto s) => new()
    {
        Id = s.Id,
        Revision = s.Revision,
        Name = s.Name,
        ContactId = s.ContactId,
        Interval = s.Interval,
        StartDate = s.StartDate,
        EndDate = s.EndDate,
        AutoIssue = s.AutoIssue,
        AutoSend = s.AutoSend,
        StatePeriod = s.StatePeriod,
        PaymentTermDays = s.PaymentTermDays,
        CashDiscountPercent = s.CashDiscountPercent,
        CashDiscountDays = s.CashDiscountDays,
        Title = s.Title,
        IntroText = s.IntroText,
        ClosingText = s.ClosingText,
        ContractNumber = s.ContractNumber,
        MinimumTermMonths = s.MinimumTermMonths,
        RenewalMonths = s.RenewalMonths,
        NoticeDays = s.NoticeDays,
        SourceDocumentId = s.SourceDocumentId,
        Currency = s.Currency,
        PriceMode = s.PriceMode,
        TaxCase = s.TaxCase,
        ExemptionReason = s.ExemptionReason,
        DiscountPercent = s.DiscountPercent,
        DiscountAmount = s.DiscountAmount,
        DiscountLabel = s.DiscountLabel,
        Lines =
        [
            .. s.Lines.Select(l => new DocumentLineInput
            {
                Id = l.Id,
                Kind = l.Kind,
                ItemId = l.ItemId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Description = l.Description,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                DiscountPercent = l.DiscountPercent,
                TaxCase = l.TaxCase,
                RateClass = l.RateClass,
            }),
        ],
    };

    /// <summary>The posted form over <paramref name="basis"/>. The first date after an invoice that nobody touched follows the interval that was chosen.</summary>
    private async Task<SubscriptionInput> ReadAsync(SubscriptionInput basis, CancellationToken ct)
    {
        var input = Read(basis, await terms.ListAsync(ct));
        if (Id is null && From is { } from && !string.IsNullOrEmpty(Form.Proposed) && Form.StartDate == Form.Proposed && await documents.GetAsync(from, ct) is { } invoice)
        {
            input = input with { StartDate = SubscriptionService.FirstDateAfter(invoice, input.Interval) };
            Form.StartDate = Form.Proposed = DocumentFormat.Iso(input.StartDate);
        }

        return input;
    }

    private void Fill(SubscriptionInput input, IReadOnlyList<PaymentTermDto> known)
    {
        Form = new SubscriptionForm
        {
            Revision = input.Revision,
            Name = input.Name,
            ContactId = input.ContactId?.ToString("D"),
            Interval = input.Interval.ToString(),
            StartDate = DocumentFormat.Iso(input.StartDate),
            EndDate = DocumentFormat.Iso(input.EndDate),
            Title = input.Title,
            StatePeriod = input.StatePeriod,
            Term = TermOf(input, known),
            IntroText = input.IntroText,
            ClosingText = input.ClosingText,
            TaxCase = input.TaxCase,
            ExemptionReason = input.ExemptionReason,
            AutoIssue = input.AutoIssue ?? false,
            AutoSend = input.AutoSend ?? false,
            ContractNumber = input.ContractNumber,
            MinimumTermMonths = input.MinimumTermMonths,
            RenewalMonths = input.RenewalMonths,
            NoticeDays = input.NoticeDays,
        };
        Input = new DiscountForm
        {
            DiscountKind = input.DiscountAmount is null ? "percent" : "amount",
            Discount = input.DiscountAmount is { } amount ? DocumentFormat.Amount(amount, Language) : DocumentFormat.Percent(input.DiscountPercent, Language, blankZero: true),
            DiscountLabel = input.DiscountLabel,
        };
    }

    /// <summary>The form over <paramref name="basis"/>: what the page does not have stays.</summary>
    private SubscriptionInput Read(SubscriptionInput basis, IReadOnlyList<PaymentTermDto> known)
    {
        var input = basis with
        {
            Name = Form.Name,
            ContactId = Guid.TryParse(Form.ContactId, out var contact) ? contact : null,
            Interval = Enum.TryParse<RecurrenceInterval>(Form.Interval, out var interval) ? interval : RecurrenceInterval.Monthly,
            StartDate = Date(Form.StartDate, "Form.StartDate"),
            EndDate = Date(Form.EndDate, "Form.EndDate"),
            Title = Form.Title,
            StatePeriod = Form.StatePeriod,
            IntroText = Form.IntroText,
            ClosingText = Form.ClosingText,
            TaxCase = string.IsNullOrEmpty(Form.TaxCase) ? null : Form.TaxCase,
            ExemptionReason = Form.ExemptionReason,
            AutoIssue = Form.AutoIssue,
            AutoSend = Form.AutoSend,
            ContractNumber = Form.ContractNumber,
            MinimumTermMonths = Form.MinimumTermMonths ?? 0,
            RenewalMonths = Form.RenewalMonths ?? 0,
            NoticeDays = Form.NoticeDays ?? 0,
        };
        if (string.IsNullOrEmpty(Form.StartDate))
        {
            AddError("Form.StartDate", Text.T("subscriptions.Error.StartRequired"));
        }

        if (Form.Term == OfCustomer || Form.Term is null)
        {
            input = input with { PaymentTermDays = null, CashDiscountPercent = 0m, CashDiscountDays = 0 };
        }
        else if (Guid.TryParse(Form.Term, out var term) && known.FirstOrDefault(t => t.Id == term) is { } chosen)
        {
            input = input with { PaymentTermDays = chosen.NetDays, CashDiscountPercent = chosen.CashDiscountPercent, CashDiscountDays = chosen.CashDiscountDays };
        }

        // the card of the totals is there with the lines only
        if (Input.DiscountKind is null)
        {
            return input;
        }

        decimal? value = null;
        if (!string.IsNullOrWhiteSpace(Input.Discount))
        {
            if (DocumentFormat.TryRead(Input.Discount, Language, out var number))
            {
                value = number;
            }
            else
            {
                AddError("Input.Discount", Text.T("subscriptions.Error.Number"));
            }
        }

        var percent = Input.DiscountKind != "amount";
        return input with { DiscountPercent = percent ? value : null, DiscountAmount = percent ? null : value, DiscountLabel = Input.DiscountLabel };
    }

    private DateOnly? Date(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        AddError(field, Text.T("subscriptions.Error.Date"));
        return null;
    }

    private static string TermOf(SubscriptionInput input, IReadOnlyList<PaymentTermDto> known) => input.PaymentTermDays is not { } days
        ? OfCustomer
        : known.FirstOrDefault(t => (t.NetDays, t.CashDiscountPercent, t.CashDiscountDays) == (days, input.CashDiscountPercent, input.CashDiscountDays))?.Id.ToString("D") ?? Own;

    // ------------------------------------------------------------------------------------------------------------- what the page draws

    private async Task<IActionResult> ShowAsync(Guid? focus, CancellationToken ct)
    {
        Stored = Id is { } id ? await subscriptions.GetAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        var known = await terms.ListAsync(ct);
        Terms =
        [
            new Choice(OfCustomer, Text.T("subscriptions.Term.Customer")),
            .. known.Select(t => new Choice(t.Id.ToString("D"), t.Name)),
            .. Form.Term == Own ? [new Choice(Own, Text.T("subscriptions.Term.Own"))] : Array.Empty<Choice>(),
        ];
        Intervals = [.. Enum.GetValues<RecurrenceInterval>().Select(i => new Choice(i.ToString(), SubscriptionView.Interval(i)))];
        if (Guid.TryParse(Form.ContactId, out var chosen))
        {
            var customer = await contacts.FindAsync(chosen, ct);
            Contacts = [new Choice(chosen.ToString("D"), (Has("contacts.read") ? customer?.Name : null) ?? Text.T("doc.List.UnknownContact"))];
            if (customer?.Status == ContactStatus.Locked)
            {
                AddOnce("Form.ContactId", Text.T("subscriptions.Error.ContactLocked"));
            }
        }

        var profile = await taxes.ForCompanyAsync(ct);
        var cases = profile.Cases.Where(c => c.Direction == TaxDirection.Output && !c.Requires.HasFlag(TaxRequirement.LineOnly)).OrderBy(c => c.Sort).ToList();
        TaxCases = [new Choice(OfCustomer, Text.T("subscriptions.Term.Customer")), .. cases.Select(c => new Choice(c.Key, TaxTexts.Get(TaxTexts.CaseName(c.Key), Language)))];
        CasesWithReason = string.Join(",", cases.Where(c => c.Requires.HasFlag(TaxRequirement.ExemptionReason)).Select(c => c.Key));
        NeedsReason = !string.IsNullOrEmpty(Form.ExemptionReason) || ModelState["Form.ExemptionReason"] is { Errors.Count: > 0 };

        if (Stored is null && From is { } from && await documents.GetAsync(from, ct) is { } invoice)
        {
            SourceNumber = invoice.Number;
            FirstDates = Enum.GetValues<RecurrenceInterval>().ToDictionary(i => i, i => SubscriptionService.FirstDateAfter(invoice, i));
            SourceLines =
            [
                .. invoice.Lines.Select(l => l.Kind == DocumentLineKind.Text
                    ? l.Name
                    : DocumentFormat.QuantityUnit(l.Quantity, l.Unit, Language) + " " + l.Name + " \u00b7 " + SubscriptionView.Money(l.Amount, invoice.Currency)),
            ];
        }

        if (Stored is not null && await TemplateAsync(Stored.Id, ct) is { } template
            && (await documents.TypesAsync(ct)).FirstOrDefault(t => t.Id == InvoicingDocuments.Invoice) is { } type)
        {
            // what is wrong with the tax stands at its field; what is wrong with a line stands there too
            CaseOfCustomer = Stored.TaxCase is null && template.TaxCase is { } own ? Text.T("subscriptions.Field.TaxCase.Hint", TaxTexts.Get(TaxTexts.CaseName(own), Language)) : null;

            // the template is the stored one: it says nothing about a customer or a tax case that was just chosen
            var sameCase = SameContact && (Form.TaxCase ?? string.Empty) == (Stored.TaxCase ?? string.Empty);
            foreach (var problem in template.Problems.Where(p => p.Code.StartsWith("tax_", StringComparison.Ordinal)))
            {
                if (problem.Code == TaxProblems.ExemptionReasonMissing)
                {
                    NeedsReason = true;
                    if (sameCase && string.IsNullOrWhiteSpace(Form.ExemptionReason))
                    {
                        AddOnce("Form.ExemptionReason", problem.Text);
                    }
                }
                else if (sameCase && problem is { LineId: null, Blocking: true })
                {
                    AddOnce("Form.TaxCase", problem.Text);
                }
            }

            Lines = new DocumentEditorView
            {
                UnitPriceLabel = SubscriptionView.UnitPrice(template.PriceMode),
                Type = type,
                Form = new DocumentForm { DiscountKind = Input.DiscountKind ?? "percent", Discount = Input.Discount, DiscountLabel = Input.DiscountLabel },
                Stored = template,
                Calculated = template,
                Totals = DocumentTotalsView.Of(template, Language),
                Language = Language,
                Href = Request.Path.Value ?? string.Empty,
                ListHref = SubscriptionsModule.Pages,
                LinePage = SubscriptionsModule.Pages + "/Line",
                LineProblems = template.Problems.Where(p => p.LineId is not null).GroupBy(p => p.LineId!.Value)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(p => p.Text).Distinct(StringComparer.Ordinal)]),
                FocusLine = focus,
            };
        }

        return Page();
    }

    /// <summary>The template worked out; without a customer that is there any more only the head is drawn, so that somebody can choose another one.</summary>
    private async Task<DocumentDto?> TemplateAsync(Guid id, CancellationToken ct)
    {
        try
        {
            return await subscriptions.TemplateAsync(id, ct);
        }
        catch (BizException ex) when (ex is { Code: "not_found", Field: nameof(SubscriptionInput.ContactId) })
        {
            if (SameContact)
            {
                AddOnce("Form.ContactId", Said(ex));
            }

            return null;
        }
    }

    /// <summary>Whether the customer in the form is the stored one.</summary>
    private bool SameContact => Guid.TryParse(Form.ContactId, out var contact) && contact == Stored?.ContactId;

    /// <summary>A message at a field that has none yet: what a save refused comes first.</summary>
    private void AddOnce(string field, string message)
    {
        if (ModelState[field] is not { Errors.Count: > 0 })
        {
            AddError(field, message);
        }
    }
}

/// <summary>The head of a subscription as the page sends it.</summary>
public sealed class SubscriptionForm
{
    /// <summary>The id a new one gets: sent twice, it is made once.</summary>
    public Guid Key { get; set; }

    /// <summary>The revision the page was drawn from.</summary>
    public long? Revision { get; set; }

    public string? Name { get; set; }

    public string? ContactId { get; set; }

    public string? Interval { get; set; }

    public string? StartDate { get; set; }

    /// <summary>The first date the page proposed after an invoice: while it stands in the form it follows the interval.</summary>
    public string? Proposed { get; set; }

    public string? EndDate { get; set; }

    public string? Title { get; set; }

    public bool StatePeriod { get; set; }

    /// <summary>A term of the company, empty for that of the customer, <c>own</c> for days of its own.</summary>
    public string? Term { get; set; }

    public string? IntroText { get; set; }

    public string? ClosingText { get; set; }

    /// <summary>The tax case of the invoices; empty for the one of the customer.</summary>
    public string? TaxCase { get; set; }

    public string? ExemptionReason { get; set; }

    public bool AutoIssue { get; set; }

    public bool AutoSend { get; set; }

    public string? ContractNumber { get; set; }

    public int? MinimumTermMonths { get; set; }

    public int? RenewalMonths { get; set; }

    public int? NoticeDays { get; set; }
}

/// <summary>The discount of the whole document.</summary>
public sealed class DiscountForm
{
    /// <summary><c>percent</c> or <c>amount</c>; null when the page had no totals.</summary>
    public string? DiscountKind { get; set; }

    public string? Discount { get; set; }

    public string? DiscountLabel { get; set; }
}
