using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Data;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>The codes of <see cref="InvoiceCheckDto"/> the module finds itself; those of the core keep their own (<c>stated_differs</c>, <c>lines_missing</c> …).</summary>
public static class InvoiceCheckCodes
{
    /// <summary>The supplier's number is there already: approved (blocking) or on another draft (a warning).</summary>
    public const string Duplicate = "duplicate";

    /// <summary>The supplier is none of the contacts yet.</summary>
    public const string SupplierMissing = "supplier_missing";

    /// <summary>No number, but an approved invoice of the supplier with the same date and amount.</summary>
    public const string MaybeDuplicate = "duplicate_possible";

    /// <summary>An invoice whose total is below zero: it is a credit note.</summary>
    public const string InvoiceNegative = "invoice_negative";

    /// <summary>A credit note whose total is above zero.</summary>
    public const string CreditNotePositive = "credit_note_positive";

    /// <summary>Every line has the quantity zero: it could never be taken back.</summary>
    public const string QuantityMissing = "quantity_missing";

    /// <summary>The file named is not the one the draft was made of.</summary>
    public const string OriginalUnknown = "original_unknown";

    /// <summary>The amount to pay is not the one in the file.</summary>
    public const string TotalDiffers = "total_differs";

    /// <summary>The amount to pay is not the one guessed from the text of the file.</summary>
    public const string GuessDiffers = "total_guess_differs";

    /// <summary>The values were guessed from the text of a PDF.</summary>
    public const string Guessed = "guessed";

    /// <summary>Nothing could be read of the file.</summary>
    public const string NotRead = "not_read";

    /// <summary>A connected recogniser (InvoiceMesh) did not answer when the file came in.</summary>
    public const string RecognizerSilent = "recognizer_silent";

    /// <summary>Only the first pages of the file were read: lines may be missing (C-06).</summary>
    public const string ReadPartly = "read_partly";

    /// <summary>A guess with lines and without the total of the paper: nothing says whether they are all of it (C-06).</summary>
    public const string TotalMissing = "total_missing";

    /// <summary>The supplier was found by its name only.</summary>
    public const string SupplierByName = "supplier_by_name";

    /// <summary>The tax on the paper is that of another country.</summary>
    public const string ForeignTax = "foreign_tax";

    /// <summary>The number of the supplier is missing (section 14 (4) no. 4 UStG).</summary>
    public const string NumberMissing = "supplier_number_missing";

    /// <summary>The address of the supplier is missing (no. 1).</summary>
    public const string SupplierAddressMissing = "supplier_address_missing";

    /// <summary>Neither the tax number nor the VAT id of the supplier is known (no. 2).</summary>
    public const string SupplierTaxIdMissing = "supplier_tax_id_missing";

    /// <summary>The day of supply is missing (no. 6).</summary>
    public const string SupplyDateMissing = "supply_date_missing";

    /// <summary>A part is without tax and the invoice does not say why (no. 8).</summary>
    public const string ExemptionReasonMissing = "exemption_reason_missing";

    /// <summary>A supplier from abroad calls a part exempt or an export: the company may owe the tax all the same (C-06).</summary>
    public const string ForeignUntaxed = "foreign_untaxed";

    /// <summary>The invoice is not made out to the company (no. 1).</summary>
    public const string BuyerDiffers = "buyer_differs";

    /// <summary>A credit note that names no invoice (section 31 (5) UStDV).</summary>
    public const string InvoiceReferenceMissing = "invoice_reference_missing";

    /// <summary>None of the supplier's orders has the number the invoice names.</summary>
    public const string OrderUnknown = "order_unknown";

    /// <summary>The account on the invoice is none of the supplier's.</summary>
    public const string IbanUnknown = "iban_unknown";

    /// <summary>The supplier was recognised by the account, and the paper names somebody else.</summary>
    public const string SupplierDiffers = "supplier_differs";

    /// <summary>The cash discount of the paper is for a part of the invoice, so it was not taken over.</summary>
    public const string DiscountOfPart = "discount_of_part";

    /// <summary>The start of the codes of the match (<c>match_price</c>, <c>match_quantity</c>, <c>match_not_received</c>, <c>match_no_order</c>).</summary>
    public const string Match = "match_";

    /// <summary>The code of a result of the match.</summary>
    public static string Of(InvoiceMatchResult result) => Match + result switch
    {
        InvoiceMatchResult.PriceDeviation => "price",
        InvoiceMatchResult.QuantityDeviation => "quantity",
        InvoiceMatchResult.NotReceived => "not_received",
        InvoiceMatchResult.NoOrder => "no_order",
        _ => "ok",
    };

    /// <summary>How much a problem of the document weighs for the approval.</summary>
    internal static InvoiceCheckSeverity SeverityOf(DocumentProblemDto problem) => problem.Blocking
        ? InvoiceCheckSeverity.Blocking
        : problem.Code switch
        {
            "stated_differs" or "stated_line_differs" or TotalDiffers or TotalMissing => InvoiceCheckSeverity.Deviation,
            "stated_rounded" or Guessed or NotRead or RecognizerSilent or SupplierByName or ForeignTax => InvoiceCheckSeverity.Info,
            _ => InvoiceCheckSeverity.Warning,
        };
}

/// <summary>
/// The rules of supplier invoices beyond the core (W-04). What a paper must have by section 14 (4) UStG is a note: whoever takes the input tax may ask for a
/// better invoice, but the paper is what it is. Blocking is only what must never be booked: the same invoice twice, a credit note with the wrong sign.
/// </summary>
internal sealed class SupplierInvoiceValidator(PurchasingContext context) : IDocumentValidator
{
    public async Task ValidateAsync(DocumentValidationContext validation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(validation);
        var document = validation.Document;
        if (!SupplierInvoiceTypes.Is(validation.Type.Id) || document.Kind != DocumentKind.Regular)
        {
            return;
        }

        var items = InvoiceMatching.Items(document);
        var isCredit = document.TypeId == PurchasingDocuments.CreditNote;
        if (isCredit && document.Totals.Gross > 0m)
        {
            validation.Add(InvoiceCheckCodes.CreditNotePositive, "purchasing.Check.CreditNotePositive", nameof(DocumentInput.Lines));
        }
        else if (!isCredit && document.Totals.Gross < 0m)
        {
            validation.Add(InvoiceCheckCodes.InvoiceNegative, "purchasing.Check.InvoiceNegative", nameof(DocumentInput.Lines));
        }

        if (document.ContactId is null && validation.Problems.All(p => p.Code != "contact_missing"))
        {
            validation.Add(InvoiceCheckCodes.SupplierMissing, "purchasing.Check.SupplierMissing", nameof(DocumentInput.ContactId));
        }

        if (items.Count > 0 && items.All(l => l.Quantity == 0m))
        {
            validation.Add(InvoiceCheckCodes.QuantityMissing, "purchasing.Check.QuantityMissing", nameof(DocumentInput.Lines));
        }

        if (await Duplicates.ApprovedAsync(document, context.Db, ct) is { } same)
        {
            validation.Add(InvoiceCheckCodes.Duplicate, "purchasing.Check.Duplicate", "Fields." + PurchasingDocuments.ExternalNumber, args: same.Number ?? string.Empty);
        }

        var import = await ImportAsync(document, ct);
        if (PurchaseReader.TextOf(document.Fields, PurchasingDocuments.OriginalFileId) is { } file && file != import?.FileId.ToString())
        {
            validation.Add(InvoiceCheckCodes.OriginalUnknown, "purchasing.Check.OriginalUnknown", "Fields." + PurchasingDocuments.OriginalFileId);
        }

        var read = import?.ReadInvoice();
        File(validation, import, read);
        await MandatoryAsync(validation, read, isCredit, ct);
    }

    /// <summary>What the file says that the document does not.</summary>
    private void File(DocumentValidationContext validation, InvoiceImport? import, ReadInvoiceDto? read)
    {
        var document = validation.Document;
        if (import is null)
        {
            return;
        }

        if (import.RecognizerSilent)
        {
            validation.Add(InvoiceCheckCodes.RecognizerSilent, import.RecognizerMessage ?? "purchasing.Check.RecognizerSilent", blocking: false);
        }

        if (read is null)
        {
            validation.Add(InvoiceCheckCodes.NotRead, "purchasing.Check.NotRead", blocking: false);
            return;
        }

        if (!read.Exact)
        {
            validation.Add(InvoiceCheckCodes.Guessed, "purchasing.Check.Guessed", blocking: false);
        }

        if (read.IsPartial)
        {
            validation.Add(InvoiceCheckCodes.ReadPartly, "purchasing.Check.ReadPartly", nameof(DocumentInput.Lines), blocking: false);
        }

        if (import is { SupplierBy: Contracts.Contacts.ContactMatch.ByName, SupplierId: { } proposed } && proposed == document.ContactId)
        {
            validation.Add(InvoiceCheckCodes.SupplierByName, "purchasing.Check.SupplierByName", nameof(DocumentInput.ContactId), blocking: false);
        }

        if (import is { SupplierBy: Contracts.Contacts.ContactMatch.ByIban, SupplierId: { } byAccount } && byAccount == document.ContactId
            && read.Seller?.Name is { } named && NameKey(named) is { Length: > 0 } key && key != NameKey(document.Contact?.Name))
        {
            validation.Add(InvoiceCheckCodes.SupplierDiffers, "purchasing.Check.SupplierDiffers", nameof(DocumentInput.ContactId), blocking: false, args: named.Trim());
        }

        if (read.CashDiscountBase is { } part)
        {
            validation.Add(InvoiceCheckCodes.DiscountOfPart, "purchasing.Check.DiscountOfPart", nameof(DocumentInput.CashDiscountPercent), blocking: false,
                args: PurchasingText.Money(part, document.Currency, context.Actor.Language));
        }

        if (document.Lines.Count == 0)
        {
            return;
        }

        var (paper, ours) = TotalOf(read, document.Totals);
        if (paper is { } payable && payable != ours)
        {
            validation.Add(
                read.Exact ? InvoiceCheckCodes.TotalDiffers : InvoiceCheckCodes.GuessDiffers, "purchasing.Check.TotalDiffers", nameof(DocumentInput.Stated), blocking: false,
                args: [PurchasingText.Money(payable, document.Currency, context.Actor.Language), PurchasingText.Money(ours, document.Currency, context.Actor.Language)]);
        }

        if (!read.Exact && paper is null && document.Stated is not ({ Gross: not null } or { Taxes.Count: > 0 }))
        {
            // the person writes the total of the paper into the draft, and the core compares it
            validation.Add(InvoiceCheckCodes.TotalMissing, "purchasing.Check.TotalMissing", nameof(DocumentInput.Stated), blocking: false);
        }
    }

    /// <summary>
    /// The total of the paper and ours to hold against it: the amount to pay, else the one with tax, else the one without. The amounts per tax
    /// on the first of more pages are none.
    /// </summary>
    private static (decimal? Paper, decimal Ours) TotalOf(ReadInvoiceDto read, DocumentTotalsDto ours) => read switch
    {
        { IsPartial: true, Totals: null } => (null, ours.Payable),
        { Totals: { Payable: { } payable, Gross: { } gross } } when payable == ours.Payable && !read.Exact && payable != gross => (gross, ours.Gross),
        { Totals: { Payable: { } payable } } => (payable, ours.Payable),
        { Totals.Gross: { } gross } => (gross, ours.Payable),
        { Exact: true } => (null, ours.Payable),
        { Totals: { Net: { } net, Tax: { } tax } } => (net + tax, ours.Gross),
        { Taxes.Count: > 0 } => (read.Taxes.Sum(t => t.Net + t.Tax), ours.Gross),
        { Totals.Net: { } net } => (net, ours.Net),
        _ => (null, ours.Payable),
    };

    /// <summary>What section 14 (4) UStG asks of an invoice (docs/rebuild/research, report 09).</summary>
    private async Task MandatoryAsync(DocumentValidationContext validation, ReadInvoiceDto? read, bool isCredit, CancellationToken ct)
    {
        var document = validation.Document;
        void Note(string code, string key, string? field) => validation.Add(code, key, field, blocking: false);

        var profile = await context.Taxes.ForCompanyAsync(ct);
        if (read?.Taxes.Any(t => t.Tax != 0m && t.Percent != 0m && InvoiceMapping.IsForeign(read.Seller, profile)) == true)
        {
            Note(InvoiceCheckCodes.ForeignTax, "purchasing.Check.ForeignTax", nameof(DocumentInput.TaxCase));
        }

        if (read is { Exact: false } && InvoiceMapping.HasUnknownTax(read) && string.IsNullOrWhiteSpace(document.ExemptionReason))
        {
            Note(InvoiceCheckCodes.ExemptionReasonMissing, "purchasing.Check.ExemptionReasonMissing", nameof(DocumentInput.TaxCase));
        }

        if (read is { Exact: false } && InvoiceMapping.HasUntaxed(read) && (InvoiceMapping.IsForeign(read.Seller, profile)
            || InvoiceMapping.IsForeign(new ReadPartyDto { VatId = document.Contact?.VatId, Country = document.BillingAddress?.Country }, profile)))
        {
            Note(InvoiceCheckCodes.ForeignUntaxed, "purchasing.Check.ForeignUntaxed", nameof(DocumentInput.TaxCase));
        }

        if (read is { Exact: true } && read.Taxes.Any(t => t.Tax == 0m && t.Net != 0m && t.Category is not ("S" or "Z") && string.IsNullOrWhiteSpace(t.ExemptionReason)))
        {
            Note(InvoiceCheckCodes.ExemptionReasonMissing, "purchasing.Check.ExemptionReasonMissing", nameof(DocumentInput.TaxCase));
        }

        var party = document.Contact;
        if (document.ContactId is not null && string.IsNullOrWhiteSpace(document.BillingAddress?.City))
        {
            Note(InvoiceCheckCodes.SupplierAddressMissing, "purchasing.Check.SupplierAddressMissing", nameof(DocumentInput.BillingAddress));
        }

        if (document.Lines.Count == 0 || profile.IsSmallInvoice(document.Totals.Gross, document.Currency))
        {
            return;
        }

        if (SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber)) is null)
        {
            Note(InvoiceCheckCodes.NumberMissing, "purchasing.Check.NumberMissing", "Fields." + PurchasingDocuments.ExternalNumber);
        }

        if (document.ContactId is not null && string.IsNullOrWhiteSpace(party?.VatId) && string.IsNullOrWhiteSpace(party?.TaxNumber)
            && string.IsNullOrWhiteSpace(read?.Seller?.VatId) && string.IsNullOrWhiteSpace(read?.Seller?.TaxNumber))
        {
            Note(InvoiceCheckCodes.SupplierTaxIdMissing, "purchasing.Check.SupplierTaxIdMissing", nameof(DocumentInput.ContactId));
        }

        if (document.SupplyDate is null && !isCredit)
        {
            Note(InvoiceCheckCodes.SupplyDateMissing, "purchasing.Check.SupplyDateMissing", nameof(DocumentInput.SupplyDate));
        }

        if (isCredit && PurchaseReader.TextOf(document.Fields, PurchasingDocuments.InvoiceReference) is null)
        {
            Note(InvoiceCheckCodes.InvoiceReferenceMissing, "purchasing.Check.InvoiceReferenceMissing", "Fields." + PurchasingDocuments.InvoiceReference);
        }

        if (read is { Exact: true, Buyer: { } buyer } && !IsUs(buyer, await context.CompanyAsync(ct)))
        {
            Note(InvoiceCheckCodes.BuyerDiffers, "purchasing.Check.BuyerDiffers", null);
        }
    }

    /// <summary>Whether <paramref name="buyer"/> is the company: the VAT id decides when both have one, else the name.</summary>
    private static bool IsUs(ReadPartyDto buyer, Contracts.Companies.CompanyDto company)
    {
        if (VatId.IsPlausible(buyer.VatId) && VatId.IsPlausible(company.VatId))
        {
            return VatId.Same(buyer.VatId, company.VatId);
        }

        var (theirs, ours) = (NameKey(buyer.Name), NameKey(company.Name));
        return theirs.Length > 0 && ours.Length > 0 && (theirs.Contains(ours, StringComparison.Ordinal) || ours.Contains(theirs, StringComparison.Ordinal));
    }

    /// <summary>A name to compare: its letters and digits in upper case.</summary>
    private static string NameKey(string? name) => string.Concat((name ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private async Task<InvoiceImport?> ImportAsync(DocumentDto document, CancellationToken ct) =>
        context.Importing is { } importing && importing.DocumentAppId == document.Id
            ? importing
            : await context.Db.InvoiceImport.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == document.Id, ct);
}

/// <summary>Looks for the same invoice among the others of the supplier.</summary>
internal static class Duplicates
{
    /// <summary>The approved document of the same supplier and type with the same number that nobody took back; null for none.</summary>
    public static async Task<(Guid Id, string? Number)?> ApprovedAsync(DocumentDto document, PurchasingDbContext db, CancellationToken ct)
    {
        if (document.ContactId is not { } supplier || SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber)) is not { } key)
        {
            return null;
        }

        var (id, type) = (document.Id, document.TypeId);
        var same = await db.SupplierInvoice.AsNoTracking()
            .Where(i => i.SupplierId == supplier && i.TypeId == type && i.NumberKey == key && !i.Cancelled && i.DocumentAppId != id)
            .Select(i => new { i.DocumentAppId, i.Number })
            .FirstOrDefaultAsync(ct);
        return same is null ? null : (same.DocumentAppId, same.Number);
    }

    /// <summary>An approved document of the supplier with the same date and amount, for one without a number.</summary>
    public static async Task<(Guid Id, string? Number)?> SimilarAsync(DocumentDto document, PurchasingDbContext db, CancellationToken ct)
    {
        if (document.ContactId is not { } supplier || document.Totals.Payable == 0m
            || SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber)) is not null)
        {
            return null;
        }

        var (id, type, day, amount, currency) = (document.Id, document.TypeId, document.DocumentDate, document.Totals.Payable, document.Currency);
        var same = await db.SupplierInvoice.AsNoTracking()
            .Where(i => i.SupplierId == supplier && i.TypeId == type && i.InvoiceDate == day && i.Payable == amount && i.Currency == currency && !i.Cancelled
                && i.Kind == DocumentKind.Regular && i.DocumentAppId != id)
            .Select(i => new { i.DocumentAppId, i.Number })
            .FirstOrDefaultAsync(ct);
        return same is null ? null : (same.DocumentAppId, same.Number);
    }
}

/// <summary>Puts together what is to be said of an invoice before it is approved: the problems of the document, the match, and what needs other records.</summary>
internal sealed class InvoiceChecks(PurchasingContext context, InvoiceMatching matching)
{
    /// <summary>The checks of <paramref name="document"/>, the gravest first.</summary>
    /// <param name="document">The document.</param>
    /// <param name="problems">Its problems, as the core and the validators found them.</param>
    /// <param name="compared">Its lines held against the orders.</param>
    /// <param name="db">The database of the module.</param>
    /// <param name="ct">The cancellation.</param>
    public async Task<IReadOnlyList<InvoiceCheckDto>> OfAsync(
        DocumentDto document, IReadOnlyList<DocumentProblemDto> problems, IReadOnlyList<ComparedLine> compared, PurchasingDbContext db, CancellationToken ct)
    {
        var language = context.Actor.Language;
        var approved = problems.Any(p => p.Code == InvoiceCheckCodes.Duplicate) ? await Duplicates.ApprovedAsync(document, db, ct) : null;
        var checks = problems
            .Select(p => new InvoiceCheckDto(p.Code, InvoiceCheckCodes.SeverityOf(p), p.Text, p.LineId, p.Code == InvoiceCheckCodes.Duplicate ? approved?.Id : null))
            .ToList();
        if (approved is null && await OtherDraftAsync(document, ct) is { } draft)
        {
            checks.Add(new InvoiceCheckDto(InvoiceCheckCodes.Duplicate, InvoiceCheckSeverity.Warning, Text.In(language, "purchasing.Check.DuplicateDraft"), null, draft));
        }

        if (await Duplicates.SimilarAsync(document, db, ct) is { } similar)
        {
            checks.Add(new InvoiceCheckDto(
                InvoiceCheckCodes.MaybeDuplicate, InvoiceCheckSeverity.Warning, Text.In(language, "purchasing.Check.MaybeDuplicate", similar.Number ?? string.Empty), null, similar.Id));
        }

        checks.AddRange(compared.Where(l => l.IsDeviation).Select(l => new InvoiceCheckDto(InvoiceCheckCodes.Of(l.Result), InvoiceCheckSeverity.Deviation, matching.TextOf(l), l.Line.Id)));
        checks.AddRange(compared.Where(l => l.IsDeviation).Select(l => (l.Line.Id, Text: matching.PriceBesideOf(l))).Where(l => l.Text is not null)
            .Select(l => new InvoiceCheckDto(InvoiceCheckCodes.Of(InvoiceMatchResult.PriceDeviation), InvoiceCheckSeverity.Deviation, l.Text!, l.Id)));
        if (document.ContactId is { } supplier)
        {
            if (PurchaseReader.TextOf(document.Fields, PurchasingDocuments.OrderReference) is { } reference && compared.All(l => l.Order is null)
                && !await matching.NamesOrderAsync(document, ct))
            {
                checks.Add(new InvoiceCheckDto(InvoiceCheckCodes.OrderUnknown, InvoiceCheckSeverity.Warning, Text.In(language, "purchasing.Check.OrderUnknown", reference)));
            }

            // somebody who changes nothing but the account on an invoice gets the money: the one case where a note saves it
            if (PurchaseReader.TextOf(document.Fields, PurchasingDocuments.Iban) is { } iban
                && (await context.Contacts.MatchAsync(null, iban, null, ct)).All(m => m.By != Contracts.Contacts.ContactMatch.ByIban || m.Contact.AppId != supplier))
            {
                checks.Add(new InvoiceCheckDto(InvoiceCheckCodes.IbanUnknown, InvoiceCheckSeverity.Warning, Text.In(language, "purchasing.Check.IbanUnknown", Domain.Companies.Iban.Format(iban))));
            }
        }

        var places = document.Lines.ToDictionary(l => l.Id, l => l.Position);
        return [.. checks.Select((c, i) => (Check: c, Index: i)).OrderByDescending(c => c.Check.Severity).ThenBy(c => c.Check.LineId is { } id ? places.GetValueOrDefault(id) : 0).ThenBy(c => c.Index).Select(c => c.Check)];
    }

    /// <summary>Another draft of the same supplier with the same number.</summary>
    private async Task<Guid?> OtherDraftAsync(DocumentDto document, CancellationToken ct)
    {
        if (document.ContactId is not { } supplier || SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber)) is not { } number)
        {
            return null;
        }

        // not searched by the number: the other one may be written with other spaces
        using var read = context.With(PurchasingRights.InvoicesRead);
        var drafts = await context.Documents.ListAsync(
            new DocumentQuery(document.TypeId, Phase: DocumentPhase.Draft, ContactId: supplier, Page: new Contracts.Lists.PageQuery(1, Contracts.Lists.ListRequest.MaxPageSize)), ct);
        return drafts.Items.FirstOrDefault(d => d.Id != document.Id && SupplierNumber.Key(d.PartnerNumber) == number)?.Id;
    }
}
