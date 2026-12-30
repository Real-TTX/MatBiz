using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Web.Assistant;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Documents;

/// <summary>
/// The page of a document of a type (V-05, mockup 04, the owner's decision of 22.12.2026): the head as a form (contact card, person, addresses,
/// dates, tax case, payment term, texts, discount, the fields of the type), below it the lines as a table to read (each opens its own page,
/// <see cref="DocumentLinePage"/>), "Position hinzufügen" and "Text hinzufügen", the totals per rate, the side with next step, margin and preview.
/// A new document is stored with its head first; a button that leads from the head to a line, or moves a line, saves the head before. Every post
/// first takes what the form names but has not taken yet (another contact), lets the prices of the lines follow contact, date and price mode, and
/// draws a refusal of the core at its field. Everything works without the script; <c>documents.js</c> only spares the round trips
/// (<c>?handler=Calculate</c>). A module's page inherits it and names <see cref="DocumentPageModel.TypeId"/> and <see cref="Defaults"/>. Amounts
/// always come from <c>IDocuments.CalculateAsync</c>.
/// </summary>
/// <param name="services">The services of the scope of the request.</param>
public abstract class DocumentEditPage(IServiceProvider services) : DocumentPageModel(services)
{
    /// <summary>The rows of a page of the pickers.</summary>
    public const int PickPageSize = 20;

    /// <summary>The choice of a person or an address that leaves the document's as it is (it matches none of the contact's).</summary>
    public const string KeptChoice = "kept";

    /// <summary>The choice of the shipping address "as the billing address" (an empty value would not be told from a select that is not there).</summary>
    public const string SameChoice = "same";

    /// <summary>The choice of the main person of the contact.</summary>
    public const string MainChoice = "main";

    /// <summary>What a new document starts with (price mode, validity, texts); net and nothing else unless the module says otherwise.</summary>
    protected virtual DocumentDefaults Defaults => DocumentDefaults.None;

    /// <summary><see cref="Defaults"/>, for a type whose start has to be asked for (W-04: an invoice came in today).</summary>
    protected virtual Task<DocumentDefaults> DefaultsAsync(CancellationToken ct) => Task.FromResult(Defaults);

    /// <summary>A note of the module under a line of the table (W-02: less in stock than the line takes), by the line; it stops nothing.</summary>
    protected virtual Task<IReadOnlyDictionary<Guid, string>> LineNotesAsync(DocumentDto document, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());

    /// <summary>The document; empty for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The form of the head.</summary>
    [BindProperty]
    public DocumentForm Input { get; set; } = new();

    /// <summary>What the partials draw.</summary>
    public DocumentEditorView View { get; private set; } = null!;

    /// <summary>A note above the form (prices that followed a change of the head, lines that kept their price).</summary>
    public string? Notice { get; private set; }

    private IDocumentEditor Editor => Service<IDocumentEditor>();

    private IPaymentTerms Terms => Service<IPaymentTerms>();

    private IContactReader Contacts => Service<IContactReader>();

    private IItemReader Items => Service<IItemReader>();

    /// <summary>A new document (from <paramref name="contact"/> or as a copy of <paramref name="copyOf"/>), or the draft <see cref="Id"/>; <paramref name="focus"/> the line moved last.</summary>
    public async Task<IActionResult> OnGetAsync(Guid? contact, Guid? copyOf, bool? preview, Guid? focus, CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { } type)
        {
            return RefuseType();
        }

        if (!type.CanWrite)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (Id is null && type.OnlyFromSource)
        {
            FlashError(T("doc.Error.SourceRequired"));
            return Redirect(ListHref(type));
        }

        try
        {
            DocumentInput input;
            DocumentDto? stored = null;
            if (Id is { } id)
            {
                stored = await Documents.GetAsync(id, ct);
                if (stored is null || stored.TypeId != TypeId)
                {
                    return NotFound();
                }

                if (stored.Phase != DocumentPhase.Draft)
                {
                    return Redirect(ListHref(type) + "/Details?id=" + id);
                }

                input = DocumentInputs.From(stored);
            }
            else
            {
                input = await Editor.PrepareAsync(TypeId, new PrepareInput(contact, null, copyOf), await DefaultsAsync(ct), ct);
            }

            Input = DocumentFormBinder.FromInput(input, await Terms.ListAsync(ct), Language);
            Input.CopyOf = stored is null ? copyOf?.ToString("D") : null;

            // a new document gets its key now: posted twice, the second post opens the first draft; the lines of a copy keep their ids by it
            Input.Id ??= Guid.CreateVersion7().ToString("D");
            await ShowAsync(type, input, stored, showProblems: stored is not null, ct);
            View.ShowPreview = preview == true && stored is not null && OptionalService<Kernel.Documents.Output.IDocumentOutput>() is not null;
            View.FocusLine = focus;
            return Page();
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
    }

    /// <summary>Saves the head (a new document as a draft) and opens it again; an old revision saves nothing and shows the stored state.</summary>
    public Task<IActionResult> OnPostSaveAsync(CancellationToken ct) => SaveAsync(then: null, ct);

    /// <summary>"Speichern und prüfen" of a paper of a partner (W-04): saves the head like <see cref="OnPostSaveAsync"/> and opens the view with what was found.</summary>
    public Task<IActionResult> OnPostReviewAsync(CancellationToken ct) => SaveAsync(then: "view", ct);

    /// <summary>"Vorschau": saves the head like <see cref="OnPostSaveAsync"/> and opens the draft again with its pages (V-07, <c>IDocumentOutput</c>).</summary>
    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => SaveAsync(then: "preview", ct);

    /// <summary>"Position hinzufügen" (<paramref name="kind"/> <c>item</c>) and "Text hinzufügen" (<c>text</c>): saves the head, then opens the page of a new line.</summary>
    public Task<IActionResult> OnPostAddLineAsync(string? kind, CancellationToken ct) => SaveAsync(then: kind == "text" ? "text" : "item", ct);

    /// <summary>The title of a line: saves the head first (nothing typed there is lost), then opens the page of the line.</summary>
    public Task<IActionResult> OnPostOpenLineAsync(Guid line, CancellationToken ct) => SaveAsync(then: "line:" + line, ct);

    /// <summary>Moves the line <paramref name="line"/> to the place <paramref name="to"/> (from 0); the head is saved before. The focus stays on the line.</summary>
    public Task<IActionResult> OnPostMoveLineAsync(Guid line, int to, CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (binding.Errors.Count > 0)
        {
            return await RedrawAsync(type, binding, ct, keepForm: true);
        }

        var (saved, _) = await StoreAsync(type, binding, ct);
        if (saved is null)
        {
            return Page();
        }

        try
        {
            await Editor.ChangeLineAsync(saved.Id, saved.Revision, new LineChange(LineChangeKind.Move, line, To: to), ct);
        }
        catch (BizConflictException)
        {
            FlashError(T("doc.Error.Conflict"));
        }

        return Redirect(Request.Path + "?id=" + saved.Id + "&focus=" + line + "#line-" + line);
    }, ct);

    /// <summary>
    /// An action of the side (<c>issue</c> …): saves what the form shows first (the same checks, the revision of the form), then takes the action on
    /// exactly that; a conflict, a problem or a refusal brings the form back with it, nothing is issued.
    /// </summary>
    public Task<IActionResult> OnPostActionAsync(string? action, string? reason, CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        if (binding.Errors.Count > 0)
        {
            return await RedrawAsync(type, binding, ct, keepForm: true);
        }

        var (saved, follow) = await StoreAsync(type, binding, ct);
        if (saved is null)
        {
            return Page();
        }

        // what was saved is what the page showed, or nothing is issued: other prices, a due date that went, prices without a price of the item
        var shown = decimal.TryParse(Input.ShownGross, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var gross) ? gross : (decimal?)null;
        if ((shown is { } before && before != saved.Totals.Gross) || binding.DueDropped || follow.Missing > 0)
        {
            Notice = string.Join(" ", new[] { PricesText(follow.Changed), MissingText(follow.Missing), binding.DueDropped ? T("doc.Editor.DueDropped") : null, T("doc.Editor.NotIssued") }.OfType<string>());
            return await RedrawSavedAsync(type, saved, [], ct);
        }

        try
        {
            var done = await Documents.TransitionAsync(id, action ?? string.Empty, saved.Revision, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), ct);
            Flash(T("doc.View.ActionDone", done.StateLabel ?? done.State));
            return Redirect(ListHref(type) + "/Details?id=" + id);
        }
        catch (DocumentProblemsException ex)
        {
            // saved, but not issued: the form shows the saved state and the problems at their fields
            return await RedrawSavedAsync(type, saved, ex.Problems, ct);
        }
        catch (Kernel.Documents.Output.EInvoiceIncompleteException ex)
        {
            return await RedrawFindingsAsync(type, saved, ex.Findings, ct);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            ClearPosted();
            AddError(ex.Field is "reason" or "Reason" ? "reason" : null, T(ex.TextKey, [.. ex.Args]));
            return await RedrawSavedAsync(type, saved, [], ct);
        }
    }, ct);

    /// <summary>Deletes the draft.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        await Documents.DeleteDraftAsync(id, Input.Revision, ct);
        Flash(T("doc.Editor.Deleted", type.Name));
        return Redirect(ListHref(type));
    }, ct);

    /// <summary>
    /// Takes the contact of the picker (an id; without the script a number or a name is looked for) with its snapshot, terms and tax case (done
    /// before every handler, see <see cref="RunAsync"/>), and the person and the addresses chosen: for the same contact only what was chosen changes.
    /// <paramref name="again"/> (the contact chosen again, or its button without the script): person, e-mail and e-mail for invoices of the contact anew, a person
    /// kept as the document has it stays.
    /// </summary>
    public Task<IActionResult> OnPostContactAsync(bool again, CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (binding.Errors.Count > 0 || binding.Input.ContactId is not { } contact || !Contacts.Available)
        {
            return await RedrawAsync(type, binding, ct, keepForm: binding.Errors.Count > 0);
        }

        // only what was chosen changes: a select acts when its value differs from the one it was drawn with (or "again": the contact anew)
        var input = binding.Input;
        var chosenPerson = Input.PersonId;
        var personChanged = chosenPerson is { Length: > 0 } && chosenPerson != KeptChoice && chosenPerson != Input.PersonChoiceShown;
        if (again || personChanged)
        {
            var applied = await Editor.ApplyContactAsync(TypeId, input, contact, Guid.TryParse(chosenPerson, out var person) ? person : null, ct);
            if (applied.Contact is { } party)
            {
                if (chosenPerson == KeptChoice)
                {
                    // the person of the document stays: only the e-mail for invoices comes anew
                    applied = applied with
                    {
                        Contact = party with { ContactPerson = input.Contact?.ContactPerson, Email = input.Contact?.Email },
                        BillingAddress = input.BillingAddress,
                        ShippingAddress = input.ShippingAddress,
                    };
                }
                else if (!again)
                {
                    // another person: a typed e-mail for invoices stays; one that was only the e-mail before becomes the contact's own e-mail for
                    // invoices, else the new person's
                    var typed = input.Contact?.InvoiceEmail;
                    applied = applied with { Contact = party with { InvoiceEmail = typed is null || typed == input.Contact?.Email ? party.InvoiceEmail ?? party.Email : typed } };
                }
            }

            input = applied;
        }

        input = await ChosenAddressesAsync(input, contact, ct);
        return await RedrawAsync(type, binding with { Input = input }, ct);
    }, ct);

    /// <summary>The other price mode: lines whose price is the item's get it in the new mode, the others keep theirs (named above the form). Saved with the head.</summary>
    public Task<IActionResult> OnPostPriceModeAsync(string? to, CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (binding.Errors.Count > 0)
        {
            return await RedrawAsync(type, binding, ct, keepForm: true);
        }

        var mode = Enum.TryParse<PriceMode>(to, true, out var parsed) ? parsed : PriceMode.Net;
        var follow = await FollowAsync(binding.Input, ct);
        var result = await Editor.SwitchPriceModeAsync(TypeId, follow.Input, mode, ct);
        if (result.Kept.Count > 0 && binding.Input.PriceMode != mode)
        {
            Notice = result.Kept.Count == 1 ? T("doc.Editor.PriceModeKept.One") : T("doc.Editor.PriceModeKept", result.Kept.Count);
        }

        return await RedrawAsync(type, binding with { Input = result.Input }, ct, follow: false);
    }, ct);

    /// <summary>"Text vorschlagen" at the texts of the document (C-06): the kind, the subject and the lines without prices are asked about; nothing is saved.</summary>
    public Task<IActionResult> OnPostSuggestAsync([FromQuery] string? field, [FromQuery] string? act, [FromQuery] Guid? proposal, CancellationToken ct) => RunAsync((type, binding) =>
    {
        var closing = field == "Input." + nameof(DocumentForm.ClosingText);
        return TextSuggestions.AnswerAsync(
            this, Service<ITextSuggester>(), "Input." + (closing ? nameof(DocumentForm.ClosingText) : nameof(DocumentForm.IntroText)), act, proposal,
            () => new TextSuggestionInput(closing ? ProposalKind.DocumentClosing : ProposalKind.DocumentIntro)
            {
                Language = binding.Input.Language,
                DocumentType = type.Name,
                Subject = binding.Input.Subject,
                Lines = [.. binding.Input.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Name)).Select(l => new TextSuggestionLine(l.Name!, l.Kind == DocumentLineKind.Text ? null : l.Quantity, l.Unit))],
                Text = closing ? Input.ClosingText : Input.IntroText,
                TargetType = type.RecordType,

                // a new document has its key already, and is saved under it
                TargetId = Id ?? (Guid.TryParse(Input.Id, out var key) ? key : null),
            },
            text => (Input.IntroText, Input.ClosingText) = closing ? (Input.IntroText, text) : (text, Input.ClosingText),
            () => RedrawAsync(type, binding, ct, keepForm: true),
            ct);
    }, ct);

    /// <summary>
    /// What saving would store, without saving: for the script as JSON (the document, the problems of the head by the field of the form, the amounts
    /// and the prices of the lines as the page writes them, margin and due date, how many prices follow), else the page with the new amounts (the
    /// button "Neu berechnen", Enter in a field without the script).
    /// </summary>
    public Task<IActionResult> OnPostCalculateAsync(CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (!WantsJson)
        {
            return await RedrawAsync(type, binding, ct, keepForm: binding.Errors.Count > 0);
        }

        var follow = await FollowAsync(binding.Input, ct);
        var input = follow.Input;
        var document = await Documents.CalculateAsync(TypeId, input, ct);
        var errors = new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary();
        foreach (var (field, text) in binding.Errors)
        {
            errors.AddModelError(field, text);
        }

        foreach (var (field, text) in ModelState.Where(e => e.Value is { Errors.Count: > 0 }).Select(e => (e.Key, e.Value!.Errors[0].ErrorMessage)))
        {
            errors.AddModelError(field, text);
        }

        DocumentFormBinder.AddProblems(errors, HeadProblems(document.Problems, Id is null));
        var totals = DocumentTotalsView.Of(document, Language);
        var margin = await MarginSafelyAsync(input, ct);
        var profile = await Service<ITaxProfiles>().ForCompanyAsync(ct);
        return new JsonResult(new
        {
            document,
            errors = errors.Where(e => e.Value is { Errors.Count: > 0 }).ToDictionary(e => e.Key, e => e.Value!.Errors[0].ErrorMessage),
            totals,
            lines = document.Lines.Select((l, i) => new
            {
                id = l.Id,
                amount = i < totals.Lines.Count ? totals.Lines[i] : string.Empty,
                unitPrice = l.Kind == DocumentLineKind.Text ? string.Empty : DocumentFormat.Money(l.UnitPrice, document.Currency, Language),
            }),
            notice = string.Join(" ", new[] { PricesText(follow.Changed), MissingText(follow.Missing), DueText(binding) }.OfType<string>()) is { Length: > 0 } said ? said : null,
            side = new
            {
                due = document.DueDate is { } due ? DocumentFormat.Date(due, Language) : null,
                needsExemptionReason = profile.Case(document.TaxCase)?.Requires.HasFlag(TaxRequirement.ExemptionReason) == true,
                margin = margin is null ? null : new
                {
                    amount = DocumentFormat.Money(margin.Amount, document.Currency, Language),
                    percent = DocumentFormat.PercentSign(margin.Percent, Language),
                    net = DocumentFormat.Money(margin.Net, document.Currency, Language),
                    cost = DocumentFormat.Money(margin.Cost, document.Currency, Language),
                    missing = MissingCostText(margin.MissingCost),
                },
            },
        });
    }, ct);

    /// <summary>The contacts the picker offers (FORM-25): of the role of the type, by name, a page of <see cref="PickPageSize"/>.</summary>
    public async Task<IActionResult> OnGetContactsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { CanWrite: true } type)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Max(1, page ?? 1);
        var found = await Contacts.SearchAsync(q, RoleOf(type), Math.Min(number * PickPageSize + 1, 500), ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickPageSize).Take(PickPageSize)
                .Select(c => new { value = c.AppId.ToString("D"), name = c.Name, description = string.IsNullOrEmpty(c.City) ? c.Number : c.Number + " \u00b7 " + c.City }),
            more = found.Count > number * PickPageSize,
        });
    }

    // ------------------------------------------------------------------------------------------------------------- steps

    /// <summary>Saves the head; then opens the draft again, its preview, or the page of a new line (<paramref name="then"/>: <c>preview</c>, <c>item</c>, <c>text</c>).</summary>
    private Task<IActionResult> SaveAsync(string? then, CancellationToken ct) => RunAsync(async (type, binding) =>
    {
        if (binding.Errors.Count > 0)
        {
            return await RedrawAsync(type, binding, ct, keepForm: true);
        }

        // the title of a line stores the head only when it changed by value: a look at a line makes no other open page stale
        if (then is { } open && open.StartsWith("line:", StringComparison.Ordinal) && Id is { } id && await UnchangedAsync(id, binding.Input, ct))
        {
            return Redirect(ListHref(type) + "/Line?id=" + id + "&line=" + open[5..]);
        }

        var (saved, follow) = await StoreAsync(type, binding, ct);
        if (saved is null)
        {
            return Page();
        }

        var message = T(Id is null ? "doc.Editor.Created" : "doc.Editor.Saved", type.Name);
        Flash(string.Join(" ", new[] { message, PricesText(follow.Changed), MissingText(follow.Missing), DueText(binding) }.OfType<string>()));
        return Redirect(then switch
        {
            "preview" => Request.Path + "?id=" + saved.Id + "&preview=true",
            "view" => ListHref(type) + "/Details?id=" + saved.Id,
            "item" or "text" => ListHref(type) + "/Line?id=" + saved.Id + "&new=" + then,
            { } line when line.StartsWith("line:", StringComparison.Ordinal) => ListHref(type) + "/Line?id=" + saved.Id + "&line=" + line[5..],
            _ => Request.Path + "?id=" + saved.Id,
        });
    }, ct);

    /// <summary>
    /// Stores the head (a new document as a draft, with the lines of the document it copies; else the head with the stored lines, whose prices follow
    /// contact, date and price mode) against the revision of the form; null when the page shows a conflict or a refusal instead. The number of prices
    /// that followed.
    /// </summary>
    private async Task<(DocumentDto? Saved, Followed Follow)> StoreAsync(DocumentTypeDto type, DocumentBinding binding, CancellationToken ct)
    {
        var follow = await FollowAsync(binding.Input, ct);
        try
        {
            if (Id is { } id)
            {
                return (await Documents.UpdateAsync(id, follow.Input with { Id = id }, Input.Revision, ct), follow);
            }

            return await CreateOnceAsync(type, binding, follow, ct);
        }
        catch (BizConflictException)
        {
            // nothing was saved: the form shows what is stored now
            var current = Id is { } other ? await Documents.GetAsync(other, ct) : null;
            ClearPosted();
            AddError(null, T("doc.Error.Conflict"));
            if (current is not null)
            {
                await RedrawSavedAsync(type, current, [], ct);
            }
            else
            {
                await RedrawAsync(type, binding, ct, keepForm: true, clear: false, follow: false);
            }

            return (null, follow);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            ClearPosted();
            AddError(ex.Field is null ? null : DocumentFormBinder.FieldName(ex.Field), T(ex.TextKey, [.. ex.Args]));
            await RedrawAsync(type, binding, ct, keepForm: true, clear: false, follow: false);
            return (null, follow);
        }
    }

    /// <summary>The input with the prices that fit the head, how many changed and how many have no price of the item any more.</summary>
    private sealed record Followed(DocumentInput Input, int Changed, int Missing);

    /// <summary>
    /// The prices of the lines after a change of contact, date or price mode of the head (<c>FollowPricesAsync</c>): against the stored draft, or for a
    /// copy that is not stored yet against the copy on the days of its original.
    /// </summary>
    private async Task<Followed> FollowAsync(DocumentInput input, CancellationToken ct)
    {
        if (await BasisAsync(ct) is not { } basis)
        {
            return new Followed(input, 0, 0);
        }

        var followed = await Editor.FollowPricesAsync(TypeId, basis.Before, input, ct);
        return new Followed(followed.Input, followed.Changed.Count, followed.Missing.Count);
    }

    /// <summary>What a post starts from: the stored draft, or a copy that is not stored yet (its lines with ids that stay over the posts).</summary>
    private sealed record Basis(DocumentInput Input, DocumentInput Before);

    private async Task<Basis?> BasisAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            return await Documents.GetAsync(id, ct) is { } stored && stored.TypeId == TypeId ? new Basis(DocumentInputs.From(stored), DocumentInputs.From(stored)) : null;
        }

        if (!Guid.TryParse(Input.CopyOf, out var copyOf) || await Documents.GetAsync(copyOf, ct) is not { } original || original.TypeId != TypeId)
        {
            return null;
        }

        var key = Guid.TryParse(Input.Id, out var given) ? given : Guid.Empty;
        var copy = await Editor.CopyAsync(copyOf, ct);
        var ids = original.Lines.Select(l => CopyLineId(key, l.Id)).ToList();
        var lines = copy.Lines.Select((l, i) => l with { Id = i < ids.Count ? ids[i] : CopyLineId(key, Guid.Empty) }).ToList();
        var input = copy with { Id = key == Guid.Empty ? null : key, Lines = lines };
        return new Basis(input, input with { DocumentDate = original.DocumentDate, SupplyDate = original.SupplyDate, SupplyDateTo = original.SupplyDateTo });
    }

    /// <summary>The id of a line of a copy: the same for the same page (its key) and line of the original, so the posts of one copy agree.</summary>
    private static Guid CopyLineId(Guid key, Guid line)
    {
        var bytes = System.Security.Cryptography.MD5.HashData([.. key.ToByteArray(), .. line.ToByteArray()]);
        return new Guid(bytes);
    }

    /// <summary>The note of lines whose item has no price under the new head; null for none.</summary>
    private string? MissingText(int missing) => missing switch
    {
        0 => null,
        1 => T("doc.Editor.PricesMissing.One"),
        _ => T("doc.Editor.PricesMissing", missing),
    };

    /// <summary>The note of a due date that went with another term or date, or that stays although they changed; null for neither.</summary>
    private string? DueText(DocumentBinding binding) => binding.DueDropped ? T("doc.Editor.DueDropped") : binding.DueKept ? T("doc.Editor.DueKept") : null;

    /// <summary>The note of prices that followed a change of the head; null when none did.</summary>
    private string? PricesText(int changed) => changed switch
    {
        0 => null,
        1 => T("doc.Editor.PricesFollowed.One"),
        _ => T("doc.Editor.PricesFollowed", changed),
    };

    /// <summary>
    /// Runs a handler that posts the form: type, right, the form read; another contact named in the picker is taken first. A document that is no
    /// draft any more (sent or cancelled in another window, before the post or while it waited) is never drawn as a form
    /// (<see cref="DocumentPageModel.FixedAsync"/>). A refusal of the core is 403/404 only for the page itself; every other one stands at its field.
    /// </summary>
    private async Task<IActionResult> RunAsync(Func<DocumentTypeDto, DocumentBinding, Task<IActionResult>> handler, CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { } type)
        {
            return RefuseType();
        }

        if (!type.CanWrite)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            if (await FixedAsync(type, Id, ct) is { } view)
            {
                return view;
            }

            var binding = await BindAsync(type, ct);
            binding = await TakeContactAsync(type, binding, ct);
            var answer = await handler(type, binding);

            // the save may have waited for the one who was issuing it
            return answer is PageResult ? await FixedAsync(type, Id, ct) ?? answer : answer;
        }
        catch (BizException ex) when (Refusal(ex) is { } refused && ex.Field is null)
        {
            return refused;
        }
        catch (BizException ex)
        {
            if (WantsJson)
            {
                return new JsonResult(new { error = T(ex.TextKey, [.. ex.Args]), field = DocumentFormBinder.FieldName(ex.Field) })
                {
                    StatusCode = StatusCodes.Status422UnprocessableEntity,
                };
            }

            if (await FixedAsync(type, Id, ct) is { } view)
            {
                return view;
            }

            ClearPosted();
            AddError(ex.Field is null ? null : DocumentFormBinder.FieldName(ex.Field), T(ex.TextKey, [.. ex.Args]));
            return await RedrawAsync(type, await BindAsync(type, ct), ct, keepForm: true, clear: false, follow: false);
        }
    }

    /// <summary>
    /// Forgets what was posted, so that the page draws the values it sets now. The reason of an action is no part of the document: it stays as typed.
    /// </summary>
    private void ClearPosted()
    {
        ModelState.Clear();
        if (Request.HasFormContentType && Request.Form["reason"].ToString() is { Length: > 0 } reason)
        {
            ModelState.SetModelValue("reason", reason, reason);
        }
    }

    /// <summary>
    /// A new document under its key (<c>Input.Id</c>, drawn with the empty form), so that a second post of the same form (a double click, a repeated
    /// post after Back) makes no second draft and loses nothing: the draft of the key that nobody changed since it was made takes what was posted;
    /// a draft changed since keeps its content, and the form is drawn as typed with a notice, a link to that draft and a new key; a key whose draft
    /// was deleted or issued gets a new one. The post that loses the race of two at the same moment reads the draft again and does the same.
    /// </summary>
    private async Task<(DocumentDto? Saved, Followed Follow)> CreateOnceAsync(DocumentTypeDto type, DocumentBinding binding, Followed follow, CancellationToken ct)
    {
        var key = follow.Input.Id is { } posted && posted != Guid.Empty ? posted : Guid.CreateVersion7();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var first = await Documents.GetAsync(key, ct);
            if (first is null)
            {
                try
                {
                    var made = await Documents.CreateAsync(TypeId, follow.Input with { Id = key }, ct);
                    await NoteCopyAsync(made, ct);
                    return (made, follow);
                }
                catch (BizException ex) when (ex.TextKey == IdTaken || ex.Code == IdTakenCode)
                {
                    // the other post of the same moment was first (read it again), or the draft of the key was deleted (a new key)
                    key = await Documents.GetAsync(key, ct) is null ? Guid.CreateVersion7() : key;
                    continue;
                }
            }

            if (first.TypeId != TypeId || first.Phase != DocumentPhase.Draft)
            {
                key = Guid.CreateVersion7();
                continue;
            }

            if (first.Revision == FirstRevision)
            {
                try
                {
                    return (await Documents.UpdateAsync(key, follow.Input with { Id = key }, first.Revision, ct), follow);
                }
                catch (BizConflictException)
                {
                    // changed in the same moment: as below
                }
            }

            // changed since it was made: nothing of this post is stored; the form stays as typed and saves a new draft next time
            ModelState.Clear();
            Input.Id = Guid.CreateVersion7().ToString("D");
            await RedrawAsync(type, binding, ct, keepForm: true, clear: false, follow: false);
            View!.Taken = first.Id;
            return (null, follow);
        }

        return (await Documents.CreateAsync(TypeId, follow.Input with { Id = Guid.CreateVersion7() }, ct), follow);
    }

    /// <summary>Whether <paramref name="input"/> (after the prices followed) is the stored draft <paramref name="id"/> by value.</summary>
    private async Task<bool> UnchangedAsync(Guid id, DocumentInput input, CancellationToken ct)
    {
        if (await Documents.GetAsync(id, ct) is not { } stored || stored.TypeId != TypeId)
        {
            return false;
        }

        var follow = await FollowAsync(input, ct);
        return follow.Changed == 0 && follow.Missing == 0 && SameByValue(follow.Input with { Id = id }, DocumentInputs.From(stored));
    }

    /// <summary>
    /// Two inputs by value, the revision aside: a number by its value (89.00 is 89.0000), an empty text, list or object as none, the keys of an
    /// object in order.
    /// </summary>
    internal static bool SameByValue(DocumentInput a, DocumentInput b) =>
        Normal(System.Text.Json.JsonSerializer.SerializeToNode(a with { Revision = null })) == Normal(System.Text.Json.JsonSerializer.SerializeToNode(b with { Revision = null }));

    private static string Normal(System.Text.Json.Nodes.JsonNode? node)
    {
        switch (node)
        {
            case null:
                return "null";
            case System.Text.Json.Nodes.JsonObject o:
                var pairs = o.Select(p => (p.Key, Value: Normal(p.Value))).Where(p => p.Value != "null").OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ":" + p.Value).ToList();
                return pairs.Count == 0 ? "null" : "{" + string.Join(",", pairs) + "}";
            case System.Text.Json.Nodes.JsonArray list:
                return list.Count == 0 ? "null" : "[" + string.Join(",", list.Select(Normal)) + "]";
            default:
                var text = node.ToJsonString();
                return node.GetValueKind() switch
                {
                    System.Text.Json.JsonValueKind.Number => decimal.Parse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture)
                        .ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture),
                    System.Text.Json.JsonValueKind.String when text == "\"\"" => "null",
                    _ => text,
                };
        }
    }

    /// <summary>The history of a copy names the document it was made from ("Aus AN-2026-0188 kopiert").</summary>
    private async Task NoteCopyAsync(DocumentDto made, CancellationToken ct)
    {
        if (Guid.TryParse(Input.CopyOf, out var source) && await Documents.GetAsync(source, ct) is { } original && original.TypeId == TypeId)
        {
            await Service<IAuditLog>().WriteAsync("copied", new RecordRef(DocumentRecord.Type, made.Id), T("doc.Audit.Copied", original.Number ?? T("doc.Editor.Draft")), ct);
        }
    }

    /// <summary>The text of the core when the id of a new document belongs to another one (also a deleted one).</summary>
    private const string IdTaken = "doc.Error.IdTaken";

    /// <summary>The code of the database when two posts of the same moment insert the same id (<c>BizDbContext</c>).</summary>
    private const string IdTakenCode = "id_taken";

    /// <summary>The revision of a record as it was made (<c>BizDbContext</c>): nobody has changed it since.</summary>
    private const long FirstRevision = 1;

    /// <summary>The form of the head as a document, on the stored draft (its lines, and what the form does not carry).</summary>
    private async Task<DocumentBinding> BindAsync(DocumentTypeDto type, CancellationToken ct) =>
        DocumentFormBinder.ToInput(Input, type, await Terms.ListAsync(ct), Language, (await BasisAsync(ct))?.Input);

    /// <summary>
    /// The contact the picker names, when it is not the one of the snapshot (or none): taken with its snapshot, terms and tax case before anything
    /// else, so that no handler stores a contact without its data. An empty picker lets go of the contact.
    /// </summary>
    private async Task<DocumentBinding> TakeContactAsync(DocumentTypeDto type, DocumentBinding binding, CancellationToken ct)
    {
        if (!binding.ContactChanged || !Contacts.Available)
        {
            return binding;
        }

        var input = binding.Input;
        var picked = Input.ContactId?.Trim();
        if (string.IsNullOrEmpty(picked))
        {
            // as if no contact had been chosen: the company's default term, no due date and no Leitweg-ID of the contact before
            var standard = (await Terms.ListAsync(ct)).FirstOrDefault(t => t.IsDefault);

            // the paper of a partner keeps its terms (W-04): only the days proposed from the supplier before go with it
            input = type.IsReceived ? ReceivedTerms.Propose(input, null) : input with
            {
                PaymentTermDays = standard?.NetDays ?? 0,
                CashDiscountPercent = standard?.CashDiscountPercent ?? 0m,
                CashDiscountDays = standard?.CashDiscountDays ?? 0,
                DueDate = null,
            };
            input = input with
            {
                ContactId = null,
                Contact = null,
                BillingAddress = null,
                ShippingAddress = null,
                BuyerReference = null,

                // nor what the supplier before calls us and its confirmation (W-03)
                Fields = type.Direction == TaxDirection.Input
                    ? input.Fields?.Where(f => f.Key is not (PurchasingDocuments.CustomerAccount or PurchasingDocuments.SupplierReference)).ToDictionary(f => f.Key, f => f.Value)
                    : input.Fields,
            };
        }
        else
        {
            var contactId = Guid.TryParse(picked, out var given) ? given : await FindContactAsync(type, picked, ct)
                ?? throw new BizException("not_found", "doc.Error.ContactNotFound") { Field = nameof(DocumentInput.ContactId) };
            input = await Editor.ApplyContactAsync(TypeId, input, contactId, null, ct);
        }

        // the form carries the new snapshot (a post that is drawn as typed, after an error, keeps it)
        var drawn = DocumentFormBinder.FromInput(input, await Terms.ListAsync(ct), Language);
        (Input.ContactOf, Input.ContactId, Input.Contact, Input.Billing, Input.Shipping) = (drawn.ContactOf, drawn.ContactId, drawn.Contact, drawn.Billing, drawn.Shipping);
        (Input.TaxCase, Input.ExemptionReason, Input.Language, Input.DueDate) = (drawn.TaxCase, drawn.ExemptionReason, drawn.Language, drawn.DueDate);
        Input.Fields = drawn.Fields;
        (Input.PaymentTerm, Input.TermShown, Input.PaymentTermDays, Input.CashDiscountPercent, Input.CashDiscountDays) =
            (drawn.PaymentTerm, drawn.TermShown, drawn.PaymentTermDays, drawn.CashDiscountPercent, drawn.CashDiscountDays);

        // the choices of the contact before mean nothing for this one: the page draws the new contact's as the document has them
        Input.PersonId = KeptChoice;
        Input.BillingChoice = KeptChoice;
        Input.ShippingChoice = KeptChoice;
        return binding with { Input = input, ContactChanged = false };
    }

    /// <summary>
    /// Draws the page again with <paramref name="binding"/>: the form from it, or (<paramref name="keepForm"/>) the form as it was posted, so that text
    /// that could not be read stays with its error; the problems at their fields; the prices of the lines follow the head (<paramref name="follow"/>).
    /// </summary>
    private async Task<IActionResult> RedrawAsync(DocumentTypeDto type, DocumentBinding binding, CancellationToken ct, bool keepForm = false, bool clear = true, bool follow = true)
    {
        if (clear)
        {
            ClearPosted();
        }

        foreach (var (field, text) in binding.Errors)
        {
            ModelState.AddModelError(field, text);
        }

        var input = binding.Input;
        if (follow)
        {
            var follow2 = await FollowAsync(input, ct);
            input = follow2.Input;
            Notice ??= string.Join(" ", new[] { PricesText(follow2.Changed), MissingText(follow2.Missing), DueText(binding) }.OfType<string>()) is { Length: > 0 } said ? said : null;
        }

        if (!keepForm)
        {
            var copyOf = Input.CopyOf;
            Input = DocumentFormBinder.FromInput(input, await Terms.ListAsync(ct), Language);
            Input.CopyOf = copyOf;
        }

        var stored = Id is { } id ? await Documents.GetAsync(id, ct) : null;
        await ShowAsync(type, input, stored, showProblems: true, ct);

        // nothing of this post is stored: leaving the page asks first
        View!.Unsaved = true;
        return Page();
    }

    /// <summary>Draws the page with a stored document (after a conflict, or saved but not issued), the given problems at their fields.</summary>
    private async Task<IActionResult> RedrawSavedAsync(DocumentTypeDto type, DocumentDto saved, IReadOnlyList<DocumentProblemDto> problems, CancellationToken ct)
    {
        var input = DocumentInputs.From(saved);
        Input = DocumentFormBinder.FromInput(input, await Terms.ListAsync(ct), Language);
        DocumentFormBinder.AddProblems(ModelState, problems);
        await ShowAsync(type, input, saved, showProblems: false, ct, problems);
        return Page();
    }

    /// <summary>
    /// Saved, but the e-invoice is not complete (V-08): every finding stands at its field when the head has one, else in the list of problems above
    /// the form; a finding that names a position (its number as on the paper) also stands at that line of the table.
    /// </summary>
    private async Task<IActionResult> RedrawFindingsAsync(DocumentTypeDto type, DocumentDto saved, IReadOnlyList<DocumentProblemDto> findings, CancellationToken ct)
    {
        var items = saved.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var atLines = new List<DocumentProblemDto>();
        foreach (var finding in findings.Where(f => f.Field?.StartsWith("Lines", StringComparison.Ordinal) == true))
        {
            if (System.Text.RegularExpressions.Regex.Match(finding.Text, "\\d+") is { Success: true } match && int.TryParse(match.Value, out var number) && number >= 1 && number <= items.Count)
            {
                atLines.Add(finding with { LineId = items[number - 1].Id });
            }
        }

        ClearPosted();
        await RedrawSavedAsync(type, saved, atLines, ct);
        foreach (var finding in findings)
        {
            ModelState.AddModelError(EInvoiceField(finding.Field) ?? string.Empty, finding.Text);
        }

        return Page();
    }

    /// <summary>The field of the head an e-invoice finding is about, when the page shows it; null for the list.</summary>
    private string? EInvoiceField(string? field)
    {
        var contacts = View.ContactsAvailable;
        return field switch
        {
            "BuyerReference" => "Input.BuyerReference",
            "Buyer.ElectronicAddress" when View.Type.ShowPrices => "Input.Contact.InvoiceEmail",
            "Buyer.Name" => contacts ? "Input.ContactId" : "Input.Contact.Name",
            "Buyer.Address" => contacts ? "Input.ContactId" : "Input.Billing.City",
            "Buyer.VatId" => contacts ? "Input.TaxCase" : "Input.Contact.VatId",
            "Taxes.ExemptionReason" => "Input.ExemptionReason",
            _ when field?.StartsWith("DeliverTo", StringComparison.Ordinal) == true && contacts && View.Addresses.Count > 1 => "Input.ShippingChoice",
            _ => null,
        };
    }

    /// <summary>
    /// What the core gives for <paramref name="input"/>; a value it refuses stands at its field (<paramref name="refused"/>), and the page computes what
    /// is left: the head without dates of supply, terms, discount and lines, and in the end an empty document.
    /// </summary>
    private async Task<DocumentDto> CalculateSafelyAsync(DocumentInput input, Action<BizException>? refused, CancellationToken ct)
    {
        try
        {
            return await Documents.CalculateAsync(TypeId, input, ct);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            refused?.Invoke(ex);
        }

        try
        {
            return await Documents.CalculateAsync(TypeId, new DocumentInput
            {
                DocumentDate = input.DocumentDate,
                ContactId = input.ContactId,
                Contact = input.Contact,
                BillingAddress = input.BillingAddress,
                PriceMode = input.PriceMode,
                TaxCase = input.TaxCase,
            }, ct);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            return await Documents.CalculateAsync(TypeId, new DocumentInput(), ct);
        }
    }

    private async Task<DocumentMarginDto?> MarginSafelyAsync(DocumentInput input, CancellationToken ct)
    {
        try
        {
            return await Editor.MarginAsync(TypeId, input, ct);
        }
        catch (BizException)
        {
            return null;
        }
    }

    /// <summary>The note of a margin that misses the cost of some lines; null when it misses none.</summary>
    private string? MissingCostText(int missing) => missing switch
    {
        0 => null,
        1 => T("doc.Side.MarginMissing.One"),
        _ => T("doc.Side.MarginMissing", missing),
    };

    /// <summary>A new document has no lines because nobody could add one yet: that is said once the draft is stored, not while its head is filled in.</summary>
    private static IEnumerable<DocumentProblemDto> HeadProblems(IEnumerable<DocumentProblemDto> problems, bool isNew) =>
        problems.Where(p => !isNew || p.Code != "lines_missing");

    /// <summary>Fills <see cref="View"/>: the amounts of the core, the choices of the head, the lines to read, contact, margin, side.</summary>
    private async Task ShowAsync(DocumentTypeDto type, DocumentInput input, DocumentDto? stored, bool showProblems, CancellationToken ct, IReadOnlyList<DocumentProblemDto>? extra = null)
    {
        var taxes = Service<ITaxProfiles>();
        var calculated = await CalculateSafelyAsync(input, ex => AddError(DocumentFormBinder.FieldName(ex.Field), T(ex.TextKey, [.. ex.Args])), ct);
        if (showProblems)
        {
            DocumentFormBinder.AddProblems(ModelState, HeadProblems(calculated.Problems, stored is null));
        }

        var profile = await taxes.ForCompanyAsync(ct);
        var suggested = await Editor.SuggestTaxCaseAsync(TypeId, input, ct);
        var cases = profile.Offered(type.Direction, calculated.TaxCase, input.TaxCase, suggested);
        var terms = await Terms.ListAsync(ct);
        var (persons, addresses) = await ChoicesAsync(input, ct);
        var margin = await MarginSafelyAsync(input, ct);
        var types = await Documents.TypesAsync(ct);
        Input.ShownGross = calculated.Totals.Gross.ToString(System.Globalization.CultureInfo.InvariantCulture);
        View = new DocumentEditorView
        {
            Type = type,
            Form = Input,
            Stored = stored,
            Calculated = calculated,
            Totals = DocumentTotalsView.Of(calculated, Language),
            Language = Language,
            Href = Request.Path.Value ?? string.Empty,
            ListHref = ListHref(type),
            LinePage = ListHref(type) + "/Line",
            TaxCases =
            [
                .. cases.Where(c => !c.Requires.HasFlag(TaxRequirement.LineOnly))
                    .Select(c => new Choice(c.Key, TaxTexts.Get(TaxTexts.CaseName(c.Key), Language), c.Key == suggested ? T("doc.Editor.Suggested") : null)),
            ],
            NeedsExemptionReason = profile.Case(calculated.TaxCase)?.Requires.HasFlag(TaxRequirement.ExemptionReason) == true,
            Terms = [.. terms.Select(t => new Choice(t.Id.ToString("D"), t.Name)), new Choice(DocumentFormBinder.CustomTerm, T("doc.Head.Term.Custom"))],
            ContactsAvailable = Contacts.Available,
            ItemsAvailable = Items.Available,
            Card = await CardAsync(input, ct),
            Persons = persons,
            Addresses = addresses,
            LineProblems = calculated.Problems.Concat(extra ?? [])
                .Where(p => p.LineId is not null)
                .GroupBy(p => p.LineId!.Value)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(p => p.Text).Distinct(StringComparer.Ordinal).ToList()),
            LineNotes = await LineNotesAsync(calculated, ct),
            FieldChoices = await ChoicesAsync(type.Fields, [input.Fields], ct),
            LineChoices = await ChoicesAsync(type.LineFields, input.Lines.Select(l => l.Fields), ct),
            Margin = margin,
            MarginMissing = margin is null ? null : MissingCostText(margin.MissingCost),
            Successors = [.. types.Where(t => t.Predecessors.Contains(TypeId) && t.CanWrite)],
            CopyNote = stored is null ? await CopyNoteAsync(type, types, ct) : null,
            History = stored is null ? null : await Service<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, stored.Id), new PageQuery(1, 20), ct),
        };
    }

    /// <summary>
    /// A copy takes nothing from the documents its original was made from: after a cancelled invoice the order is open again and would be billed a second time beside the copy.
    /// Names those the person may read and says it without names when there is none; null for an original that stands alone.
    /// </summary>
    private async Task<string?> CopyNoteAsync(DocumentTypeDto type, IReadOnlyList<DocumentTypeDto> types, CancellationToken ct)
    {
        if (!Guid.TryParse(Input.CopyOf, out var copyOf) || await Documents.GetAsync(copyOf, ct) is not { } original || original.TypeId != TypeId || original.Lines.All(l => l.SourceLineId is null))
        {
            return null;
        }

        const int most = 3;
        var before = (await Documents.ChainAsync(copyOf, ct)).Predecessors.Where(p => type.Predecessors.Contains(p.TypeId))
            .Select(p => (types.FirstOrDefault(t => t.Id == p.TypeId)?.Name + " " + p.Number).Trim()).ToList();
        return before.Count == 0 ? T("doc.Editor.CopyUnlinked.Unnamed") : T("doc.Editor.CopyUnlinked", string.Join(", ", before.Take(most)) + (before.Count > most ? " \u2026" : string.Empty));
    }

    // ------------------------------------------------------------------------------------------------------------- contact

    private async Task<Guid?> FindContactAsync(DocumentTypeDto type, string text, CancellationToken ct)
    {
        var found = await Contacts.SearchAsync(text, RoleOf(type), 5, ct);
        return (found.FirstOrDefault(c => string.Equals(c.Number, text, StringComparison.OrdinalIgnoreCase))
                ?? (found.Count == 1 ? found[0] : null)
                ?? found.FirstOrDefault(c => string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase)))?.AppId;
    }

    /// <summary>
    /// The addresses chosen in the form for the contact of the document: only a select that names an address changes it (<c>kept</c> leaves the
    /// document's, as does a select that is not there; <c>same</c> is "as the billing address"). A billing address in another country changes the partner's country.
    /// </summary>
    private async Task<DocumentInput> ChosenAddressesAsync(DocumentInput input, Guid contact, CancellationToken ct)
    {
        var addresses = await Contacts.AddressesAsync(contact, ct);
        ContactAddressRef? Find(string? choice) =>
            choice == "main" ? addresses.FirstOrDefault(a => a.AppId is null) : Guid.TryParse(choice, out var id) ? addresses.FirstOrDefault(a => a.AppId == id) : null;
        DocumentAddressDto Map(ContactAddressRef a) => new()
        {
            Name = string.IsNullOrWhiteSpace(a.Name) ? input.Contact?.Name : a.Name,
            NameLine2 = a.Addition,
            ContactPerson = input.Contact?.ContactPerson,
            Street = a.Street,
            PostalCode = a.PostalCode,
            City = a.City,
            Country = a.Country,
        };

        if (Input.BillingChoice is { Length: > 0 } billingChoice && billingChoice != KeptChoice && billingChoice != Input.BillingChoiceShown && Find(billingChoice) is { } billing)
        {
            input = input with { BillingAddress = Map(billing), Contact = input.Contact is null ? null : input.Contact with { Country = billing.Country ?? input.Contact.Country } };
        }

        if (Input.ShippingChoice == Input.ShippingChoiceShown)
        {
            // unchanged: the shipping address of the document stays
        }
        else if (Input.ShippingChoice == SameChoice)
        {
            input = input with { ShippingAddress = null };
        }
        else if (Input.ShippingChoice is { Length: > 0 } shippingChoice && shippingChoice != KeptChoice && Find(shippingChoice) is { } shipping)
        {
            input = input with { ShippingAddress = Map(shipping) };
        }

        return input;
    }

    /// <summary>
    /// The choices of person and addresses as the document has them (matched against the contact's), written into the form, and the options of the
    /// selects: an option "wie im Beleg" where the document holds what the contact no longer has.
    /// </summary>
    private async Task<(IReadOnlyList<Choice> Persons, IReadOnlyList<Choice> Addresses)> ChoicesAsync(DocumentInput input, CancellationToken ct)
    {
        if (input.ContactId is not { } id || !Contacts.Available)
        {
            return ([], []);
        }

        var persons = await Contacts.PersonsAsync(id, ct);
        var addresses = await Contacts.AddressesAsync(id, ct);
        string Value(ContactAddressRef a) => a.AppId?.ToString("D") ?? "main";
        bool Same(DocumentAddressDto d, ContactAddressRef a) =>
            Eq(d.Street, a.Street) && Eq(d.PostalCode, a.PostalCode) && Eq(d.City, a.City) && Eq(d.Country ?? string.Empty, a.Country ?? string.Empty);

        Input.BillingChoice = input.BillingAddress is { } b ? addresses.FirstOrDefault(a => Same(b, a)) is { } bm ? Value(bm) : KeptChoice : "main";
        Input.ShippingChoice = input.ShippingAddress is { } s ? addresses.FirstOrDefault(a => Same(s, a)) is { } sm ? Value(sm) : KeptChoice : SameChoice;
        var person = input.Contact?.ContactPerson;
        Input.PersonId = person is not null && persons.FirstOrDefault(p => Eq(p.Name, person)) is { } pm ? pm.AppId.ToString("D") : KeptChoice;

        (Input.PersonChoiceShown, Input.BillingChoiceShown, Input.ShippingChoiceShown) = (Input.PersonId, Input.BillingChoice, Input.ShippingChoice);
        var kept = new Choice(KeptChoice, T("doc.Head.Kept"));
        List<Choice> personChoices = persons.Count == 0
            ? []
            : [new Choice(MainChoice, T("doc.Head.Person.Main")), .. persons.Select(p => new Choice(p.AppId.ToString("D"), p.Name, p.Position))];
        if (Input.PersonId == KeptChoice && persons.Count > 0)
        {
            personChoices.Insert(0, new Choice(KeptChoice, T("doc.Head.Kept"), person));
        }

        List<Choice> addressChoices =
        [
            .. addresses.Select(a => new Choice(
                Value(a),
                string.Join(", ", new[] { a.Street, string.Join(' ', new[] { a.PostalCode, a.City }.Where(x => !string.IsNullOrWhiteSpace(x))) }.Where(x => !string.IsNullOrWhiteSpace(x))),
                a.Kind is { } kind ? T("doc.Head.AddressKind." + kind) : T("doc.Head.AddressKind.Main"))),
        ];
        if (Input.BillingChoice == KeptChoice || Input.ShippingChoice == KeptChoice)
        {
            addressChoices.Insert(0, kept);
        }

        return (personChoices, addressChoices);
    }

    private static bool Eq(string? a, string? b) => string.Equals(a?.Trim() ?? string.Empty, b?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    private async Task<DocumentContactCard?> CardAsync(DocumentInput input, CancellationToken ct)
    {
        if (input.ContactId is not { } id || input.Contact is not { } party)
        {
            return null;
        }

        var lines = new List<string>();
        var found = Contacts.Available ? await Contacts.FindAsync(id, ct) : null;
        if (party.Number is { Length: > 0 } number)
        {
            lines.Add(number);
        }

        if (party.NameLine2 is { Length: > 0 } addition)
        {
            lines.Add(addition);
        }

        if (input.BillingAddress is { } a)
        {
            if (a.Street is { Length: > 0 } street)
            {
                lines.Add(street);
            }

            var city = string.Join(' ', new[] { a.PostalCode, a.City }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (city.Length > 0)
            {
                // the country only when it is another one than the company's own
                var home = (await Service<ICompanyReader>().CurrentAsync(ct)).Country;
                lines.Add(string.IsNullOrWhiteSpace(a.Country) || Eq(a.Country, home) ? city : city + " (" + a.Country + ")");
            }
        }

        return new DocumentContactCard(id, party.Name ?? found?.Name ?? party.Number ?? string.Empty, lines);
    }

    private static ContactRole? RoleOf(DocumentTypeDto type) => type.ContactRole switch
    {
        "customer" => ContactRole.Customer,
        "supplier" => ContactRole.Supplier,
        _ => null,
    };
}
