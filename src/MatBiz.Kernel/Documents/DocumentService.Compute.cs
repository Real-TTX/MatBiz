using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents;

/// <summary>The computation of a document: the input onto the record, the tax per line, totals, problems, and the record as a DTO.</summary>
internal sealed partial class DocumentService
{
    private const decimal MaxQuantity = 99_999_999_999m;

    private const decimal MaxPrice = 99_999_999_999_999m;

    private const decimal MaxAmount = 9_999_999_999_999_999m;

    /// <summary>The most characters of a text of the head (before and after the lines) and of the description of a line: about three pages.</summary>
    private const int MaxText = 10_000;

    /// <summary>The longest reason of a transition (<see cref="Document.StateReason"/>).</summary>
    private const int MaxReason = 1000;

    /// <summary>The codes of the problems of the core.</summary>
    internal static class Codes
    {
        public const string LinesMissing = "lines_missing";
        public const string PeriodLocked = Data.PeriodGuard.Locked;
        public const string PeriodLate = "period_late";
        public const string DateTooEarly = "date_too_early";
        public const string BuyerVatIdByAmount = "tax_buyer_vat_id_amount";
        public const string PostalCodeCountry = "address_postal_code_country";
        public const string NoTaxProfile = "tax_no_profile";
        public const string LineNameMissing = "line_name_missing";
        public const string ContactMissing = "contact_missing";
        public const string AddressMissing = "address_missing";
        public const string FieldRequired = "field_required";
        public const string FieldInvalid = "field_invalid";
        public const string TaxSupplyUnclear = "tax_supply_unclear";
        public const string TaxLineOnly = "tax_line_only";
        public const string QuantityExceedsOpen = "quantity_exceeds_open";
        public const string CounterLineUnknown = "counter_line_unknown";
        public const string SourceLineUnknown = "source_line_unknown";
        public const string CounterQuantitySign = "counter_quantity_sign";
        public const string SourceCancelled = "source_cancelled";
        public const string DiscountExceedsSource = "discount_exceeds_source";
        public const string DiscountLeft = "discount_left";
        public const string SupplyRateChanges = "supply_rate_changes";

        // W-04: how the amounts of a partner's paper fit its lines
        public const string StatedRounded = "stated_rounded";
        public const string StatedDiffers = "stated_differs";
        public const string StatedUnusable = "stated_unusable";
        public const string StatedLineDiffers = "stated_line_differs";
    }

    /// <summary>
    /// Puts <paramref name="input"/> onto <paramref name="document"/> (a draft): the head, the fields of the type, the lines by their id (a line
    /// that is no longer there is removed). Numbers are cut to the places of their columns; what cannot be stored is refused (<c>invalid</c>),
    /// a field of the type with a wrong value is left out and named as a problem.
    /// </summary>
    private async Task<List<DocumentProblemDto>> ApplyAsync(Document document, DocumentInput input, DocumentTypeDefinition type, CancellationToken ct)
    {
        var problems = new List<DocumentProblemDto>();
        var company = await CompanyAsync(ct);
        if (document.Kind != DocumentKind.Regular)
        {
            input = await AsOriginalAsync(document, input, ct);
        }
        else if (!type.ShowPrices || type.OnlyFromSource)
        {
            input = AsStored(document, input, type);
        }

        Check(input.Lines is null || input.Lines.Count <= MaxLines, nameof(DocumentInput.Lines), "doc.Error.TooManyLines", MaxLines);
        Check((input.DiscountPercent ?? 0m) == 0m || (input.DiscountAmount ?? 0m) == 0m, nameof(DocumentInput.DiscountAmount), "doc.Error.DiscountBoth");
        Check(input.DiscountPercent is null || (input.DiscountPercent >= 0m && input.DiscountPercent <= 100m), nameof(DocumentInput.DiscountPercent), "doc.Error.Percent");
        Check(input.DiscountAmount is null || Math.Abs(input.DiscountAmount.Value) <= MaxAmount, nameof(DocumentInput.DiscountAmount), "doc.Error.TooLarge");
        Check(input.IntroText is not { Length: > MaxText }, nameof(DocumentInput.IntroText), "doc.Error.TooLong", MaxText);
        Check(input.ClosingText is not { Length: > MaxText }, nameof(DocumentInput.ClosingText), "doc.Error.TooLong", MaxText);
        Check(input.CashDiscountPercent is >= 0m and <= 100m, nameof(DocumentInput.CashDiscountPercent), "doc.Error.Percent");
        Check(input.PaymentTermDays is >= 0 and <= 3650, nameof(DocumentInput.PaymentTermDays), "doc.Error.Days");
        Check(input.CashDiscountDays is >= 0 and <= 3650, nameof(DocumentInput.CashDiscountDays), "doc.Error.Days");
        Check(input.Currency is null || (input.Currency.Trim().Length == 3 && input.Currency.Trim().All(char.IsAsciiLetter)), nameof(DocumentInput.Currency), "doc.Error.Currency");
        Check(input.SupplyDateTo is null || input.SupplyDate is null || input.SupplyDateTo >= input.SupplyDate, nameof(DocumentInput.SupplyDateTo), "doc.Error.SupplyPeriod");
        Check(input.EInvoiceFormat is null or EInvoiceFormat.None || type.SupportsEInvoice, nameof(DocumentInput.EInvoiceFormat), "doc.Error.EInvoiceNotSupported");
        Check(input.EInvoiceFormat is null || Enum.IsDefined(input.EInvoiceFormat.Value), nameof(DocumentInput.EInvoiceFormat), "doc.Error.EInvoiceFormat");
        Check(Clean(input.BuyerReference) is not { Length: > EInvoiceFormats.BuyerReferenceLength }, nameof(DocumentInput.BuyerReference), "doc.Error.TooLong", EInvoiceFormats.BuyerReferenceLength);
        Check(input.Stated is null || type.IsReceived, nameof(DocumentInput.Stated), "doc.Error.StatedNotSupported");

        // the proposal of the tax case follows what the document sells, and whom to; what a person chose stays
        if (document.Kind == DocumentKind.Regular)
        {
            input = document.Id == 0 ? input : await Supply.FollowAsync(type, Read<DocumentPartyDto>(document.Contact), input, ct);
            input = await Supply.SettleAsync(type, input, ct);
        }

        var party = input.Contact is null ? null : input.Contact with { Country = Clean(input.Contact.Country)?.ToUpperInvariant(), VatId = Clean(input.Contact.VatId) };
        document.DocumentDate = input.DocumentDate ?? document.DocumentDate;
        document.SupplyDate = input.SupplyDate;
        document.SupplyDateTo = input.SupplyDateTo;
        document.ValidUntil = input.ValidUntil;
        document.ContactAppId = input.ContactId;
        // what the buyer reference was before this input: the previous contact's, or one typed by hand (V-08)
        var previousReference = document.BuyerReference;
        var previousContactReference = Clean(Read<DocumentPartyDto>(document.Contact)?.BuyerReference);
        document.Contact = Json(party);
        document.ContactName = Cut(Clean(party?.Name), Document.TextLength);
        document.BillingAddress = Json(input.BillingAddress);
        document.ShippingAddress = Json(input.ShippingAddress);
        // a stored draft keeps its currency when the input names none (X-04: the company may have changed its currency since); a new one takes the company's
        document.Currency = (Clean(input.Currency) ?? (document.Id == 0 ? company.Currency : document.Currency)).ToUpperInvariant();
        document.PriceMode = input.PriceMode;
        document.TaxCase = Clean(input.TaxCase);
        document.ExemptionReason = Cut(Clean(input.ExemptionReason), 1000);
        // a reference that was only the previous contact's follows the new contact even when a client sends it back; one typed by hand stays
        var givenReference = Clean(input.BuyerReference);
        if (givenReference is not null && givenReference == previousReference && previousReference == previousContactReference)
        {
            givenReference = null;
        }

        document.BuyerReference = givenReference ?? Cut(Clean(party?.BuyerReference), EInvoiceFormats.BuyerReferenceLength);
        document.EInvoiceFormat = input.EInvoiceFormat ?? (type.EInvoiceByContact ? EInvoiceDefault(party, document.BuyerReference) : EInvoiceFormat.None);
        document.DiscountPercent = input.DiscountPercent is { } percent && percent != 0m ? Rounding.Commercial(percent, 2) : null;
        document.DiscountAmount = input.DiscountAmount is { } amount && amount != 0m ? Rounding.Commercial(amount, 2) : null;
        document.DiscountLabel = Cut(Clean(input.DiscountLabel), Document.TextLength);
        document.PaymentTermDays = input.PaymentTermDays;
        document.CashDiscountPercent = Rounding.Commercial(input.CashDiscountPercent, 2);
        document.CashDiscountDays = input.CashDiscountDays;
        document.DueDate = input.DueDate ?? DocumentMath.DueDate(document.DocumentDate, document.PaymentTermDays);
        document.Reference = Cut(Clean(input.Reference), Document.TextLength);
        document.Subject = Cut(Clean(input.Subject), Document.TextLength);
        document.IntroText = Clean(input.IntroText);
        document.ClosingText = Clean(input.ClosingText);
        document.Language = Clean(input.Language) is { } language ? Texts.BizLanguages.Normalize(language) : Texts.BizLanguages.Normalize(party?.Language ?? company.Language);
        var marked = document.Kind == DocumentKind.Regular && type.Fields.Any(f => f.Key == Contracts.Purchasing.PurchasingDocuments.TermsFrom) ? Editing.ReceivedTerms.Marked(input) : input;
        document.Fields = FieldsJson(WithFixed(document, marked.Fields, type), type.Fields, problems, null, "Fields");
        if (document.Kind == DocumentKind.Regular)
        {
            document.Stated = Json(StatedOf(input.Stated));
        }

        var existing = document.Lines.ToDictionary(l => l.AppId);
        var kept = new List<DocumentLine>();
        var position = 0;
        foreach (var lineInput in input.Lines ?? [])
        {
            Check(Math.Abs(lineInput.Quantity) <= MaxQuantity, "Lines.Quantity", "doc.Error.TooLarge");
            Check(Math.Abs(lineInput.UnitPrice) <= MaxPrice, "Lines.UnitPrice", "doc.Error.TooLarge");
            Check(lineInput.DiscountPercent is >= 0m and <= 100m, "Lines.DiscountPercent", "doc.Error.Percent");
            Check(lineInput.Description is not { Length: > MaxText }, "Lines.Description", "doc.Error.TooLong", MaxText);
            var line = lineInput.Id is { } id && existing.Remove(id, out var found) ? found : null;
            var isNew = line is null;
            if (line is null)
            {
                line = new DocumentLine
                {
                    AppId = lineInput.Id is { } chosen && chosen != Guid.Empty && kept.All(k => k.AppId != chosen) ? chosen : Guid.CreateVersion7(),
                    Document = document,
                };
                document.Lines.Add(line);
            }

            var isText = lineInput.Kind == DocumentLineKind.Text;
            line.StatedAmount = StatedAmountOf(line, lineInput, type, keep: isNew || document.Kind != DocumentKind.Regular);
            line.Position = ++position;
            line.Kind = lineInput.Kind;
            line.ItemAppId = isText ? null : lineInput.ItemId;
            line.ItemNumber = isText ? null : Cut(Clean(lineInput.ItemNumber), Document.KeyLength);
            line.Name = Cut(Clean(lineInput.Name), 1000) ?? string.Empty;
            line.Description = Clean(lineInput.Description);
            line.Quantity = isText ? 0m : Rounding.Commercial(lineInput.Quantity, 3);
            line.Unit = isText ? null : Cut(Clean(lineInput.Unit), 40);
            line.UnitPrice = isText ? 0m : Rounding.Commercial(lineInput.UnitPrice, 4);
            line.DiscountPercent = isText ? 0m : Rounding.Commercial(lineInput.DiscountPercent, 2);

            // a counter document keeps the decisions of its original
            if (document.Kind == DocumentKind.Regular || line.SourceLineAppId is null)
            {
                line.TaxCaseOwn = Clean(lineInput.TaxCase) is not null;
                line.TaxCase = Clean(lineInput.TaxCase);
                line.RateClass = isText ? null : Clean(lineInput.RateClass) ?? TaxRateClasses.Standard;
            }

            line.Fields = FieldsJson(lineInput.Fields, type.LineFields, problems, line.AppId, "Lines.Fields");
            line.Extensions = lineInput.Extensions is { Count: > 0 } data ? JsonSerializer.Serialize(data, BizJson.Options) : null;
            kept.Add(line);
        }

        // a line that is gone is deleted (softly) and leaves the document; the relationship deletes on the client only (ClientCascade)
        foreach (var gone in existing.Values)
        {
            if (db.Entry(gone).State != EntityState.Detached)
            {
                db.Remove(gone);
            }

            document.Lines.Remove(gone);
        }

        return problems;
    }

    /// <summary>
    /// What a person may change of a counter document: buyer with both addresses, currency, price mode, tax case, discount and the prices of
    /// the lines stay those of the original, whatever the input says (an e-invoice names the buyer from the billing address). A counter
    /// document takes quantities back, it never changes a price: cancelling and writing the document anew does that. Prices and tax come from
    /// the lines of the original each time, for a line sent as text in between lost its own.
    /// A buyer reference (Leitweg-ID) may be corrected; one the client leaves out stays that of the original, also when it was typed by hand.
    /// So does the date of supply: without one the correction would name the day of its own issue.
    /// </summary>
    private async Task<DocumentInput> AsOriginalAsync(Document document, DocumentInput input, CancellationToken ct)
    {
        var sources = document.Lines.Select(l => l.SourceLineAppId).OfType<Guid>().ToList();
        var originals = await db.Set<DocumentLine>().AsNoTracking().Where(l => sources.Contains(l.AppId)).ToDictionaryAsync(l => l.AppId, ct);
        var lines = new Dictionary<Guid, DocumentLine>();
        foreach (var line in document.Lines)
        {
            if (line.SourceLineAppId is { } source && originals.TryGetValue(source, out var original))
            {
                lines[line.AppId] = original;
                line.TaxCaseOwn = original.TaxCaseOwn;
                line.TaxCase = original.TaxCase;
                line.RateClass = original.RateClass;
                SetDecision(line, original.Decision);
            }
        }

        return input with
        {
            ContactId = document.ContactAppId,
            Contact = Read<DocumentPartyDto>(document.Contact),
            BillingAddress = Read<DocumentAddressDto>(document.BillingAddress),
            ShippingAddress = Read<DocumentAddressDto>(document.ShippingAddress),
            Currency = document.Currency,
            PriceMode = document.PriceMode,
            TaxCase = document.TaxCase,
            ExemptionReason = document.ExemptionReason,
            EInvoiceFormat = input.EInvoiceFormat ?? document.EInvoiceFormat,
            BuyerReference = Clean(input.BuyerReference) ?? document.BuyerReference,
            // a pair: the end a client sends never meets the beginning of the original
            SupplyDate = input.SupplyDate ?? document.SupplyDate,
            SupplyDateTo = input.SupplyDate is null ? document.SupplyDateTo : input.SupplyDateTo,
            DiscountPercent = document.DiscountPercent,
            DiscountAmount = document.DiscountAmount,
            Lines =
            [
                .. (input.Lines ?? []).Select(l => l.Id is { } id && lines.TryGetValue(id, out var original)
                    ? l with { UnitPrice = original.UnitPrice, DiscountPercent = original.DiscountPercent, StatedAmount = StatedShare(original, l.Quantity) }
                    : l),
            ],
        };
    }

    /// <summary>
    /// Works out a draft (or a document being issued) as of now: the tax case of each line (its own, else the document's, which the engine
    /// suggests when it is missing), the decision at the date of supply, the amounts and totals, the notes, the problems of the core, of the
    /// tax engine, of the extensions of lines (<paramref name="stage"/>) and of the validators of the modules that are on.
    /// </summary>
    private async Task<List<DocumentProblemDto>> ComputeAsync(Document document, DocumentTypeDefinition type, LineStage stage, IReadOnlyList<DocumentProblemDto> inputProblems, CancellationToken ct)
    {
        var problems = new List<DocumentProblemDto>(inputProblems);
        WithoutForeignDates(document, type);
        document.PartnerNumber = PartnerNumberOf(document, type);
        var profile = _profile = await taxes.ForCompanyAsync(ct);
        var party = Read<DocumentPartyDto>(document.Contact);
        var situation = await taxes.SituationAsync(type.Direction, party, ct: ct);
        if (document.TaxCase is null && document.Kind == DocumentKind.Regular)
        {
            // where what is sold does not decide (ApplyAsync): the case of the type, the one for goods where nobody sees one
            document.TaxCase = profile.Case(type.DefaultTaxCase)?.Key ?? TaxEngine.Suggest(profile, situation);
        }

        // a counter document keeps the case of its original: what was issued is not judged again by rules that only judge the case (X-04: a
        // cancellation always goes through, even when a rule came after the original)
        var supplyDate = SupplyDay.Of(document.DocumentDate, document.SupplyDate, document.SupplyDateTo);
        var cases = new List<(string? Case, Guid? Line)>();
        if (document.Kind == DocumentKind.Regular)
        {
            cases.Add((document.TaxCase, null));
            if (type.ShowPrices && profile.Case(document.TaxCase) is { } headCase && headCase.Requires.HasFlag(TaxRequirement.LineOnly))
            {
                Add(problems, Codes.TaxLineOnly, nameof(DocumentInput.TaxCase), null);
            }
        }

        foreach (var line in document.Lines.OrderBy(l => l.Position))
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                line.TaxCase = null;
                line.TaxCaseOwn = false;
                line.RateClass = null;
                SetDecision(line, null);
                line.Amount = 0m;
                continue;
            }

            if (string.IsNullOrWhiteSpace(line.Name))
            {
                Add(problems, Codes.LineNameMissing, "Lines.Name", line.AppId);
            }

            var fixedDecision = document.Kind != DocumentKind.Regular && line.SourceLineAppId is not null ? line.Decision : null;
            if (fixedDecision is null)
            {
                var caseKey = line.TaxCaseOwn ? line.TaxCase : document.TaxCase;
                var decided = TaxEngine.Decide(profile, caseKey, line.RateClass, supplyDate, party?.Country);
                line.TaxCase = caseKey;
                SetDecision(line, decided.Value);
                if (decided.Problem is { } problem)
                {
                    // on a document without prices nobody sees or mends the tax: the bill made from it asks
                    if (type.ShowPrices)
                    {
                        Add(problems, problem.Code, "Lines." + problem.Field, line.AppId);
                    }
                }
                else if (line.TaxCaseOwn)
                {
                    cases.Add((caseKey, line.AppId));
                }

                // a period with an end alone begins on the date of the document, as at the issue
                if (type.ShowPrices && document.Kind == DocumentKind.Regular
                    && TaxEngine.RateChanges(profile, caseKey, line.RateClass, document.SupplyDate ?? document.DocumentDate, supplyDate, party?.Country))
                {
                    Notice(problems, Codes.SupplyRateChanges, nameof(DocumentInput.SupplyDateTo));
                }
            }

            line.Amount = line.StatedAmount ?? DocumentMath.LineAmount(line.Quantity, line.UnitPrice, line.DiscountPercent);
            Check(Math.Abs(line.Amount) <= MaxAmount, "Lines", "doc.Error.AmountTooLarge");
            if (line.StatedAmount is not null && document.Kind == DocumentKind.Regular && !StatedTotals.LineFits(line.Amount, line.Quantity, line.UnitPrice, line.DiscountPercent))
            {
                LineNotice(problems, Codes.StatedLineDiffers, "Lines.UnitPrice", line.AppId,
                    Money(line.Amount, document), Money(DocumentMath.LineAmount(line.Quantity, line.UnitPrice, line.DiscountPercent), document));
            }
        }

        foreach (var (caseKey, lineId) in cases.Where(c => c.Case is not null && type.ShowPrices).DistinctBy(c => c.Case))
        {
            foreach (var problem in TaxEngine.Check(profile, caseKey, situation, document.ExemptionReason))
            {
                Add(problems, problem.Code, problem.Field is null ? nameof(DocumentInput.TaxCase) : TaxField(problem.Field), lineId);
            }
        }

        await SupplyNoticeAsync(document, type, SupplyCases.Of(profile, situation), problems, ct);

        if (document.Kind != DocumentKind.Regular)
        {
            document.DiscountAmount = await CounterDiscountAsync(document, ct);
        }
        else if (!document.IsFixed && type is { ShowPrices: false, OnlyFromSource: true })
        {
            await ShareDiscountAsync(document, type, ct);
        }

        var totals = TotalsOf(
            document.Lines.Where(l => l.Decision is not null).Select(l => new DocumentAmount(l.Decision!, l.Amount)),
            document.PriceMode,
            document.DiscountPercent,
            document.DiscountAmount,
            profile);
        if (type.IsReceived)
        {
            totals = await StatedAsync(document, totals, problems, ct);
        }

        document.LinesTotal = totals.LinesTotal;
        document.DiscountTotal = totals.Discount;
        document.NetTotal = totals.Net;
        document.TaxTotal = totals.Tax;
        document.GrossTotal = totals.Gross;
        document.TaxLines = JsonSerializer.Serialize(totals.TaxLines, BizJson.Options);

        await JudgeDaysAsync(document, type, problems, ct);

        // what the core needs before the issue
        if (!document.Lines.Any(l => l.Kind == DocumentLineKind.Item))
        {
            Add(problems, Codes.LinesMissing, nameof(DocumentInput.Lines), null);
        }

        // somebody has to be named, the contact or its address; what takes back an issued document goes through with the names of that one
        var address = Read<DocumentAddressDto>(document.BillingAddress);
        if (type.NeedsContact && string.IsNullOrWhiteSpace(party?.Name)
            && (document.ContactAppId is null || (document.Kind == DocumentKind.Regular && string.IsNullOrWhiteSpace(address?.Name))))
        {
            Add(problems, Codes.ContactMissing, nameof(DocumentInput.Contact), null);
        }

        // goods go to the address for shipping, when there is one
        var toShipping = type.MovesGoods && !type.ShowPrices && !string.IsNullOrWhiteSpace(document.ShippingAddress);
        if (type.NeedsContact && !type.IsReceived && string.IsNullOrWhiteSpace((toShipping ? Read<DocumentAddressDto>(document.ShippingAddress) : address)?.City))
        {
            Add(problems, Codes.AddressMissing, type.MovesGoods && !type.ShowPrices ? nameof(DocumentInput.ShippingAddress) : nameof(DocumentInput.BillingAddress), null);
        }

        await CountryNoticesAsync(document, type, profile, party, address, totals, problems, ct);

        RequiredFields(problems, document.Fields, type.Fields, null, "Fields");
        foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item))
        {
            RequiredFields(problems, line.Fields, type.LineFields, line.AppId, "Lines.Fields");
        }

        await QuantityProblemsAsync(document, type, problems, ct);
        await DiscountNoticesAsync(document, type, problems, ct);

        // the extensions of lines of the modules that are on (K-13): their data lie at the line by their id
        var scope = new LineScope(type.Id, type.MovesGoods);
        foreach (var line in document.Lines.OrderBy(l => l.Position))
        {
            var data = Read<Dictionary<string, JsonElement>>(line.Extensions);
            var result = await extensions.ValidateAllAsync(scope, new LineContext(type.Id, document.AppId, line.AppId, line.ItemAppId, line.Quantity), data, stage, ct);
            line.Extensions = result.Data.Count > 0 ? JsonSerializer.Serialize(result.Data, BizJson.Options) : null;
            foreach (var (field, error) in result.Errors)
            {
                problems.Add(new DocumentProblemDto(error.Code ?? field, field, line.AppId, true, T(error.TextKey, [.. error.Args])));
            }
        }

        // the validators of the modules that are on
        var validators = RecordParts.Of<DocumentValidatorDefinition>(modules, RequireCompany(), d => d.ModuleId);
        if (validators.Count > 0)
        {
            var context = new DocumentValidationContext(type, ToDto(document, type, problems), stage, problems, (key, args) => T(key, args), token => SourcesAsync(document, token));
            foreach (var validator in validators)
            {
                await RecordParts.Make<IDocumentValidator>(services, validator.Implementation).ValidateAsync(context, ct);
            }
        }

        return problems;
    }

    /// <summary>
    /// Says that nobody can tell whether the tax case is right: goods and services are taxed differently for this partner, and the lines do not say what
    /// they are (or say the other thing). Not where the case is fixed at the contact and no line speaks against it.
    /// </summary>
    private async Task SupplyNoticeAsync(Document document, DocumentTypeDefinition type, SupplyCases cases, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        if (document.Kind != DocumentKind.Regular || !cases.Differ || !await Supply.AppliesAsync(type, Read<StatedTotals>(document.Stated)?.Taxes is { Count: > 0 }, ct))
        {
            return;
        }

        var sold = await Supply.SoldAsync(
            [.. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => (l.ItemAppId, l.TaxCaseOwn ? l.TaxCase : null))], differ: true, ct);
        if (cases.IsUnclear(document.TaxCase, sold)
            && !(sold.All(l => l.Kind is null) && await Supply.IsContactsAsync(document.ContactAppId, document.TaxCase, ct)))
        {
            Notice(problems, Codes.TaxSupplyUnclear, nameof(DocumentInput.TaxCase));
        }
    }

    /// <summary>The totals of a document; amounts no column can hold are refused (<c>invalid</c>) instead of failing in the database.</summary>
    private static DocumentTotals TotalsOf(IEnumerable<DocumentAmount> amounts, PriceMode mode, decimal? discountPercent, decimal? discountAmount, TaxProfile profile)
    {
        DocumentTotals? totals = null;
        try
        {
            totals = DocumentMath.Totals(amounts, mode, new DocumentDiscount(discountPercent, discountAmount), profile);
        }
        catch (OverflowException)
        {
            // a discount spread over amounts at the limit
        }

        Check(
            totals is not null && new[] { totals.LinesTotal, totals.Discount, totals.Net, totals.Tax, totals.Gross }.All(t => Math.Abs(t) <= MaxAmount),
            nameof(DocumentInput.Lines),
            "doc.Error.AmountTooLarge");
        return totals!;
    }

    /// <summary>
    /// The amount discount of a counter document: the share of the value it takes back in the value of the original, so every rate goes back
    /// as it was charged. Worked out over the issued counter documents and this one, less what the others have of it: a cent of rounding goes to
    /// the next one, and the one that takes back the last quantity takes what is left. Together they take back the discount exactly once. Other
    /// drafts count neither with their pieces nor with their money: each is worked out again at its own issue.
    /// </summary>
    private async Task<decimal?> CounterDiscountAsync(Document counter, CancellationToken ct)
    {
        var original = await db.Set<Document>().AsNoTracking()
            .Where(d => d.AppId == counter.CounterOfAppId)
            .Select(d => new { d.Id, d.DiscountAmount })
            .FirstOrDefaultAsync(ct);
        if (original?.DiscountAmount is not { } discount)
        {
            return null;
        }

        var items = await db.Set<DocumentLine>().AsNoTracking()
            .Where(l => l.DocumentId == original.Id && l.Kind == DocumentLineKind.Item)
            .Select(l => new { l.AppId, l.Quantity, l.UnitPrice, l.DiscountPercent })
            .ToListAsync(ct);

        // with the sign of the line: what the others and this one take back of it
        var open = await CounterOpenAsync([.. items.Select(i => i.AppId)], counter.AppId, drafts: false, ct);
        var lines = items.Select(i =>
        {
            var now = -counter.Lines.Where(l => l.SourceLineAppId == i.AppId).Sum(l => l.Quantity);
            return new DiscountLine(i.Quantity, i.UnitPrice, i.DiscountPercent, i.Quantity - open[i.AppId] + now, now);
        }).ToList();
        var others = await db.Set<Document>().AsNoTracking()
            .Where(d => d.CounterOfAppId == counter.CounterOfAppId && d.AppId != counter.AppId && d.Phase == DocumentPhase.Issued)
            .SumAsync(d => d.DiscountAmount ?? 0m, ct);
        return ShareOf(() => DiscountShare.OfCounter(discount, lines, others));
    }

    /// <summary>
    /// The quantities against what is open, over the whole document: a line of a counter document never takes back more than its original line
    /// still has, a line of a successor never takes more than its source line has open for the type after the lines before it. A document whose
    /// source was cancelled in the meantime is not issued.
    /// </summary>
    private async Task QuantityProblemsAsync(Document document, DocumentTypeDefinition type, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        var sourced = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineAppId is not null).OrderBy(l => l.Position).ToList();
        if (document.Kind == DocumentKind.Regular)
        {
            var ledger = await LedgerAsync(sourced.Select(l => l.SourceLineAppId!.Value), document.TypeId, document.AppId, ct);
            foreach (var line in sourced)
            {
                var source = line.SourceLineAppId!.Value;
                if (!ledger.Knows(source))
                {
                    continue;
                }

                if (ledger.IsCancelled(source))
                {
                    Add(problems, Codes.SourceCancelled, "Lines", line.AppId);
                    continue;
                }

                var open = ledger.Open(source);
                if (TooMuch(line.Quantity, open, ledger.Sign(source), type))
                {
                    Add(problems, Codes.QuantityExceedsOpen, "Lines.Quantity", line.AppId, Format(open));
                }

                ledger.Take(source, line.Quantity);
            }

            if (type.OnlyFromSource)
            {
                foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineAppId is null))
                {
                    Add(problems, Codes.SourceLineUnknown, "Lines", line.AppId);
                }
            }

            return;
        }

        foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineAppId is null))
        {
            Add(problems, Codes.CounterLineUnknown, "Lines", line.AppId);
        }

        if (!await db.Set<Document>().AsNoTracking().AnyAsync(d => d.AppId == document.CounterOfAppId && d.Phase == DocumentPhase.Issued, ct))
        {
            Add(problems, Codes.SourceCancelled, null, null);
            return;
        }

        var left = await CounterOpenAsync([.. sourced.Select(l => l.SourceLineAppId!.Value)], document.AppId, drafts: true, ct);
        foreach (var line in sourced)
        {
            var open = left.GetValueOrDefault(line.SourceLineAppId!.Value);
            if (open != 0m && Math.Sign(line.Quantity) == Math.Sign(open))
            {
                Add(problems, Codes.CounterQuantitySign, "Lines.Quantity", line.AppId, Format(-open));
            }
            else if (Exceeds(-line.Quantity, open))
            {
                Add(problems, Codes.QuantityExceedsOpen, "Lines.Quantity", line.AppId, Format(open));
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- record → DTO

    /// <summary>The document as everybody gets it: without its prices when the type shows none.</summary>
    private DocumentDto ToDto(Document document, DocumentTypeDefinition type, IReadOnlyList<DocumentProblemDto> problems) =>
        type.ShowPrices ? Priced(document, type, problems) : WithoutPrices(Priced(document, type, problems));

    private DocumentDto Priced(Document document, DocumentTypeDefinition type, IReadOnlyList<DocumentProblemDto> problems)
    {
        var language = document.Language;
        var taxLines = Read<List<TaxLine>>(document.TaxLines) ?? [];
        var state = type.Flow.State(document.State);
        var stated = Read<StatedTotals>(document.Stated);
        var rounding = RoundingOf(document, type, stated);
        var lines = document.Lines.OrderBy(l => l.Position).ToList();
        return new DocumentDto
        {
            Id = document.AppId,
            TypeId = document.TypeId,
            Kind = document.Kind,
            Phase = document.Phase,
            State = document.State,
            StateLabel = state is null ? document.State : T(state.LabelKey),
            StateChangedAt = document.StateChangedAt,
            StateReason = document.StateReason,
            Number = document.Number,
            NumberRange = document.NumberRange,
            DocumentDate = document.DocumentDate,
            SupplyDate = document.SupplyDate,
            SupplyDateTo = document.SupplyDateTo,
            DueDate = document.DueDate,
            ValidUntil = document.ValidUntil,
            ContactId = document.ContactAppId,
            Contact = Read<DocumentPartyDto>(document.Contact),
            BillingAddress = Read<DocumentAddressDto>(document.BillingAddress),
            ShippingAddress = Read<DocumentAddressDto>(document.ShippingAddress),
            Seller = Read<DocumentSellerDto>(document.Seller),
            Currency = document.Currency,
            PriceMode = document.PriceMode,
            TaxCase = document.TaxCase,
            ExemptionReason = document.ExemptionReason,
            EInvoiceFormat = document.EInvoiceFormat,
            BuyerReference = document.BuyerReference,
            DiscountPercent = document.DiscountPercent,
            DiscountAmount = document.DiscountAmount,
            DiscountLabel = document.DiscountLabel,
            PaymentTermDays = document.PaymentTermDays,
            CashDiscountPercent = document.CashDiscountPercent,
            CashDiscountDays = document.CashDiscountDays,
            Reference = document.Reference,
            Subject = document.Subject,
            IntroText = document.IntroText,
            ClosingText = document.ClosingText,
            Language = document.Language,
            Fields = Read<Dictionary<string, JsonElement>>(document.Fields) ?? [],
            Stated = StatedDto(stated),
            Lines = [.. lines.Select(LineDto)],
            Totals = new DocumentTotalsDto(
                document.LinesTotal,
                document.DiscountTotal,
                document.NetTotal,
                document.TaxTotal,
                document.GrossTotal,
                [.. taxLines.Select(t => new DocumentTaxLineDto(t.CaseKey, t.Percent, t.Category, t.Net, t.Tax, t.Gross, t.SelfAssessedTax, TaxTexts.Get(TaxTexts.CaseName(t.CaseKey), language)))],
                type.HasDueDate && document.CashDiscountPercent > 0m
                    ? CashDto(document, document.GrossTotal + rounding - (stated?.Prepaid ?? 0m), type.IsReceived ? 0.01m : TaxProfiles.CashRoundingOf(document.Currency))
                    : null)
            {
                Rounding = rounding,
                Prepaid = stated?.Prepaid ?? 0m,
                Payable = document.GrossTotal + rounding - (stated?.Prepaid ?? 0m),
            },
            Notes = NotesOf(document, language),
            Problems = problems,
            Actions = [.. Allowed(type, document).Where(t => Actor.Has(type.PermissionOf(t))).Select(t => new DocumentActionDto(t.Action, t.LabelKey is null ? t.Action : T(t.LabelKey), t.Effect, t.RequiresReason, t.OffersReason))],
            CounterOfId = document.CounterOfAppId,
            IssuedAt = document.IssuedAt,
            IssuedBy = document.IssuedBy,
            CreatedBy = document.CreateUserId,
            ContentHash = document.ContentHash,
            FirstSentDate = document.FirstSentDate,
            LastSentDate = document.LastSentDate,
            Revision = document.Revision,
            Created = document.CreateDate,
            Updated = document.UpdateDate,
        };
    }

    /// <summary>
    /// The tax notes of the lines, each once: worded as the document (or the original of a counter document) was issued with them, else as the company words them today. A stored wording counts for
    /// its language only.
    /// </summary>
    private IReadOnlyList<DocumentNoteDto> NotesOf(Document document, string? language)
    {
        var stored = Read<List<StoredTaxNote>>(document.TaxNotes) ?? [];
        return
        [
            .. document.Lines.OrderBy(l => l.Position).Select(l => l.Decision).OfType<TaxDecision>().Where(d => d.NoteKey is not null)
                .GroupBy(d => d.NoteKey!, d => d.CaseKey, StringComparer.Ordinal)
                .Select(g => new DocumentNoteDto(g.Key, stored.Find(n => n.Key == g.Key && n.Language == language)?.Text ?? NoteText(g.Key, language))
                {
                    TaxCases = [.. g.Distinct(StringComparer.Ordinal)],
                }),
        ];
    }

    /// <summary>
    /// What the amount to pay is rounded by: it follows the currency of the document (CHF to 0.05, X-04), so it never changes after the issue. The paper of a
    /// partner says itself what is to be paid (W-04).
    /// </summary>
    private static decimal RoundingOf(Document document, DocumentTypeDefinition type, StatedTotals? stated) =>
        type.IsReceived ? stated?.Rounding ?? 0m : DocumentMath.PayableRounding(document.GrossTotal, TaxProfiles.CashRoundingOf(document.Currency));

    /// <summary>
    /// The cash discount on the amount to pay (X-04: in CHF already rounded to 0.05), what is then to be paid rounded the same way; in EUR it is
    /// the discount on the gross total as before. The QR-bill and the amount to pay of the e-invoice (BT-115) stay the full amount: the
    /// discount is a condition in the terms (paper, and #SKONTO# in the XML), not a second amount.
    /// </summary>
    private static DocumentCashDiscountDto CashDto(Document document, decimal payable, decimal step)
    {
        var cash = CashDiscount.Of(payable, document.CashDiscountPercent, document.CashDiscountDays, document.DocumentDate);
        var then = TaxMath.CashRound(cash.Payable, step);
        return new DocumentCashDiscountDto(document.CashDiscountPercent, document.CashDiscountDays, payable - then, then, cash.Until);
    }

    private static DocumentLineDto LineDto(DocumentLine line) => new()
    {
        Id = line.AppId,
        Position = line.Position,
        Kind = line.Kind,
        ItemId = line.ItemAppId,
        ItemNumber = line.ItemNumber,
        Name = line.Name,
        Description = line.Description,
        Quantity = line.Quantity,
        Unit = line.Unit,
        UnitPrice = line.UnitPrice,
        DiscountPercent = line.DiscountPercent,
        TaxCase = line.TaxCase,
        OwnTaxCase = line.TaxCaseOwn ? line.TaxCase : null,
        RateClass = line.RateClass,
        TaxPercent = line.TaxPercent,
        TaxCategory = line.TaxCategory,
        Amount = line.Amount,
        StatedAmount = line.StatedAmount,
        SourceLineId = line.SourceLineAppId,
        Fields = Read<Dictionary<string, JsonElement>>(line.Fields) ?? [],
        Extensions = Read<Dictionary<string, JsonElement>>(line.Extensions) ?? [],
    };

    private DocumentTypeDto TypeDto(DocumentTypeDefinition d) => new()
    {
        Id = d.Id,
        ModuleId = d.ModuleId,
        ApiSegment = d.ApiSegment,
        Name = T(d.NameKey),
        Title = T(d.TitleKey),
        Direction = d.Direction,
        ContactRole = d.ContactRole,
        NumberAt = d.NumberAt,
        ShowPrices = d.ShowPrices,
        MovesGoods = d.MovesGoods,
        States = [.. d.States.Select(s => new DocumentStateDto(s.Key, s.Phase, T(s.LabelKey), s.Tone))],
        Predecessors = d.Predecessors,
        CounterTypeId = d.CounterTypeId,
        Fields = [.. d.Fields.Select(f => new DocumentFieldDto(f.Key, f.Type, f.Required, T(f.LabelKey), f.Fixed, f.Lookup, f.Hidden, f.Multiline))],
        LineFields = [.. d.LineFields.Select(f => new DocumentFieldDto(f.Key, f.Type, f.Required, T(f.LabelKey), f.Fixed, f.Lookup, Multiline: f.Multiline))],
        Facts = d.Facts,
        CanWrite = Actor.Has(d.WritePermission),
        CanIssue = Actor.Has(d.IssuePermission),
        SupportsEInvoice = d.SupportsEInvoice,
        CanBeSent = d.MailTemplate is not null,
        PagePath = d.PagePath,
        HasSupplyDate = d.HasSupplyDate,
        HasValidUntil = d.HasValidUntil,
        HasDueDate = d.HasDueDate,
        HasPaymentTerm = d.HasPaymentTerm,
        OnlyFromSource = d.OnlyFromSource,
        IsReceived = d.IsReceived,
        TakesBack = d.TakesBack,
        RecordType = d.RecordType,
    };

    /// <summary>The content of a document for its hash, read from the record as it is stored.</summary>
    internal async Task<DocumentHashContent> HashContentAsync(Document d, CancellationToken ct) => new()
    {
        Company = (await CompanyAsync(ct)).Id,
        Document = d.AppId,
        TypeId = d.TypeId,
        Kind = d.Kind,
        Number = d.Number,
        NumberRange = d.NumberRange,
        NumberCounter = d.NumberCounter,
        NumberPeriod = d.NumberPeriod,
        TaxNotes = d.TaxNotes,
        DocumentDate = d.DocumentDate,
        SupplyDate = d.SupplyDate,
        SupplyDateTo = d.SupplyDateTo,
        DueDate = d.DueDate,
        ValidUntil = d.ValidUntil,
        ContactAppId = d.ContactAppId,
        Contact = d.Contact,
        BillingAddress = d.BillingAddress,
        ShippingAddress = d.ShippingAddress,
        Seller = d.Seller,
        Currency = d.Currency,
        PriceMode = d.PriceMode,
        TaxCase = d.TaxCase,
        ExemptionReason = d.ExemptionReason,
        EInvoiceFormat = d.EInvoiceFormat == EInvoiceFormat.None ? null : d.EInvoiceFormat.ToString(),
        BuyerReference = d.BuyerReference,
        DiscountPercent = d.DiscountPercent,
        DiscountAmount = d.DiscountAmount,
        DiscountLabel = d.DiscountLabel,
        PaymentTermDays = d.PaymentTermDays,
        CashDiscountPercent = d.CashDiscountPercent,
        CashDiscountDays = d.CashDiscountDays,
        Reference = d.Reference,
        Subject = d.Subject,
        IntroText = d.IntroText,
        ClosingText = d.ClosingText,
        Language = d.Language,
        Fields = d.Fields,
        Stated = d.Stated,
        CounterOf = d.CounterOfAppId,
        IssuedAt = d.IssuedAt,
        IssuedBy = d.IssuedBy,
        Lines =
        [
            .. d.Lines.Select(l => new DocumentHashLine
            {
                Line = l.AppId,
                Position = l.Position,
                Kind = l.Kind,
                ItemAppId = l.ItemAppId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Description = l.Description,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                DiscountPercent = l.DiscountPercent,
                Decision = l.Decision,
                Amount = l.Amount,
                StatedAmount = l.StatedAmount,
                SourceLineAppId = l.SourceLineAppId,
                Fields = l.Fields,
                Extensions = l.Extensions,
            }),
        ],
        TaxLines = Read<List<TaxLine>>(d.TaxLines) ?? [],
        LinesTotal = d.LinesTotal,
        DiscountTotal = d.DiscountTotal,
        NetTotal = d.NetTotal,
        TaxTotal = d.TaxTotal,
        GrossTotal = d.GrossTotal,
    };

    // ------------------------------------------------------------------------------------------------------------- small parts

    /// <summary>The first day anything is booked on (S-03): MatBiz closes no month before it, and an earlier year is a slip of the keyboard.</summary>
    internal static readonly DateOnly FirstBookingDay = new(2000, 1, 1);

    /// <summary>
    /// The day <paramref name="document"/> is booked (S-03): the day of its issue when its month was closed by then, else the day a paper came in where its type has a field for it, else its date.
    /// </summary>
    internal static DateOnly BookingDay(Document document, DocumentTypeDefinition? type) =>
        DayOf(document, type?.LateBookingField) ?? BookingDate(document, type) ?? document.DocumentDate;

    private static DateOnly? BookingDate(Document document, DocumentTypeDefinition? type) => DayOf(document, type?.BookingDateField);

    private static DateOnly? DayOf(Document document, string? key) =>
        key is not null
        && Read<Dictionary<string, JsonElement>>(document.Fields) is { } fields
        && fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
        && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    private string MonthName(DateOnly day) => day.ToString("MMMM yyyy", CultureInfo.GetCultureInfo(Actor.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-GB" : "de-DE"));

    private static void SetDecision(DocumentLine line, TaxDecision? decision)
    {
        line.RateClass = decision?.RateClass ?? line.RateClass;
        line.TaxPercent = decision?.Percent ?? 0m;
        line.TaxCategory = decision?.Category;
        line.TaxExemptionCode = decision?.ExemptionCode;
        line.TaxNoteKey = decision?.NoteKey;
        line.TaxSelfAssessed = decision?.SelfAssessed ?? false;
    }

    /// <summary>
    /// The notices of the country of the company (X-04), none of them blocks: the VAT ID of the buyer above the amount of the profile (Austria), the
    /// VAT number of the company where the tax number does not replace it (Austria, Switzerland), and why a document of a Swiss company would go
    /// out without its payment part. What is not certain in law is a notice; the profile names it in <c>ToCheck</c>.
    /// </summary>
    private async Task CountryNoticesAsync(Document document, DocumentTypeDefinition type, TaxProfile profile, DocumentPartyDto? party,
        DocumentAddressDto? address, DocumentTotals totals, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        if (type.Direction != TaxDirection.Output || !type.ShowPrices || document.Kind != DocumentKind.Regular)
        {
            return;
        }

        // a postal code that does not have the form of the contact's country: the country is likely wrong (a contact entered before the company
        // changed its country), and with it the tax case
        var partnerCountry = Clean(address?.Country) ?? Clean(party?.Country) ?? profile.Country;
        if (TaxProfiles.Find(partnerCountry) is { } form && !form.PostalCodeFits(address?.PostalCode))
        {
            Notice(problems, Codes.PostalCodeCountry, "Contact.Country");
        }

        // a country without a profile of its own works with the German one: say so
        var company = await CompanyAsync(ct);
        if (TaxProfiles.Find(company.Country) is null)
        {
            Notice(problems, Codes.NoTaxProfile, "Company");
        }

        if (profile.BuyerVatIdAbove is { } limit && party?.IsBusiness == true && Math.Abs(totals.Gross) > limit && string.IsNullOrWhiteSpace(party.VatId))
        {
            Notice(problems, Codes.BuyerVatIdByAmount, "Contact.VatId", limit.ToString("N0", CultureInfo.GetCultureInfo(Output.PrintDocumentBuilder.CultureOf(document.Language))) + " " + document.Currency);
        }

        // a German company checks nothing more here: its tax number replaces the VAT ID and it has no payment part
        if (profile.TaxNumberReplacesVatId && profile.PaymentSlip == PaymentSlip.None)
        {
            return;
        }

        if (!profile.TaxNumberReplacesVatId && !company.SmallBusiness && string.IsNullOrWhiteSpace(company.VatId) && totals.TaxLines.Any(t => t.Tax != 0m))
        {
            Notice(problems, TaxProblems.SellerVatIdMissing, "Company");
        }

        if (profile.PaymentSlip == PaymentSlip.SwissQrBill)
        {
            var seller = SellerOf(company);
            var (bill, payment) = Output.SwissPayment.Of(profile, document.Number, document.Currency, totals.Payable, seller, address, party);
            if (payment is not null)
            {
                Notice(problems, payment, "Company");
            }

            // neither the payment part nor an account the paper can name: nobody would know where to pay
            if (bill is null && totals.Payable > 0m && Output.SwissPayment.Account(profile, seller, company.BankAccounts, null, onPaper: true) is null)
            {
                Notice(problems, Output.SwissPayment.NoPayAccount, "Company");
            }
        }
    }

    /// <summary>Adds a notice: a problem that does not block the issue; none when a problem with that code is there already (the engine's blocks).</summary>
    private void Notice(List<DocumentProblemDto> problems, string code, string? field, params object[] args)
    {
        if (!problems.Any(p => p.Code == code))
        {
            problems.Add(new DocumentProblemDto(code, field, null, false, T("doc.Problem." + code, args)));
        }
    }

    /// <summary>A notice about one line.</summary>
    private void LineNotice(List<DocumentProblemDto> problems, string code, string field, Guid lineId, params object[] args) =>
        problems.Add(new DocumentProblemDto(code, field, lineId, false, T("doc.Problem." + code, args)));

    /// <summary>Adds a problem of the core (or of the tax engine) with its text <c>doc.Problem.&lt;code&gt;</c>.</summary>
    private void Add(List<DocumentProblemDto> problems, string code, string? field, Guid? lineId, params object[] args)
    {
        if (problems.Any(p => p.Code == code && p.Field == field && p.LineId == lineId))
        {
            return;
        }

        problems.Add(new DocumentProblemDto(code, field, lineId, true, T("doc.Problem." + code, args)));
    }

    /// <summary>
    /// Whether the document can be booked on its day (S-03). A year typed with two digits is no day: it would be the first month to close, for ever. A closed month takes nothing more, whatever the type: its
    /// count holds every issued document. A paper that came in then and is issued only now is booked today (<see cref="DocumentTypeDefinition.LateBookingField"/>).
    /// </summary>
    private async Task JudgeDaysAsync(Document document, DocumentTypeDefinition type, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        if (type.LateBookingField is { } late)
        {
            // worked out anew each time: a draft may lie until its month is closed, and a caller has no say in it
            WriteDay(document, late, null);
        }

        var received = BookingDate(document, type) is not null;
        var day = BookingDay(document, type);
        if (document.DocumentDate < FirstBookingDay)
        {
            Add(problems, Codes.DateTooEarly, nameof(DocumentInput.DocumentDate), null, FirstBookingDay.Year);
        }

        if (received && day < FirstBookingDay)
        {
            Add(problems, Codes.DateTooEarly, "Fields." + type.BookingDateField, null, FirstBookingDay.Year);
        }

        if (day < FirstBookingDay || !await services.GetRequiredService<Contracts.Tax.IPeriodLocks>().IsLockedAsync(day, ct))
        {
            return;
        }

        if (type.LateBookingField is { } field && document.Kind == DocumentKind.Regular)
        {
            WriteDay(document, field, await services.GetRequiredService<ICompanyClock>().TodayAsync(ct));
            Notice(problems, Codes.PeriodLate, null, MonthName(day));
            return;
        }

        Add(problems, Codes.PeriodLocked, received ? "Fields." + type.BookingDateField : nameof(DocumentInput.DocumentDate), null, MonthName(day));
    }

    private static void WriteDay(Document document, string key, DateOnly? day)
    {
        var fields = new SortedDictionary<string, JsonElement>(Read<Dictionary<string, JsonElement>>(document.Fields) ?? [], StringComparer.Ordinal);
        if (day is { } value)
        {
            fields[key] = JsonSerializer.SerializeToElement(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        else if (!fields.Remove(key))
        {
            return;
        }

        document.Fields = fields.Count == 0 ? null : JsonSerializer.Serialize(fields, BizJson.Options);
    }

    /// <summary>The field of the input a problem of the tax engine is about.</summary>
    private static string TaxField(string field) => field switch
    {
        "PartnerVatId" => "Contact.VatId",
        "PartnerCountry" => "Contact.Country",
        "PartnerIsBusiness" => "Contact.IsBusiness",
        "ExemptionReason" => nameof(DocumentInput.ExemptionReason),
        "CompanyVatId" or "CompanySmallBusiness" => "Company",
        _ => nameof(DocumentInput.TaxCase),
    };

    /// <summary>The fields of a type from an input: only declared keys, each of its type; a wrong value is left out and named.</summary>
    private string? FieldsJson(IReadOnlyDictionary<string, JsonElement>? values, IReadOnlyList<DocumentFieldDefinition> definitions, List<DocumentProblemDto> problems, Guid? lineId, string field)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var kept = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (!values.TryGetValue(definition.Key, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            var valid = definition.Type switch
            {
                DocumentFieldType.Number => value.ValueKind == JsonValueKind.Number,
                DocumentFieldType.Bool => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                DocumentFieldType.Date => value.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                _ => value.ValueKind == JsonValueKind.String,
            };
            if (valid)
            {
                kept[definition.Key] = value.Clone();
            }
            else
            {
                Add(problems, Codes.FieldInvalid, field + "." + definition.Key, lineId);
            }
        }

        return kept.Count == 0 ? null : JsonSerializer.Serialize(kept, BizJson.Options);
    }

    private void RequiredFields(List<DocumentProblemDto> problems, string? json, IReadOnlyList<DocumentFieldDefinition> definitions, Guid? lineId, string field)
    {
        var values = Read<Dictionary<string, JsonElement>>(json);
        foreach (var definition in definitions.Where(d => d.Required))
        {
            if (values is null || !values.TryGetValue(definition.Key, out var value) || value.ValueKind is JsonValueKind.Null
                || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())))
            {
                Add(problems, Codes.FieldRequired, field + "." + definition.Key, lineId);
            }
        }
    }

    private static void Check(bool ok, string field, string textKey, params object[] args)
    {
        if (!ok)
        {
            throw new BizException("invalid", textKey, args) { Field = field };
        }
    }

    internal static string? Json<T>(T? value)
        where T : class => value is null ? null : JsonSerializer.Serialize(value, BizJson.Options);

    internal static T? Read<T>(string? json)
        where T : class => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, BizJson.Options);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Cut(string? text, int length) => text is { Length: > 0 } t && t.Length > length ? t[..length] : text;

    private static string Format(decimal quantity) => quantity.ToString("0.###", CultureInfo.InvariantCulture);
}
