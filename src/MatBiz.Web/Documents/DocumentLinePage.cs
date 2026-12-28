using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Web.Assistant;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Documents;

/// <summary>
/// The page of one line of a draft (V-05, the owner's decision of 22.12.2026, LIST-01): item (a picker; free text allowed), description, quantity,
/// unit, unit price with where it came from, discount, rate, a tax case of its own, the fields of the type and of the extensions (K-13), the amount.
/// Buttons: "Speichern und nächste" (an empty line follows, the focus in the item), "Speichern", "Zurück", "Löschen" (asks first). Each save goes
/// through <c>IDocumentEditor.ChangeLineAsync</c> against the revision of the document the page was drawn from; an old one is a conflict and
/// overwrites nothing. A line of text has its text only. Everything works without the script (the item is taken with a button); <c>documents.js</c>
/// only fills the item in and works the amount out on the server. A module's page inherits it and names <see cref="DocumentPageModel.TypeId"/>.
/// </summary>
/// <param name="services">The services of the scope of the request.</param>
public abstract class DocumentLinePage(IServiceProvider services) : DocumentPageModel(services)
{
    /// <summary>The document.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The line; empty for a new one.</summary>
    [BindProperty(SupportsGet = true, Name = "line")]
    public Guid? LineId { get; set; }

    /// <summary>What a new line is: <c>item</c> (the default) or <c>text</c>.</summary>
    [BindProperty(SupportsGet = true, Name = "new")]
    public string? New { get; set; }

    /// <summary>The revision of the document the page was drawn from.</summary>
    [BindProperty]
    public long Revision { get; set; }

    /// <summary>The form of the line.</summary>
    [BindProperty]
    public DocumentLineForm Line { get; set; } = new();

    /// <summary>What the partial draws.</summary>
    public DocumentLineView View { get; private set; } = null!;

    /// <summary>What has the line: the stored document, or a template of one that a module keeps itself (E-04), as the draft it would give. Null for none.</summary>
    protected virtual Task<DocumentDto?> LoadAsync(CancellationToken ct) => Documents.GetAsync(Id, ct);

    /// <summary>Stores <paramref name="change"/> in what has the line, against <paramref name="revision"/>.</summary>
    protected virtual Task<DocumentDto> StoreAsync(Guid id, long revision, LineChange change, CancellationToken ct) => Editor.ChangeLineAsync(id, revision, change, ct);

    /// <summary>The page the line belongs to (with the line to look at).</summary>
    protected virtual string DocumentHref(DocumentTypeDto type, Guid document, Guid? line) =>
        ListHref(type) + "/Edit?id=" + document + (line is { } l ? "&focus=" + l + "#line-" + l : string.Empty);

    /// <summary>The page that shows what has the line when it cannot be changed any more.</summary>
    protected virtual string DetailsHref(DocumentTypeDto type, Guid document) => ListHref(type) + "/Details?id=" + document;

    /// <summary>Whether the page has the fields other modules add to a line (K-13); a template has no place for them.</summary>
    protected virtual bool HasExtensions => true;

    /// <summary>The name of the field of the unit price, for a page that has no switch of net and gross prices beside it; null for the usual one.</summary>
    protected virtual string? UnitPriceLabel(DocumentDto document) => null;

    private IDocumentEditor Editor => Service<IDocumentEditor>();

    private IItemReader Items => Service<IItemReader>();

    /// <summary>The line <see cref="LineId"/> of the draft <see cref="Id"/>, or a new one (<see cref="New"/>).</summary>
    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await RunAsync(async (type, document) =>
    {
        var input = DocumentInputs.From(document);
        DocumentLineInput line;
        if (LineId is { } lineId)
        {
            line = input.Lines.First(l => l.Id == lineId);

            // the source of a price is not stored: a price that is what the item gives now counts as the item's again
            line = (await Editor.RepriceAsync(TypeId, input with { Lines = [line] }, recognise: true, ct)).Lines[0];
        }
        else
        {
            line = NewLine();
        }

        Line = DocumentFormBinder.Line(line, Language);
        Revision = document.Revision;
        await ShowAsync(type, document, line, ct);
        if (LineId is { } shown)
        {
            DocumentFormBinder.AddLineProblems(ModelState, document.Problems, shown);
        }

        return Page();
    }, ct);

    /// <summary>"Speichern" (<paramref name="next"/> false: back to the document) and "Speichern und nächste" (an empty line follows).</summary>
    public Task<IActionResult> OnPostSaveAsync(bool next, CancellationToken ct) => RunAsync(async (type, document) =>
    {
        var binding = await BindAsync(type, document, ct);
        if (binding.Errors.Count > 0)
        {
            return await RedrawAsync(type, document, binding, ct);
        }

        var line = await RepriceAsync(document, binding.Line, ct);
        DocumentDto saved;
        try
        {
            saved = await StoreAsync(
                document.Id,
                Revision,
                LineId is { } lineId ? new LineChange(LineChangeKind.Change, lineId, line) : new LineChange(LineChangeKind.Add, Line: line with { Id = null }),
                ct);
        }
        catch (BizConflictException)
        {
            return await ConflictAsync(type, document, binding, ct);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            // a value the core refuses stands at its field; nothing was saved
            ModelState.Clear();
            AddError(ex.Field is null ? null : DocumentFormBinder.LineFieldName(ex.Field), T(ex.TextKey, [.. ex.Args]));
            return await RedrawAsync(type, document, binding, ct, clear: false);
        }

        // the problems of the line show in the table of the document and on its page
        var savedId = LineId ?? saved.Lines.Select(l => l.Id).Except(document.Lines.Select(l => l.Id)).FirstOrDefault();
        Flash(T("doc.Line.Saved"));
        if (type.OnlyFromSource)
        {
            // its lines come from the document before: the next one is the next line there is
            return Redirect(next && NextLine(saved, savedId) is { } following ? Request.Path + "?id=" + saved.Id + "&line=" + following : DocumentHref(type, saved.Id, savedId));
        }

        return Redirect(next
            ? Request.Path + "?id=" + saved.Id + "&new=" + (Line.IsText ? "text" : "item")
            : DocumentHref(type, saved.Id, savedId));
    }, ct);

    /// <summary>"Löschen": the line goes (the page asked first); back to the document.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => RunAsync(async (type, document) =>
    {
        if (LineId is not { } lineId)
        {
            return Redirect(DocumentHref(type, document.Id, null));
        }

        try
        {
            await StoreAsync(document.Id, Revision, new LineChange(LineChangeKind.Remove, lineId), ct);
        }
        catch (BizConflictException)
        {
            return await ConflictAsync(type, document, await BindAsync(type, document, ct), ct);
        }

        Flash(T("doc.Line.Deleted"));
        return Redirect(DocumentHref(type, document.Id, null));
    }, ct);

    /// <summary>
    /// The item chosen (an id; without the script a number to look for) with text, number, unit, rate and the price for the quantity: the button without
    /// the script draws the page again, the script gets the line as JSON.
    /// </summary>
    public Task<IActionResult> OnPostItemAsync(CancellationToken ct) => RunAsync(async (type, document) =>
    {
        var (taken, refused) = await TakeItemAsync(type, document, Line, ct);
        if (taken is null)
        {
            if (WantsJson)
            {
                return new JsonResult(new { error = refused }) { StatusCode = StatusCodes.Status422UnprocessableEntity };
            }

            ModelState.Clear();
            AddError(DocumentFormBinder.LinePrefix + "." + nameof(DocumentLineForm.ItemId), refused);
            return await RedrawAsync(type, document, await BindAsync(type, document, ct, takeItem: false), ct, clear: false);
        }

        Line = taken;
        if (WantsJson)
        {
            return new JsonResult(new { line = taken, priceMissing = taken.PriceMissing ? T("doc.Error.PriceMissing") : null, priceHint = PriceHint(taken) });
        }

        return await RedrawAsync(type, document, await BindAsync(type, document, ct), ct);
    }, ct);

    /// <summary>The type of the record the lines belong to, for the history of a suggestion; null for the document.</summary>
    protected virtual string? TargetType => null;

    /// <summary>"Text vorschlagen" at the text of the line (C-06): what the line is and what stands there is asked about, no price; nothing is saved.</summary>
    public Task<IActionResult> OnPostSuggestAsync([FromQuery] string? act, [FromQuery] Guid? proposal, CancellationToken ct) => RunAsync(async (type, document) =>
    {
        var binding = await BindAsync(type, document, ct);
        return await TextSuggestions.AnswerAsync(
            this, Service<ITextSuggester>(), DocumentFormBinder.LinePrefix + "." + (Line.IsText ? nameof(DocumentLineForm.Name) : nameof(DocumentLineForm.Description)), act, proposal,
            () => new TextSuggestionInput(ProposalKind.LineText)
            {
                Language = document.Language,
                DocumentType = type.Name,
                Subject = Line.IsText ? document.Subject : Line.Name,
                Text = Line.IsText ? Line.Name : Line.Description,
                TargetType = TargetType ?? type.RecordType,
                TargetId = document.Id,
            },
            text =>
            {
                (Line.Name, Line.Description) = Line.IsText ? (text, Line.Description) : (Line.Name, text);
                binding = binding with { Line = Line.IsText ? binding.Line with { Name = text } : binding.Line with { Description = text } };
            },
            () => RedrawAsync(type, document, binding, ct),
            ct);
    }, ct);

    /// <summary>
    /// What saving would give, without saving: for the script as JSON (the amount, the price when it is the editor's and follows the quantity, the
    /// problems by the field of the page), else the page with the new amount.
    /// </summary>
    public Task<IActionResult> OnPostCalculateAsync(CancellationToken ct) => RunAsync(async (type, document) =>
    {
        var binding = await BindAsync(type, document, ct);
        if (!WantsJson)
        {
            return await RedrawAsync(type, document, binding, ct);
        }

        var line = await RepriceAsync(document, binding.Line, ct);
        var (calculated, id) = await CalculateAsync(document, line, ct);
        var errors = new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary();
        foreach (var (field, text) in binding.Errors)
        {
            errors.AddModelError(field, text);
        }

        if (calculated is not null)
        {
            DocumentFormBinder.AddLineProblems(errors, calculated.Problems, id);
        }

        var price = line.PriceSource is null || line.Kind == DocumentLineKind.Text ? null : DocumentFormat.Price(line.UnitPrice, Language);
        return new JsonResult(new
        {
            amount = AmountOf(calculated, id),
            unitPrice = price,
            autoPrice = price,
            priceSource = line.PriceSource,
            priceHint = PriceHint(DocumentFormBinder.Line(line, Language)),
            errors = errors.Where(e => e.Value is { Errors.Count: > 0 }).ToDictionary(e => e.Key, e => e.Value!.Errors[0].ErrorMessage),
        });
    }, ct);

    /// <summary>The items the picker offers (FORM-25): number and GTIN exactly, the name in part; the number is the name, the item name below it.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { CanWrite: true })
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Max(1, page ?? 1);
        var found = await Items.SearchAsync(q ?? string.Empty, Math.Min(number * DocumentEditPage.PickPageSize + 1, 100), null, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * DocumentEditPage.PickPageSize).Take(DocumentEditPage.PickPageSize)
                .Select(i => new { value = i.AppId.ToString("D"), name = i.Number + " \u00b7 " + i.Name, description = i.Name }),
            more = found.Count > number * DocumentEditPage.PickPageSize,
        });
    }

    // ------------------------------------------------------------------------------------------------------------- steps

    /// <summary>Runs a handler: type, right, the stored draft of the type (a document that is no longer a draft opens its view, which says after a post that nothing was saved).</summary>
    private async Task<IActionResult> RunAsync(Func<DocumentTypeDto, DocumentDto, Task<IActionResult>> handler, CancellationToken ct)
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
            var document = await LoadAsync(ct);
            if (document is null || document.TypeId != TypeId)
            {
                return NotFound();
            }

            if (document.Phase != DocumentPhase.Draft)
            {
                if (HttpMethods.IsPost(Request.Method) && !WantsJson)
                {
                    FlashError(T("doc.Editor.Fixed"));
                }

                return Redirect(DetailsHref(type, document.Id));
            }

            if (type.OnlyFromSource && LineId is null && !string.Equals(New, "text", StringComparison.OrdinalIgnoreCase))
            {
                FlashError(T("doc.Error.OnlyFromSource"));
                return Redirect(DocumentHref(type, document.Id, null));
            }

            if (LineId is { } lineId && document.Lines.All(l => l.Id != lineId))
            {
                FlashError(T("doc.Error.LineNotFound"));
                return Redirect(DocumentHref(type, document.Id, null));
            }

            var answer = await handler(type, document);

            // the save may have waited for the one who was issuing the document: the line is not drawn as a form then
            return answer is PageResult && HttpMethods.IsPost(Request.Method) ? await FixedAsync(type, document.Id, ct) ?? answer : answer;
        }
        catch (BizException ex) when (Refusal(ex) is { } refused && ex.Field is null)
        {
            return refused;
        }
        catch (BizException ex) when (Refusal(ex) is null || ex.Field is not null)
        {
            if (WantsJson)
            {
                return new JsonResult(new { error = T(ex.TextKey, [.. ex.Args]), field = DocumentFormBinder.LineFieldName(ex.Field) })
                {
                    StatusCode = StatusCodes.Status422UnprocessableEntity,
                };
            }

            FlashError(T(ex.TextKey, [.. ex.Args]));
            return await TypeAsync(ct) is { } known ? Redirect(DocumentHref(known, Id, null)) : NotFound();
        }
    }

    /// <summary>
    /// The page as a line: on the stored one (what the page does not carry stays), the kinds of the fields of the extensions; an item chosen but not
    /// taken yet (the script was too slow, or there is none) is taken first, so text, number, unit and price never belong to another item.
    /// </summary>
    private async Task<LineBinding> BindAsync(DocumentTypeDto type, DocumentDto document, CancellationToken ct, bool takeItem = true)
    {
        var stored = LineId is { } lineId ? DocumentInputs.From(document).Lines.FirstOrDefault(l => l.Id == lineId) : null;
        var binding = DocumentFormBinder.ToLine(Line, type, Language, stored, await KindsAsync(document, stored, ct));
        if (takeItem && binding.ItemChanged)
        {
            var (taken, refused) = await TakeItemAsync(type, document, Line, ct);
            if (taken is null)
            {
                // a number or an id nobody knows, a day without a tax rate: the line is not saved with the text and price of the item before
                return binding with { Errors = [.. binding.Errors, new(DocumentFormBinder.LinePrefix + "." + nameof(DocumentLineForm.ItemId), refused)] };
            }

            Line = taken;
            binding = DocumentFormBinder.ToLine(Line, type, Language, stored, await KindsAsync(document, stored, ct));
        }

        // a document that takes another one back has the quantities with the other sign: "2" means two back, and so does "-2" (V-09). The sign is
        // that of the line of the original: the stored one may be 0 or wrong
        if (binding.Line.Kind == DocumentLineKind.Item && document.CounterOfId is { } original && stored?.SourceLineId is { } source
            && (await Documents.GetAsync(original, ct))?.Lines.FirstOrDefault(l => l.Id == source) is { Quantity: not 0m } billed)
        {
            return binding with { Line = binding.Line with { Quantity = -Math.Sign(billed.Quantity) * Math.Abs(binding.Line.Quantity) } };
        }

        // so has a paper that takes something back by itself (W-04: the credit note of a supplier); a cost on it has a negative price, or the file itself
        // gave it a quantity above zero, which stays
        return binding.Line.Kind == DocumentLineKind.Item && type.TakesBack && document.Kind == DocumentKind.Regular && stored is not { Quantity: > 0m }
            ? binding with { Line = binding.Line with { Quantity = -Math.Abs(binding.Line.Quantity) } }
            : binding;
    }

    /// <summary>The kinds of the fields of the extensions of the line (none without extensions).</summary>
    private async Task<Func<string, LineFieldType?>> KindsAsync(DocumentDto document, DocumentLineInput? stored, CancellationToken ct)
    {
        if (Line.Ext.Count == 0)
        {
            return _ => null;
        }

        var fields = await ExtensionsAsync(document, stored ?? NewLine(), ct);
        var kinds = fields.GroupBy(f => f.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Field.Type, StringComparer.Ordinal);
        return key => kinds.TryGetValue(key, out var kind) ? kind : null;
    }

    /// <summary>The fields of the extensions of <paramref name="line"/> in the document.</summary>
    private async Task<IReadOnlyList<DocumentLineExtensionField>> ExtensionsAsync(DocumentDto document, DocumentLineInput line, CancellationToken ct)
    {
        if (!HasExtensions)
        {
            return [];
        }

        var input = DocumentInputs.From(document) with { Lines = [line] };
        var all = await Editor.LineFieldsAsync(TypeId, document.Id, input, ct);
        return all.Count > 0 ? all[0] : [];
    }

    /// <summary>The price of a line whose price is the editor's for its quantity now (a typed one stays).</summary>
    private async Task<DocumentLineInput> RepriceAsync(DocumentDto document, DocumentLineInput line, CancellationToken ct) =>
        line.PriceSource is null || line.ItemId is null
            ? line
            : (await Editor.RepriceAsync(TypeId, DocumentInputs.From(document) with { Lines = [line] }, ct: ct)).Lines[0];

    /// <summary>The document with <paramref name="line"/> in place of the stored one (or added), as the core works it out; null when it refuses.</summary>
    private async Task<(DocumentDto? Document, Guid Id)> CalculateAsync(DocumentDto document, DocumentLineInput line, CancellationToken ct)
    {
        var input = DocumentInputs.From(document);
        var id = LineId ?? Guid.CreateVersion7();
        var lines = input.Lines.ToList();
        var place = lines.FindIndex(l => l.Id == id);
        if (place >= 0)
        {
            lines[place] = line with { Id = id };
        }
        else
        {
            lines.Add(line with { Id = id });
        }

        try
        {
            return (await Documents.CalculateAsync(TypeId, input with { Lines = lines }, ct), id);
        }
        catch (BizException ex) when (Refusal(ex) is null)
        {
            AddError(DocumentFormBinder.LineFieldName(ex.Field), T(ex.TextKey, [.. ex.Args]));
            return (null, id);
        }
    }

    /// <summary>Draws the page again with what was posted (text that could not be read stays with its error) and the amount of the line.</summary>
    private async Task<IActionResult> RedrawAsync(DocumentTypeDto type, DocumentDto document, LineBinding binding, CancellationToken ct, bool clear = true)
    {
        if (clear)
        {
            ModelState.Clear();
        }

        foreach (var (field, text) in binding.Errors)
        {
            ModelState.AddModelError(field, text);
        }

        var line = await RepriceAsync(document, binding.Line, ct);
        if (line.PriceSource is not null && line.Kind == DocumentLineKind.Item && binding.Errors.All(e => !e.Key.EndsWith(nameof(DocumentLineForm.UnitPrice), StringComparison.Ordinal)))
        {
            Line.UnitPrice = Line.AutoPrice = DocumentFormat.Price(line.UnitPrice, Language);
            Line.PriceSource = line.PriceSource;
        }

        await ShowAsync(type, document, line, ct);

        // nothing of this post is stored: leaving the page asks first
        View!.Unsaved = true;
        return Page();
    }

    /// <summary>Somebody saved the document meanwhile: nothing was saved, the page shows the line as it is stored now (or as typed, when it is new).</summary>
    private async Task<IActionResult> ConflictAsync(DocumentTypeDto type, DocumentDto old, LineBinding binding, CancellationToken ct)
    {
        // what was typed stays in the form beside the message; the next save stores it on the document as it is now
        var current = await LoadAsync(ct) ?? old;
        ModelState.Clear();
        AddError(null, T("doc.Line.Conflict"));
        Revision = current.Revision;
        await ShowAsync(type, current, binding.Line, ct);
        View!.Unsaved = true;
        return Page();
    }

    /// <summary>Fills <see cref="View"/>: the choices, the fields of the extensions, the amount of the line as the core works it out.</summary>
    private async Task ShowAsync(DocumentTypeDto type, DocumentDto document, DocumentLineInput line, CancellationToken ct)
    {
        var taxes = Service<ITaxProfiles>();
        var profile = await taxes.ForCompanyAsync(ct);

        // what an item can propose here is among the choices, also a case that is switched off
        var supply = SupplyCases.Of(profile, await taxes.SituationAsync(type.Direction, document.Contact, ct: ct));
        var cases = profile.Offered(type.Direction, line.TaxCase, supply.Goods, supply.Service);
        var day = SupplyDay.Of(document.DocumentDate, document.SupplyDate, document.SupplyDateTo);
        var classes = profile.Rates.Where(r => r.Country == profile.Country).Select(r => r.RateClass).Distinct(StringComparer.Ordinal).ToList();
        if (line.RateClass is { } own && !classes.Contains(own))
        {
            classes.Add(own);
        }

        var (calculated, id) = await CalculateAsync(document, line, ct);
        var place = LineId is { } lineId ? document.Lines.ToList().FindIndex(l => l.Id == lineId) + 1 : document.Lines.Count + 1;
        View = new DocumentLineView
        {
            Type = type,
            Document = document,
            Form = Line,
            LineId = LineId,
            Position = place,
            NextLine = NextLine(document, LineId),
            New = LineId is null ? (Line.IsText ? "text" : "item") : null,
            Revision = Revision,
            Language = Language,
            Href = Request.Path.Value ?? string.Empty,
            DocumentHref = DocumentHref(type, document.Id, LineId),
            ListHref = ListHref(type),
            Amount = AmountOf(calculated, id),
            UnitPrice = line.UnitPrice,
            UnitPriceLabel = UnitPriceLabel(document),
            Unit = line.Unit,
            PriceHint = PriceHint(Line),
            TaxCases = [new Choice(string.Empty, T("doc.Line.TaxCase.Document")), .. cases.Select(c => new Choice(c.Key, TaxTexts.Get(TaxTexts.CaseName(c.Key), Language)))],
            RateClasses =
            [
                .. classes.Select(c => new Choice(
                    c,
                    profile.Rate(c, day) is { } rate ? DocumentFormat.PercentSign(rate.Percent, Language) : TaxTexts.Get(TaxTexts.ClassName(c), Language),
                    TaxTexts.Get(TaxTexts.ClassName(c), Language))),
            ],
            FieldChoices = line.Kind == DocumentLineKind.Text ? new Dictionary<string, IReadOnlyList<Choice>>() : await ChoicesAsync(type.LineFields, [line.Fields], ct),
            Extensions = line.Kind == DocumentLineKind.Text ? [] : await ExtensionsAsync(document, line with { Id = LineId }, ct),
            ItemsAvailable = Items.Available,
            ItemLabel = line.ItemNumber is { } number ? number + (line.Name is { } name ? " \u00b7 " + name : string.Empty) : null,
        };
    }

    /// <summary>The item chosen in <paramref name="line"/> (an id; without the script a number) with the price that fits, as the form of the line.</summary>
    private async Task<(DocumentLineForm? Taken, string Refused)> TakeItemAsync(DocumentTypeDto type, DocumentDto document, DocumentLineForm line, CancellationToken ct)
    {
        var unknown = T("doc.Error.ItemNotFound");
        var picked = line.ItemId?.Trim();
        Guid? item = Guid.TryParse(picked, out var given) ? given : null;
        if (item is null && !string.IsNullOrEmpty(picked))
        {
            var found = await Items.SearchAsync(picked, 5, null, ct);
            item = (found.FirstOrDefault(i => string.Equals(i.Number, picked, StringComparison.OrdinalIgnoreCase)) ?? (found.Count == 1 ? found[0] : null))?.AppId;
        }

        if (item is null)
        {
            return (null, unknown);
        }

        var quantity = DocumentFormat.TryRead(line.Quantity, Language, out var q) && q != 0m ? q : 1m;

        // the margin scheme and the case for goods or services come and go with the item; every other case is the person's
        var input = DocumentInputs.From(document);
        var chosen = string.IsNullOrEmpty(line.TaxCase) || line.TaxCase == TaxCaseKeys.Margin || await WasProposedAsync(input, line, ct) ? null : line.TaxCase;

        // a tax case somebody chose at the line counts like that of the document: under an export no margin scheme is proposed (E-01)
        if (chosen is not null)
        {
            input = input with { TaxCase = chosen };
        }

        DocumentLineInput resolved;
        try
        {
            resolved = await Editor.ResolveLineAsync(TypeId, input, item.Value, quantity, null, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return (null, unknown);
        }
        catch (BizException ex) when (ex.Code == TaxProblems.RateMissing)
        {
            // a price that cannot be converted on the day of the document: the line stays as typed, the message at the item
            return (null, T(ex.TextKey, [.. ex.Args]));
        }

        // another item replaces text, description, number, unit, rate and price of the one before; quantity, discount and the rest stay the person's
        // what the page drew stays the measure of what is saved (data of a module that is off is kept); an emptied quantity is named, never 1
        var taken = DocumentFormBinder.Line(resolved, Language);
        if (type.IsReceived)
        {
            var paper = OnPaper(line, taken, await FilledAsync(document, line, ct));
            paper.TaxCase = chosen ?? resolved.TaxCase;
            return (paper, unknown);
        }

        taken.Drawn = line.Drawn;

        // the price of a supplier is for a least quantity (W-03): a smaller one becomes that
        taken.Quantity = resolved.Quantity == quantity ? line.Quantity : DocumentFormat.Number(resolved.Quantity, Language);
        taken.DiscountPercent = line.DiscountPercent;

        taken.TaxCase = resolved.TaxCase == TaxCaseKeys.Margin ? resolved.TaxCase : chosen ?? resolved.TaxCase;
        taken.Fields = resolved.Fields is null ? line.Fields : new Dictionary<string, string?>(line.Fields.Concat(taken.Fields).GroupBy(f => f.Key).Select(g => g.Last()), StringComparer.Ordinal);
        taken.Ext = line.Ext;
        taken.SourceLineId = line.SourceLineId;
        return (taken, unknown);
    }

    /// <summary>
    /// The item on a line of a paper of a partner (W-04): it only says what the line is about, so what the paper states stays and the item fills what is empty.
    /// Otherwise the agreed price would take the place of the billed one, and nobody would see the difference. On a new line nobody stated what the empty line
    /// began with, nor what the item chosen before (<paramref name="before"/>) filled in: that follows the item.
    /// </summary>
    private DocumentLineForm OnPaper(DocumentLineForm line, DocumentLineForm item, DocumentLineForm? before)
    {
        static string Plain(string? text) => (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        string? Stated(string? stated, string? other, string? filled) =>
            string.IsNullOrWhiteSpace(stated) || (before is not null && Plain(stated) == Plain(filled)) ? other : stated;

        // the price MatBiz proposed before is no stated one, and a new line begins with 0
        var priced = !string.IsNullOrWhiteSpace(line.UnitPrice) && !(line.AutoPrice is { Length: > 0 } auto && auto == line.UnitPrice)
            && !(LineId is null && DocumentFormat.TryRead(line.UnitPrice, Language, out var price) && price == 0m);
        var fields = new Dictionary<string, string?>(line.Fields, StringComparer.Ordinal);
        foreach (var (key, value) in item.Fields)
        {
            fields[key] = Stated(fields.GetValueOrDefault(key), value, before?.Fields.GetValueOrDefault(key));
        }

        var rated = LineId is not null || (line.RateClass != NewLine().RateClass && !string.IsNullOrEmpty(Stated(line.RateClass, null, before?.RateClass)));
        (item.Drawn, item.Quantity, item.DiscountPercent, item.RateClass) = (line.Drawn, line.Quantity, line.DiscountPercent, rated ? line.RateClass : item.RateClass);
        (item.Name, item.Description, item.Unit) =
            (Stated(line.Name, item.Name, before?.Name), Stated(line.Description, item.Description, before?.Description), Stated(line.Unit, item.Unit, before?.Unit));
        if (priced)
        {
            (item.UnitPrice, item.AutoPrice, item.PriceSource, item.PriceMissing) = (line.UnitPrice, null, null, false);
        }

        (item.Fields, item.Ext, item.SourceLineId) = (fields, line.Ext, line.SourceLineId);
        return item;
    }

    /// <summary>Whether the tax case of <paramref name="line"/> is only what the item chosen before brought along.</summary>
    private async Task<bool> WasProposedAsync(DocumentInput input, DocumentLineForm line, CancellationToken ct)
    {
        if (!Guid.TryParse(line.FilledBy, out var before))
        {
            return false;
        }

        try
        {
            return (await Editor.ResolveLineAsync(TypeId, input, before, 1m, null, ct)).TaxCase == line.TaxCase;
        }
        catch (BizException ex) when (ex.Code == "not_found" || ex.Code == TaxProblems.RateMissing)
        {
            // the item is gone: nobody can tell any more, so the case stays
            return false;
        }
    }

    /// <summary>
    /// What the item chosen before wrote into a new line; null for a stored one: there the same words can stand on the paper itself, however the item was found.
    /// </summary>
    private async Task<DocumentLineForm?> FilledAsync(DocumentDto document, DocumentLineForm line, CancellationToken ct)
    {
        if (LineId is not null || !Guid.TryParse(line.FilledBy, out var before))
        {
            return null;
        }

        try
        {
            return DocumentFormBinder.Line(await Editor.ResolveLineAsync(TypeId, DocumentInputs.From(document), before, 1m, null, ct), Language);
        }
        catch (BizException ex) when (ex.Code == "not_found" || ex.Code == TaxProblems.RateMissing)
        {
            // deleted meanwhile: what it wrote cannot be told from what a person typed, and stays
            return null;
        }
    }

    /// <summary>Where the price came from: nothing for the sales price, the special price or the source; "eigener Preis" for a typed one.</summary>
    private string? PriceHint(DocumentLineForm line)
    {
        var automatic = !string.IsNullOrEmpty(line.AutoPrice) && line.AutoPrice == line.UnitPrice;
        // an agreed price comes with its source (doc.Line.Agreed): the core decides it by the stored chain, while the line has the item of its source line
        return line.PriceMissing ? null
            : automatic ? (string.IsNullOrEmpty(line.PriceSource) ? null : line.PriceSource)
            : !string.IsNullOrEmpty(line.ItemId) && !string.IsNullOrEmpty(line.UnitPrice) ? T("doc.Price.Typed") : null;
    }

    private string AmountOf(DocumentDto? calculated, Guid id) =>
        calculated?.Lines.FirstOrDefault(l => l.Id == id) is { Kind: DocumentLineKind.Item } line
            ? DocumentFormat.Money(line.Amount, calculated.Currency, Language)
            : string.Empty;

    /// <summary>The line after <paramref name="line"/> in the document; null after the last one and for a new line.</summary>
    private static Guid? NextLine(DocumentDto document, Guid? line) =>
        line is null ? null : document.Lines.SkipWhile(l => l.Id != line).Skip(1).Select(l => (Guid?)l.Id).FirstOrDefault();

    private DocumentLineInput NewLine() => string.Equals(New, "text", StringComparison.OrdinalIgnoreCase)
        ? new DocumentLineInput { Kind = DocumentLineKind.Text }
        : new DocumentLineInput { Kind = DocumentLineKind.Item, Quantity = 1m, RateClass = "standard" };
}
