using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>The facts a document type may name in <see cref="DocumentTypeDefinition.Facts"/> (and <c>field.&lt;key&gt;</c> for a field of its head).</summary>
public static class PrintFacts
{
    /// <summary>The number (a draft: "wird beim Ausstellen vergeben").</summary>
    public const string Number = "number";

    /// <summary>The date of the document.</summary>
    public const string Date = "date";

    /// <summary>The number of the contact.</summary>
    public const string CustomerNumber = "customerNumber";

    /// <summary>The date or the period of supply.</summary>
    public const string SupplyDate = "supplyDate";

    /// <summary>The due date.</summary>
    public const string DueDate = "dueDate";

    /// <summary>Until when a quote holds.</summary>
    public const string ValidUntil = "validUntil";

    /// <summary>The days of the payment term ("14 Tage", "sofort").</summary>
    public const string PaymentTerm = "paymentTerm";

    /// <summary>The reference of the customer.</summary>
    public const string Reference = "reference";

    /// <summary>The buyer reference of the e-invoice (Leitweg-ID).</summary>
    public const string BuyerReference = "buyerReference";

    /// <summary>The VAT ID of the customer. A sale without VAT to a business in another country of the EU prints it even when the type does not name it.</summary>
    public const string CustomerVatId = "customerVatId";

    /// <summary>The number of the document a counter document takes back. A counter document prints it even when the type does not name it.</summary>
    public const string CounterOf = "counterOf";

    /// <summary>The number of the document it was made from, under the name of its type (V-09: "Auftrag AU-2026-0012"); a document made on its own has none.</summary>
    public const string Source = "source";

    /// <summary>The prefix of a field of the head of the type (<c>field.project</c>).</summary>
    public const string FieldPrefix = "field.";

    /// <summary>What a type without facts of its own shows: number, date, customer number, supply, due date, valid until, reference (each when it has a value).</summary>
    public static IReadOnlyList<string> Default { get; } = [Number, Date, CustomerNumber, SupplyDate, DueDate, ValidUntil, Reference, BuyerReference];
}

/// <summary>
/// Changes the print model of the documents of one type (<see cref="PrintManifest.PrintCustomizer{T}"/>): another title for a correction, a
/// box of conditions for a quote, fields to sign for a delivery note (W-02, W-03). Runs while its module is on, after the core built the model,
/// for a draft and once at the issue (the result is stored with the document).
/// </summary>
public interface IPrintCustomizer
{
    /// <summary>The document type it changes (<c>invoicing.invoice</c>).</summary>
    string TypeId { get; }

    /// <summary>The print model of <paramref name="document"/> as it shall be.</summary>
    PrintDocument Customize(DocumentDto document, PrintDocument print);
}

/// <summary>A customizer of print models in a manifest.</summary>
/// <param name="Implementation">The <see cref="IPrintCustomizer"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record PrintCustomizerDefinition(Type Implementation, string ModuleId);

/// <summary>The declaration of a customizer of print models in a module's manifest.</summary>
public static class PrintManifest
{
    /// <summary>A customizer of the print models of the module's document types (<see cref="IPrintCustomizer"/>).</summary>
    public static ModuleBuilder PrintCustomizer<TCustomizer>(this ModuleBuilder module)
        where TCustomizer : class, IPrintCustomizer
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new PrintCustomizerDefinition(typeof(TCustomizer), module.ModuleId));
    }
}

/// <summary>A print model with its letterhead.</summary>
/// <param name="Document">The document as it is printed.</param>
/// <param name="Stationery">The letterhead.</param>
/// <param name="Logo">The logo in it, with its hash (stored once at the issue); null for none.</param>
internal sealed record PrintModel(PrintDocument Document, PrintStationery Stationery, CompanyLogoDto? Logo);

/// <summary>
/// Builds the print model of a document (V-07): title from <c>TitleKey</c>, facts from <c>Facts</c>, the address from the snapshot, positions
/// with the lines of the extensions under them (<see cref="ILineExtension.PrintTextAsync"/>), totals, notes of the tax cases, terms; the
/// letterhead from the company (a draft: the master data; an issued document: its snapshot <c>Seller</c>), the stationery and the logo. Every
/// word in the language of the document. Then every <see cref="IPrintCustomizer"/> of the type.
/// </summary>
internal sealed class PrintDocumentBuilder(
    IBizHost host,
    KernelDbContext db,
    ICompanyReader companies,
    StationeryService stationery,
    ILineExtensions extensions,
    IModules modules,
    IServiceProvider services,
    ITaxProfiles taxes,
    IDocumentTypes types)
{
    /// <summary>The culture of a language of MatBiz: <c>en</c> is <c>en-GB</c>, everything else <c>de-DE</c>; a culture name stays.</summary>
    public static string CultureOf(string? language) => language switch
    {
        null or "" => "de-DE",
        _ when language.Contains('-', StringComparison.Ordinal) => language,
        _ when language.StartsWith("en", StringComparison.OrdinalIgnoreCase) => "en-GB",
        _ => "de-DE",
    };

    /// <summary>The model of <paramref name="document"/> of <paramref name="type"/>; a draft carries the stamp "ENTWURF".</summary>
    public async Task<PrintModel> BuildAsync(DocumentDto document, DocumentTypeDefinition type, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(type);
        var language = BizLanguages.Normalize(document.Language);
        var culture = CultureOf(language);
        var labels = PrintLabels.For(culture);
        var fmt = DocFmt.For(culture);
        string T(string key, params object[] args) => Text.In(language, key, args);

        var company = await companies.CurrentAsync(ct);
        var logo = await companies.LogoAsync(ct);
        var values = await stationery.ValuesAsync(ct);
        var profile = await taxes.ForCompanyAsync(ct);
        var who = document.Seller is { } seller ? PrintCompany.Of(seller, company, profile) : PrintCompany.Of(company, profile);
        var letterhead = PrintStationeryFactory.Build(who, values, stationery.Defaults, logo, language,
            needsVatId: NamesBothVatIds(document, type) || !profile.TaxNumberReplacesVatId,
            vatIdLabel: profile.VatIdLabelKey is { } vatIdLabel ? TaxTexts.Get(vatIdLabel, language) : null);

        var counterOf = document.CounterOfId is { } original
            ? await db.Set<Document>().AsNoTracking().Where(d => d.AppId == original).Select(d => d.Number).FirstOrDefaultAsync(ct)
            : null;

        var sources = type.Facts.Contains(PrintFacts.Source) ? await SourcesAsync(document.Id, T, ct) : [];

        // one given up before its issue (V-06) was never valid either: it keeps the stamp of a draft
        var draft = document.Phase == DocumentPhase.Draft || (document.Phase == DocumentPhase.Cancelled && document.IssuedAt is null);
        var terms = Terms(document, type, labels, fmt);

        // the Swiss payment part of an issued document that falls due (SwissPayment); a draft gets none: nobody shall pay a draft
        var bill = terms is null || draft || document.Seller is null ? null
            : SwissPayment.Of(profile, document.Number, document.Currency, document.Totals.Payable, document.Seller, document.BillingAddress, document.Contact).Bill;
        if (bill is not null)
        {
            terms = PrintTexts.Expand(labels.TermsQrBill, document.PaymentTermDays, document.DueDate, fmt);
        }
        else if (terms is not null && profile.PaymentSlip == PaymentSlip.SwissQrBill && who.Iban is null)
        {
            // neither a payment part nor an account on the paper (a QR-IBAN with EUR, no other account): the sentence points to none; a notice said so
            terms = PrintTexts.Expand(labels.TermsNoAccount, document.PaymentTermDays, document.DueDate, fmt);
        }

        var print = new PrintDocument
        {
            Title = T(type.TitleKey),
            Number = document.Number,
            Language = culture,
            Currency = document.Currency,
            Facts = Facts(document, type, counterOf, sources, profile, labels, fmt, T),
            RecipientLines = Recipient(document, type, company.Country),
            Subject = Clean(document.Subject),
            IntroText = Clean(document.IntroText),
            Lines = await LinesAsync(document, type, profile, language, ct),
            PricesGross = document.PriceMode == PriceMode.Gross,
            Totals = Totals(document, profile, language),
            TaxNotes = [.. document.Notes.Select(n => n.Text).Append(Clean(document.ExemptionReason)).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)],
            Terms = terms,
            ClosingText = Clean(document.ClosingText),
            Stamp = draft ? labels.Draft : null,
            ShowPrices = type.ShowPrices || type.PaperPrices,
            SwissQrBill = bill,
            TaxName = profile.TaxNameKey is { } taxName ? TaxTexts.Get(taxName, language) : null,
        };
        if (!AsksForPayment(document, type))
        {
            print = print with { Totals = print.Totals with { CashDiscount = null } };
        }

        foreach (var definition in RecordParts.Of<PrintCustomizerDefinition>(modules, host.Actor.CompanyId, d => d.ModuleId))
        {
            var customizer = RecordParts.Make<IPrintCustomizer>(services, definition.Implementation);
            if (string.Equals(customizer.TypeId, document.TypeId, StringComparison.Ordinal))
            {
                print = customizer.Customize(document, print) ?? print;
            }
        }

        return new PrintModel(print, letterhead, letterhead.LogoImage is null ? null : logo);
    }

    /// <summary>Whether the paper asks the customer for money: a document of the company, not one that takes another one back, and not one it writes to a supplier.</summary>
    private static bool AsksForPayment(DocumentDto document, DocumentTypeDefinition type) =>
        document.Kind == DocumentKind.Regular && type.Direction == TaxDirection.Output;

    /// <summary>
    /// Whether the paper has to name the VAT IDs of both sides (§ 14a (1) and (3) UStG): a sale without VAT inside the EU, and the document that takes it
    /// back. The buyer's is a fact, the seller's stands in the footer.
    /// </summary>
    private static bool NamesBothVatIds(DocumentDto document, DocumentTypeDefinition type) =>
        type.Direction == TaxDirection.Output && type.ShowPrices && document.Totals.TaxLines.Any(t => t.Category is TaxCategory.K or TaxCategory.AE);

    /// <summary>The due date when it was set by hand: another day than the payment term gives.</summary>
    private static DateOnly? OwnDueDate(DocumentDto document) =>
        document.DueDate is { } due && due != DocumentMath.DueDate(document.DocumentDate, document.PaymentTermDays) ? due : null;

    /// <summary>
    /// The facts the type names, and two that no type can leave out: the document a counter document takes back, and the VAT ID of the buyer on a
    /// sale without VAT inside the EU (§ 14a UStG).
    /// </summary>
    private static List<string> FactKeys(DocumentDto document, DocumentTypeDefinition type, TaxProfile profile)
    {
        List<string> keys = [.. type.Facts.Count > 0 ? type.Facts : PrintFacts.Default];
        void Require(string key, string after)
        {
            if (!keys.Contains(key))
            {
                var place = keys.IndexOf(after);
                keys.Insert(place < 0 ? keys.Count : place + 1, key);
            }
        }

        if (document.Kind != DocumentKind.Regular)
        {
            Require(PrintFacts.CounterOf, after: PrintFacts.Date);
        }

        if (NamesBothVatIds(document, type) || NamesBuyerVatIdByAmount(document, type, profile))
        {
            Require(PrintFacts.CustomerVatId, after: PrintFacts.CustomerNumber);
        }

        return keys;
    }

    /// <summary>
    /// Whether the invoice names the VAT ID of the buyer because of its amount (X-04, <see cref="TaxProfile.BuyerVatIdAbove"/>: Austria, above EUR
    /// 10,000 to a business).
    /// </summary>
    internal static bool NamesBuyerVatIdByAmount(DocumentDto document, DocumentTypeDefinition type, TaxProfile profile) =>
        profile.BuyerVatIdAbove is { } limit && type.Direction == TaxDirection.Output && type.ShowPrices && document.Contact?.IsBusiness == true
        && Math.Abs(document.Totals.Gross) > limit;

    /// <summary>
    /// The numbers of the documents <paramref name="document"/> was made from, one level back, a fact per type. The customer knows them, so they stand on
    /// the paper whoever prints it.
    /// </summary>
    private async Task<List<PrintFact>> SourcesAsync(Guid document, Func<string, object[], string> t, CancellationToken ct)
    {
        var found = await db.Set<DocumentLink>().AsNoTracking()
            .Where(l => l.Kind == DocumentLinkKind.Successor && db.Set<Document>().Any(d => d.Id == l.ToDocumentId && d.AppId == document))
            .Join(db.Set<Document>(), l => l.FromDocumentId, d => d.Id, (l, d) => new { d.Id, d.TypeId, d.Number })
            .Where(d => d.Number != null)
            .OrderBy(d => d.Id)
            .ToListAsync(ct);
        return
        [
            .. found.GroupBy(d => d.TypeId)
                .Where(g => types.Find(g.Key) is not null)
                .Select(g => new PrintFact(t(types.Find(g.Key)!.Definition.NameKey, []), string.Join(", ", g.Select(d => d.Number)))),
        ];
    }

    private static List<PrintFact> Facts(DocumentDto document, DocumentTypeDefinition type, string? counterOf, List<PrintFact> sources, TaxProfile profile, PrintLabels labels, DocFmt fmt, Func<string, object[], string> t)
    {
        string T(string key, params object[] args) => t(key, args);
        var facts = new List<PrintFact>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                facts.Add(new PrintFact(label, value.Trim()));
            }
        }

        foreach (var key in FactKeys(document, type, profile))
        {
            switch (key)
            {
                case PrintFacts.Number:
                    Add(T("doc.Fact.Number"), document.Number ?? labels.NumberPending);
                    break;
                case PrintFacts.Date:
                    Add(T("doc.Fact.Date"), fmt.Date(document.DocumentDate));
                    break;
                case PrintFacts.CustomerNumber:
                    Add(T("doc.Fact.CustomerNumber"), document.Contact?.Number);
                    break;
                case PrintFacts.CustomerVatId:
                    Add(T("doc.Fact.CustomerVatId"), document.Contact?.VatId);
                    break;
                case PrintFacts.CounterOf:
                    Add(T("doc.Fact.CounterOf"), counterOf);
                    break;
                case PrintFacts.Source:
                    facts.AddRange(sources);
                    break;
                case PrintFacts.SupplyDate when document.SupplyDateTo is { } to && document.SupplyDate is { } from && to != from:
                    Add(T("doc.Fact.SupplyPeriod"), T("doc.Fact.Period", fmt.Date(from), fmt.Date(to)));
                    break;
                case PrintFacts.SupplyDate:
                    Add(T(!type.MovesGoods ? "doc.Fact.SupplyDate" : type.Direction == TaxDirection.Input ? "doc.Fact.ReceiptDate" : "doc.Fact.DeliveryDate"), fmt.Date(document.SupplyDate ?? document.SupplyDateTo));
                    break;
                case PrintFacts.DueDate when type.ShowPrices && document.ValidUntil is null && AsksForPayment(document, type):
                    Add(T("doc.Fact.DueDate"), fmt.Date(document.DueDate));
                    break;
                case PrintFacts.ValidUntil:
                    Add(T("doc.Fact.ValidUntil"), fmt.Date(document.ValidUntil));
                    break;
                case PrintFacts.PaymentTerm when document.Kind == DocumentKind.Regular:
                    Add(T("doc.Fact.PaymentTerm"), OwnDueDate(document) is { } own ? T("doc.Fact.Until", fmt.Date(own))
                        : document.PaymentTermDays == 0 ? T("doc.Fact.Immediately") : T("doc.Fact.Days", document.PaymentTermDays));
                    break;
                case PrintFacts.Reference when counterOf is not null && document.Reference == counterOf:
                    // the core fills it with the number of the original: that is no reference of the customer, and it stands there already
                    break;
                case PrintFacts.Reference:
                    Add(T("doc.Fact.Reference"), document.Reference);
                    break;
                case PrintFacts.BuyerReference:
                    Add(T("doc.Fact.BuyerReference"), document.BuyerReference ?? document.Contact?.BuyerReference);
                    break;
                default:
                    if (key.StartsWith(PrintFacts.FieldPrefix, StringComparison.Ordinal)
                        && type.Fields.FirstOrDefault(f => f.Key == key[PrintFacts.FieldPrefix.Length..]) is { } field
                        && document.Fields.TryGetValue(field.Key, out var value))
                    {
                        Add(T(field.LabelKey), FieldValue(field, value, fmt, T));
                    }

                    break;
            }
        }

        return facts;
    }

    private static string? FieldValue(DocumentFieldDefinition field, JsonElement value, DocFmt fmt, Func<string, object[], string> t) => (field.Type, value.ValueKind) switch
    {
        (DocumentFieldType.Number, JsonValueKind.Number) => value.GetDecimal().ToString("#,0.####", fmt.Culture),
        (DocumentFieldType.Date, JsonValueKind.String) when DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => fmt.Date(date),
        (DocumentFieldType.Bool, JsonValueKind.True) => t("doc.Fact.Yes", []),
        (DocumentFieldType.Bool, JsonValueKind.False) => t("doc.Fact.No", []),
        (_, JsonValueKind.String) => value.GetString(),
        (_, JsonValueKind.Number) => value.GetRawText(),
        _ => null,
    };

    /// <summary>
    /// The address in the window: the billing address of the snapshot. A paper that goes with the goods (W-02: they move and it shows no prices) names where
    /// they go: the shipping address, when there is one.
    /// </summary>
    private static List<string> Recipient(DocumentDto document, DocumentTypeDefinition type, string companyCountry) => Recipient(
        type.MovesGoods && !type.ShowPrices ? document.ShippingAddress ?? document.BillingAddress : document.BillingAddress,
        document.Contact?.Name, document.Contact?.NameLine2, document.Contact?.ContactPerson, document.Contact?.Country, companyCountry);

    /// <summary>
    /// The lines in the window: the contact first, for the paper is for them, then another name of the address (a department, a branch, a site), the person,
    /// street and town; the country in capitals when it is not the company's, taken from the contact when the address has none. A name that is the same
    /// stands there once. The e-invoice names the same buyer (<see cref="EInvoiceDataBuilder"/>).
    /// </summary>
    internal static List<string> Recipient(DocumentAddressDto? address, string? name, string? nameLine2, string? person, string? contactCountry, string companyCountry)
    {
        if (address is null)
        {
            return Names(name, nameLine2, person);
        }

        var country = (string.IsNullOrWhiteSpace(address.Country) ? contactCountry : address.Country)?.Trim().ToUpperInvariant();
        string? countryLine = null;
        if (!string.IsNullOrEmpty(country) && !string.Equals(country, companyCountry, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                countryLine = new RegionInfo(country).EnglishName.ToUpperInvariant();
            }
            catch (ArgumentException)
            {
                countryLine = country;
            }
        }

        var place = string.Join(' ', new[] { address.PostalCode, address.City }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        var names = string.IsNullOrWhiteSpace(address.Name) ? Names(name, nameLine2, address.ContactPerson)
            : IsOtherName(address.Name, name) ? Names(name, nameLine2, address.Name, address.NameLine2, address.ContactPerson)
            : Names(string.IsNullOrWhiteSpace(name) ? address.Name : name, address.NameLine2, address.ContactPerson);
        return [.. names, .. new[] { address.Street, address.Street2, place, countryLine }.OfType<string>().Select(l => l.Trim()).Where(l => l.Length > 0)];
    }

    /// <summary>Whether an address has a name of its own beside <paramref name="contact"/>; capitals and spaces make no other name.</summary>
    internal static bool IsOtherName(string? address, string? contact) =>
        !string.IsNullOrWhiteSpace(address) && !string.IsNullOrWhiteSpace(contact) && !string.Equals(Plain(address), Plain(contact), StringComparison.OrdinalIgnoreCase);

    /// <summary>The names that are there, each once.</summary>
    private static List<string> Names(params string?[] names) =>
        [.. names.OfType<string>().Select(n => n.Trim()).Where(n => n.Length > 0).DistinctBy(Plain, StringComparer.OrdinalIgnoreCase)];

    private static string Plain(string name) => string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private async Task<List<PrintLine>> LinesAsync(DocumentDto document, DocumentTypeDefinition type, TaxProfile profile, string language, CancellationToken ct)
    {
        var printing = extensions.For(new LineScope(type.Id, type.MovesGoods));
        var lines = new List<PrintLine>();
        var position = 0;
        foreach (var line in document.Lines.OrderBy(l => l.Position))
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                lines.Add(new PrintLine { IsText = true, Name = line.Name, Description = Clean(line.Description) });
                continue;
            }

            var notes = new List<string>();
            foreach (var extension in printing)
            {
                JsonElement? data = line.Extensions.TryGetValue(extension.Id, out var value) ? value : null;
                if (await extension.PrintTextAsync(new LineContext(type.Id, document.Id, line.Id, line.ItemId, line.Quantity) { Language = language }, data, ct) is { Length: > 0 } text)
                {
                    notes.Add(text);
                }
            }

            lines.Add(new PrintLine
            {
                Position = ++position,
                ItemNumber = Clean(line.ItemNumber),
                Name = line.Name,
                Description = Clean(line.Description),
                Notes = notes,
                Quantity = line.Quantity,
                Unit = Clean(line.Unit),
                UnitPrice = line.UnitPrice,
                DiscountPercent = line.DiscountPercent,
                TaxPercent = line.TaxPercent,
                TaxMark = Mark(profile, line.TaxCase, language),
                Amount = line.Amount,
            });
        }

        return lines;
    }

    /// <summary>The mark of a line on which no tax may be stated (margin scheme); null for every other case.</summary>
    private static string? Mark(TaxProfile profile, string? taxCase, string language) =>
        taxCase is not null && profile.CaseMarkKey(taxCase) is { } key ? TaxTexts.Get(key, language) : null;

    private static PrintTotals Totals(DocumentDto document, TaxProfile profile, string language)
    {
        var totals = document.Totals;

        // a case with a mark states no tax, not even "0 %": the paper has no line for it (its note says why), the e-invoice its exempt group
        var stated = totals.TaxLines.Where(t => profile.CaseMarkKey(t.TaxCase) is null).ToList();

        // the names of the cases are the country's; a standard rated line names the tax (PrintDocument.TaxName: "MWST" in Switzerland)
        string? Label(DocumentTaxLineDto t) => t.Category == TaxCategory.S ? null : TaxTexts.Get(profile.CaseNameKey(t.TaxCase), language);
        return new PrintTotals
        {
            LinesTotal = totals.LinesTotal,
            Discount = totals.Discount,
            DiscountPercent = document.DiscountPercent,
            DiscountLabel = Clean(document.DiscountLabel),
            Net = totals.Net,
            Tax = totals.Tax,
            Gross = totals.Gross,

            // the standard rate is "Umsatzsteuer" on paper; every other case says its name
            TaxLines = [.. stated.Select(t => new PrintTaxLine(Label(t), t.Percent, t.Net, t.Tax))],
            HasUnstatedTax = stated.Count < totals.TaxLines.Count,
            CashDiscount = totals.CashDiscount is { } cash ? new PrintCashDiscount(cash.Percent, cash.Until, cash.Amount, cash.Payable) : null,
            Rounding = totals.Rounding,
        };
    }

    /// <summary>The payment terms of a document with prices that is due (not a quote, not a counter document).</summary>
    private static string? Terms(DocumentDto document, DocumentTypeDefinition type, PrintLabels labels, DocFmt fmt)
    {
        var due = type.Facts.Count > 0 ? type.Facts.Contains(PrintFacts.DueDate) || type.Facts.Contains(PrintFacts.PaymentTerm) : document.ValidUntil is null;
        if (!type.ShowPrices || !due || document.DueDate is null || !AsksForPayment(document, type))
        {
            return null;
        }

        return OwnDueDate(document) is not null ? PrintTexts.Expand(labels.TermsDate, document.PaymentTermDays, document.DueDate, fmt)
            : document.PaymentTermDays == 0 ? labels.TermsImmediately
            : PrintTexts.Expand(labels.TermsDue, document.PaymentTermDays, document.DueDate, fmt);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
