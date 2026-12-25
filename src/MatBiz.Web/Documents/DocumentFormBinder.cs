using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MatBiz.Web.Documents;

/// <summary>What <see cref="DocumentFormBinder.ToInput"/> read from the form of the head.</summary>
/// <param name="Input">The document: the head from the form, the lines as stored (a new document has none).</param>
/// <param name="Errors">What could not be read, by the name of the field in the form.</param>
public sealed record DocumentBinding(DocumentInput Input, IReadOnlyList<KeyValuePair<string, string>> Errors)
{
    /// <summary>Whether the picker names another contact than the one of the snapshot (or none): the page takes it first.</summary>
    public bool ContactChanged { get; init; }

    /// <summary>A due date of its own went with another term or document date (the page says so, and does not issue in the same post).</summary>
    public bool DueDropped { get; init; }

    /// <summary>A due date typed together with another term or document date stays (the page says so).</summary>
    public bool DueKept { get; init; }
}

/// <summary>What <see cref="DocumentFormBinder.ToLine"/> read from the page of a line.</summary>
/// <param name="Line">The line (its id as stored; a new one has none).</param>
/// <param name="Errors">What could not be read, by the name of the field in the form (<c>Line.Quantity</c>).</param>
/// <param name="ItemChanged">The picker names another item than the one text, number, unit and price belong to: the page takes it first.</param>
public sealed record LineBinding(DocumentLineInput Line, IReadOnlyList<KeyValuePair<string, string>> Errors, bool ItemChanged);

/// <summary>
/// Between the forms of the editor and <see cref="DocumentInput"/> (V-05): <see cref="ToInput"/> reads the head of a document, <see cref="ToLine"/> the
/// page of one line (numbers in the language of the person with <see cref="DocumentFormat.TryRead"/>; only the fields the type declares);
/// <see cref="FromInput"/> and <see cref="Line"/> write them in the language of the person, without grouping, so that they come back unchanged.
/// <see cref="AddProblems"/> and <see cref="AddLineProblems"/> put the problems of a document at the fields they are about.
/// </summary>
public static class DocumentFormBinder
{
    /// <summary>The prefix of the names of the head (<c>Input.Subject</c>).</summary>
    public const string Prefix = "Input";

    /// <summary>The prefix of the names of the page of a line (<c>Line.Quantity</c>).</summary>
    public const string LinePrefix = "Line";

    /// <summary>The value of <see cref="DocumentForm.ContactOf"/> for a document without a contact (an empty field would post nothing).</summary>
    public const string NoContact = "-";

    /// <summary>The value of <see cref="DocumentLineForm.ItemOf"/> for a line without an item (an empty field would post nothing).</summary>
    public const string NoItem = "-";

    /// <summary>The choice of a payment term that is none of the company's: the days and percent typed.</summary>
    public const string CustomTerm = "custom";

    /// <summary>The most a quantity, a price and an amount may be (the columns of the core).</summary>
    private const decimal MaxQuantity = 99_999_999_999m;

    private const decimal MaxPrice = 99_999_999_999_999m;

    private const decimal MaxAmount = 9_999_999_999_999_999m;

    /// <summary>The most days of a payment term (the core's limit).</summary>
    private const int MaxDays = 3650;

    /// <summary>
    /// Reads the head <paramref name="form"/> of a document of <paramref name="type"/>, numbers in <paramref name="language"/>. <paramref name="stored"/> is
    /// the document as it is stored (null for a new one): what the form does not carry stays as it is there, the lines among it; the form only
    /// overwrites its own fields. What cannot be read, or what the core would refuse (a percent over 100, too many days, a period that ends before it
    /// begins), is named in <see cref="DocumentBinding.Errors"/> and left out of the input, so the page can still compute the rest; the form keeps the text.
    /// </summary>
    public static DocumentBinding ToInput(DocumentForm form, DocumentTypeDto type, IReadOnlyList<PaymentTermDto> terms, string language, DocumentInput? stored = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(terms);
        var errors = new Reader(language);
        var head = Prefix + ".";
        var basis = stored ?? new DocumentInput();

        // the contact of the snapshot in the form; a picker that names another one is taken by the page first (ContactChanged)
        var contactOf = form.ContactOf?.Trim() == NoContact ? string.Empty : form.ContactOf?.Trim();
        var contactId = Guid.TryParse(contactOf ?? form.ContactId, out var contact) ? contact : (Guid?)null;
        var contactChanged = contactOf is not null && !string.Equals(contactOf, form.ContactId?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var supplyDate = errors.Date(form.SupplyDate, head + nameof(DocumentForm.SupplyDate));
        var supplyDateTo = errors.Date(form.SupplyDateTo, head + nameof(DocumentForm.SupplyDateTo));
        if (supplyDate is { } from && supplyDateTo is { } to && to < from)
        {
            errors.Fail(head + nameof(DocumentForm.SupplyDateTo), "doc.Error.SupplyPeriod");
            supplyDateTo = null;
        }

        var input = basis with
        {
            Id = Guid.TryParse(form.Id, out var id) ? id : basis.Id,
            Revision = form.Revision,
            DocumentDate = errors.Date(form.DocumentDate, head + nameof(DocumentForm.DocumentDate)),
            SupplyDate = supplyDate,
            SupplyDateTo = supplyDateTo,
            ValidUntil = errors.Date(form.ValidUntil, head + nameof(DocumentForm.ValidUntil)),
            ContactId = contactId,
            Contact = Party(form.Contact, basis.ContactId == contactId ? basis.Contact : null),
            BillingAddress = Address(form.Billing, basis.BillingAddress),
            ShippingAddress = Address(form.Shipping, basis.ShippingAddress),
            Currency = Clean(form.Currency) is { Length: 3 } currency && currency.All(char.IsAsciiLetter) ? currency : null,
            PriceMode = Enum.TryParse<PriceMode>(form.PriceMode, true, out var mode) ? mode : PriceMode.Net,
            TaxCase = Clean(form.TaxCase),
            ExemptionReason = Clean(form.ExemptionReason),
            DiscountLabel = Clean(form.DiscountLabel),
            Reference = Clean(form.Reference),
            Subject = Clean(form.Subject),
            IntroText = Clean(form.IntroText),
            ClosingText = Clean(form.ClosingText),
            Language = Clean(form.Language),
            Fields = Fields(form.Fields, type.Fields, head + "Fields", errors.Number),
            Lines = basis.Lines ?? [],
        };

        // the e-invoice of a type that supports it; the Leitweg-ID counts only for an XRechnung (hidden, its field posts nothing and it stays)
        if (type.SupportsEInvoice && Enum.TryParse<EInvoiceFormat>(form.EInvoiceFormat, true, out var format) && Enum.IsDefined(format))
        {
            input = input with
            {
                EInvoiceFormat = format,
                BuyerReference = format == EInvoiceFormat.XRechnung ? Clean(form.BuyerReference) : basis.ContactId == contactId ? basis.BuyerReference : null,
            };
        }

        // free fields (without the module contacts): the name and the person are those of the addresses too while an address has none or still the one
        // the form was drawn with (NameShown, ContactPersonShown); a name of an address that differs stays
        if (form.NameShown is { } nameShown)
        {
            var (oldName, oldPerson) = (Shown(nameShown), Shown(form.ContactPersonShown));
            // the billing address also takes them when it has none; the shipping address only follows what it had of the partner
            DocumentAddressDto? Follow(DocumentAddressDto? address, bool fill) => address is null ? null : address with
            {
                Name = (fill && address.Name is null) || (address.Name is not null && address.Name == oldName) ? input.Contact?.Name ?? address.Name : address.Name,
                ContactPerson = (fill && address.ContactPerson is null) || (address.ContactPerson is not null && address.ContactPerson == oldPerson) ? input.Contact?.ContactPerson : address.ContactPerson,
            };
            input = input with { BillingAddress = Follow(input.BillingAddress, fill: true), ShippingAddress = Follow(input.ShippingAddress, fill: false) };
        }
        else if (input.BillingAddress is { Name: null } billing && input.Contact?.Name is { } partnerName)
        {
            input = input with { BillingAddress = billing with { Name = partnerName } };
        }

        if (input.Contact is { Country: null } party && input.BillingAddress?.Country is { } country)
        {
            input = input with { Contact = party with { Country = country } };
        }

        // a paper that takes something back by itself has amounts below zero (W-04): "10" takes ten off what comes back; what the file stated stays as it is
        decimal? Back(decimal? amount) => type.TakesBack && amount is > 0m && amount != basis.DiscountAmount ? -amount : amount;
        var discountName = head + nameof(DocumentForm.Discount);
        var discount = errors.Number(form.Discount, discountName);
        input = string.Equals(form.DiscountKind, "amount", StringComparison.Ordinal)
            ? input with { DiscountAmount = Back(errors.Within(discount, -MaxAmount, MaxAmount, discountName, "doc.Error.TooLarge")), DiscountPercent = null }
            : input with { DiscountPercent = errors.Within(discount, 0m, 100m, discountName, "doc.Error.Percent"), DiscountAmount = null };

        // the total on the paper of a partner (W-04): the one the form was drawn with leaves what an e-invoice stated, another one replaces it, an emptied one
        // lets the lines say it; what the partner rounded and what was paid before stay
        if (type.IsReceived && form.StatedShown is { } statedShown && (form.StatedGross?.Trim() ?? string.Empty) != (Shown(statedShown) ?? string.Empty))
        {
            var statedName = head + nameof(DocumentForm.StatedGross);
            var typed = errors.Within(errors.Number(form.StatedGross, statedName), -MaxAmount, MaxAmount, statedName, "doc.Error.TooLarge");
            var stated = new DocumentStatedDto
            {
                Gross = type.TakesBack && typed is { } back ? -Math.Abs(back) : typed,
                Rounding = basis.Stated?.Rounding ?? 0m,
                Prepaid = basis.Stated?.Prepaid ?? 0m,
            };
            input = input with { Stated = stated is { Gross: null, Rounding: 0m, Prepaid: 0m } ? null : stated };
        }

        if (Guid.TryParse(form.PaymentTerm, out var termId) && terms.FirstOrDefault(t => t.Id == termId) is { } term)
        {
            input = input with { PaymentTermDays = term.NetDays, CashDiscountPercent = term.CashDiscountPercent, CashDiscountDays = term.CashDiscountDays };
        }
        else
        {
            var percentName = head + nameof(DocumentForm.CashDiscountPercent);
            input = input with
            {
                PaymentTermDays = errors.Days(form.PaymentTermDays, head + nameof(DocumentForm.PaymentTermDays)) ?? Required(form.PaymentTerm == CustomTerm, form.PaymentTermDays, head + nameof(DocumentForm.PaymentTermDays)),
                CashDiscountPercent = errors.Within(errors.Number(form.CashDiscountPercent, percentName), 0m, 100m, percentName, "doc.Error.Percent") ?? 0m,
                CashDiscountDays = errors.Days(form.CashDiscountDays, head + nameof(DocumentForm.CashDiscountDays)) ?? 0,
            };
        }

        // a due date of its own goes with another term or another document date while it is still the one the form was drawn with (DueShown); a date
        // typed after the new term stays. Either way the page says it (DueDropped, DueKept).
        var dueDate = errors.Date(form.DueDate, head + nameof(DocumentForm.DueDate));
        var termChanged = form.TermShown is { Length: > 0 } shown && shown != form.PaymentTerm;
        var dateChanged = stored is not null && stored.DocumentDate != input.DocumentDate;
        var untouched = form.DueShown is null ? stored is null || dueDate == stored.DueDate : (form.DueDate ?? string.Empty) == (Shown(form.DueShown) ?? string.Empty);
        var dropped = (termChanged || dateChanged) && untouched && dueDate is not null;
        input = input with { DueDate = dropped ? null : dueDate };
        if (type.OnlyFromSource)
        {
            // the form of a document that is only made from another one does not carry the buyer: it is the one of that document
            input = input with { ContactId = basis.ContactId, Contact = basis.Contact, BillingAddress = basis.BillingAddress, BuyerReference = basis.BuyerReference };
        }

        if (!type.ShowPrices)
        {
            // nor does one without prices carry what belongs to them
            input = input with
            {
                Currency = basis.Currency,
                PriceMode = basis.PriceMode,
                TaxCase = basis.TaxCase,
                ExemptionReason = basis.ExemptionReason,
                DiscountPercent = basis.DiscountPercent,
                DiscountAmount = basis.DiscountAmount,
                DiscountLabel = basis.DiscountLabel,
                PaymentTermDays = basis.PaymentTermDays,
                CashDiscountPercent = basis.CashDiscountPercent,
                CashDiscountDays = basis.CashDiscountDays,
            };
        }

        if (type.Fields.Any(f => f.Key == PurchasingDocuments.TermsFrom))
        {
            // another term in the list is a person's word, also one of as many days as the supplier's
            input = termChanged ? ReceivedTerms.AsStated(input) : ReceivedTerms.Marked(input);
        }

        return new DocumentBinding(input, errors.List)
        {
            ContactChanged = contactChanged,
            DueDropped = dropped,
            DueKept = (termChanged || dateChanged) && !untouched && dueDate is not null,
        };

        int Required(bool required, string? text, string field)
        {
            if (required && string.IsNullOrWhiteSpace(text))
            {
                // "Andere" with emptied days is no 0
                errors.Fail(field, "doc.Error.Days");
            }

            return 0;
        }
    }

    /// <summary>
    /// Reads the page of a line of a document of <paramref name="type"/>, numbers in <paramref name="language"/>. <paramref name="stored"/> is the line as
    /// it is stored (null for a new one): what the page does not carry stays. <paramref name="extensionType"/> tells the kind of a field of an extension
    /// (<c>&lt;extension&gt;.&lt;key&gt;</c>); without it every value is text. A price that is still what the editor gave (<see cref="DocumentLineForm.AutoPrice"/>)
    /// keeps its source (it follows quantity, contact, date and price mode); a typed one has none. Without an item the line has no item number.
    /// </summary>
    public static LineBinding ToLine(DocumentLineForm form, DocumentTypeDto type, string language, DocumentLineInput? stored = null, Func<string, LineFieldType?>? extensionType = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(type);
        var errors = new Reader(language);
        var name = LinePrefix + ".";
        var basis = stored ?? new DocumentLineInput();
        var isText = form.IsText;

        // what the page drew (Line.Drawn): only that overlays the stored line; what it did not draw stays as stored (an item while the module
        // items is off, the data of an extension whose module is off, the description of a line of text). Without the list everything counts as drawn.
        var drawn = form.Drawn is { } list ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal) : null;
        bool D(string field) => drawn is null || drawn.Contains(field);

        // the picker names an item (its id, or without the script a number) that is not the one text, number and price belong to: the page takes it first
        var itemText = isText || !D(nameof(DocumentLineForm.ItemId)) ? null : form.ItemId?.Trim();
        var itemId = Guid.TryParse(itemText, out var item) ? item : (Guid?)null;
        var itemChanged = !string.IsNullOrEmpty(itemText) && form.ItemOf is { } itemOf && !string.Equals(itemText, itemOf.Trim(), StringComparison.OrdinalIgnoreCase);

        decimal? price = null;
        if (!isText && D(nameof(DocumentLineForm.UnitPrice)))
        {
            price = errors.Within(errors.Number(form.UnitPrice, name + nameof(DocumentLineForm.UnitPrice)), -MaxPrice, MaxPrice, name + nameof(DocumentLineForm.UnitPrice), "doc.Error.TooLarge");
            if (itemId is not null && string.IsNullOrWhiteSpace(form.UnitPrice) && !itemChanged)
            {
                errors.Fail(name + nameof(DocumentLineForm.UnitPrice), "doc.Error.PriceRequired");
            }
        }

        decimal? quantity = null;
        if (!isText && D(nameof(DocumentLineForm.Quantity)))
        {
            quantity = errors.Within(errors.Number(form.Quantity, name + nameof(DocumentLineForm.Quantity)), -MaxQuantity, MaxQuantity, name + nameof(DocumentLineForm.Quantity), "doc.Error.TooLarge");
            if (string.IsNullOrWhiteSpace(form.Quantity) && drawn is not null)
            {
                // an emptied quantity is no 1
                errors.Fail(name + nameof(DocumentLineForm.Quantity), "doc.Error.QuantityRequired");
            }
        }

        // a price is the editor's (from the item, a tier, a group, a source) while it is what the editor gave; typed, it is the person's
        var automatic = itemId is not null && !string.IsNullOrEmpty(form.AutoPrice) && string.Equals(form.AutoPrice.Trim(), form.UnitPrice?.Trim(), StringComparison.Ordinal);
        var keepItem = isText || !D(nameof(DocumentLineForm.ItemId));
        var line = basis with
        {
            Kind = isText ? DocumentLineKind.Text : DocumentLineKind.Item,
            ItemId = keepItem ? (isText ? null : basis.ItemId) : itemId,
            ItemNumber = keepItem ? (isText ? null : basis.ItemNumber) : itemId is null ? null : Clean(form.ItemNumber),
            Name = D(nameof(DocumentLineForm.Name)) ? Clean(form.Name) : basis.Name,
            Description = D(nameof(DocumentLineForm.Description)) ? Clean(form.Description) : basis.Description,
            Quantity = isText ? 0m : D(nameof(DocumentLineForm.Quantity)) ? quantity ?? (drawn is null ? 1m : basis.Quantity) : basis.Quantity,
            Unit = isText ? null : D(nameof(DocumentLineForm.Unit)) ? Clean(form.Unit) : basis.Unit,
            UnitPrice = isText ? 0m : D(nameof(DocumentLineForm.UnitPrice)) ? price ?? 0m : basis.UnitPrice,
            DiscountPercent = isText ? 0m : D(nameof(DocumentLineForm.DiscountPercent))
                ? errors.Within(errors.Number(form.DiscountPercent, name + nameof(DocumentLineForm.DiscountPercent)), 0m, 100m, name + nameof(DocumentLineForm.DiscountPercent), "doc.Error.Percent") ?? 0m
                : basis.DiscountPercent,
            RateClass = isText ? null : D(nameof(DocumentLineForm.RateClass)) ? Clean(form.RateClass) : basis.RateClass,
            TaxCase = isText ? null : D(nameof(DocumentLineForm.TaxCase)) ? Clean(form.TaxCase) : basis.TaxCase,
            SourceLineId = Guid.TryParse(form.SourceLineId, out var source) ? source : basis.SourceLineId,
            PriceSource = automatic ? Clean(form.PriceSource) ?? string.Empty : null,
            PriceMissing = false,
            Fields = isText ? basis.Fields : drawn is null
                ? Fields(form.Fields, type.LineFields, name + "Fields", errors.Number)
                : Overlay(basis.Fields, Fields(form.Fields, type.LineFields, name + "Fields", errors.Number), type.LineFields.Select(f => f.Key).Where(k => D("Fields[" + k + "]"))),
            Extensions = isText ? basis.Extensions : drawn is null
                ? Extensions(form.Ext, key => extensionType?.Invoke(key), name + "Ext", errors.Number)
                : OverlayExtensions(basis.Extensions, Extensions(form.Ext, key => extensionType?.Invoke(key), name + "Ext", errors.Number), drawn.Where(d => d.StartsWith("Ext[", StringComparison.Ordinal)).Select(d => d[4..^1])),
        };

        return new LineBinding(line, errors.List, itemChanged);
    }

    /// <summary>The fields of <paramref name="stored"/> with the <paramref name="drawn"/> keys taken from <paramref name="posted"/> (gone when not posted).</summary>
    private static Dictionary<string, JsonElement>? Overlay(IReadOnlyDictionary<string, JsonElement>? stored, Dictionary<string, JsonElement>? posted, IEnumerable<string> drawn)
    {
        var result = stored is null ? new Dictionary<string, JsonElement>(StringComparer.Ordinal) : new Dictionary<string, JsonElement>(stored, StringComparer.Ordinal);
        foreach (var key in drawn)
        {
            if (posted is not null && posted.TryGetValue(key, out var value))
            {
                result[key] = value;
            }
            else
            {
                result.Remove(key);
            }
        }

        return result.Count == 0 ? null : result;
    }

    /// <summary>
    /// The data of the extensions of <paramref name="stored"/> with the <paramref name="drawn"/> fields (<c>&lt;extension&gt;.&lt;key&gt;</c>) taken from
    /// <paramref name="posted"/>; an extension or a key the page did not draw stays as it is (its module may be off and on again).
    /// </summary>
    private static Dictionary<string, JsonElement>? OverlayExtensions(IReadOnlyDictionary<string, JsonElement>? stored, Dictionary<string, JsonElement>? posted, IEnumerable<string> drawn)
    {
        var result = stored is null ? new Dictionary<string, JsonElement>(StringComparer.Ordinal) : new Dictionary<string, JsonElement>(stored, StringComparer.Ordinal);
        foreach (var group in drawn.Where(d => d.LastIndexOf('.') > 0).GroupBy(d => d[..d.LastIndexOf('.')], StringComparer.Ordinal))
        {
            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (result.TryGetValue(group.Key, out var old) && old.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in old.EnumerateObject())
                {
                    fields[property.Name] = property.Value.Clone();
                }
            }

            var given = posted is not null && posted.TryGetValue(group.Key, out var value) && value.ValueKind == JsonValueKind.Object ? value : (JsonElement?)null;
            foreach (var key in group.Select(d => d[(d.LastIndexOf('.') + 1)..]))
            {
                if (given is { } g && g.TryGetProperty(key, out var field))
                {
                    fields[key] = field.Clone();
                }
                else
                {
                    fields.Remove(key);
                }
            }

            if (fields.Count == 0)
            {
                result.Remove(group.Key);
            }
            else
            {
                result[group.Key] = JsonSerializer.SerializeToElement(fields);
            }
        }

        return result.Count == 0 ? null : result;
    }

    /// <summary>
    /// The head of <paramref name="input"/> as the form shows it, numbers in <paramref name="language"/> without grouping (so that <see cref="ToInput"/> reads
    /// them back unchanged); the term of the company it matches is chosen.
    /// </summary>
    public static DocumentForm FromInput(DocumentInput input, IReadOnlyList<PaymentTermDto> terms, string language)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(terms);
        var term = terms
            .Where(t => t.NetDays == input.PaymentTermDays && t.CashDiscountPercent == input.CashDiscountPercent && t.CashDiscountDays == input.CashDiscountDays)
            .OrderByDescending(t => t.IsDefault)
            .FirstOrDefault();
        var termChoice = term?.Id.ToString("D") ?? CustomTerm;
        var statedGross = input.Stated is not { } stated ? null : stated.Taxes.Count > 0 ? stated.Taxes.Sum(t => t.Net + t.Tax) : stated.Gross;
        var statedText = DocumentFormat.Amount(statedGross, language);
        return new DocumentForm
        {
            Id = input.Id?.ToString("D"),
            Revision = input.Revision,
            DocumentDate = DocumentFormat.Iso(input.DocumentDate),
            SupplyDate = DocumentFormat.Iso(input.SupplyDate),
            SupplyDateTo = DocumentFormat.Iso(input.SupplyDateTo),
            ValidUntil = DocumentFormat.Iso(input.ValidUntil),
            DueDate = DocumentFormat.Iso(input.DueDate),
            ContactId = input.ContactId?.ToString("D"),
            ContactOf = input.ContactId?.ToString("D") ?? NoContact,
            Contact = Party(input.Contact),
            Billing = Address(input.BillingAddress),
            Shipping = Address(input.ShippingAddress),
            PriceMode = input.PriceMode.ToString(),
            Currency = input.Currency,
            TaxCase = input.TaxCase,
            ExemptionReason = input.ExemptionReason,
            DiscountKind = input.DiscountAmount is { } and not 0m ? "amount" : "percent",
            Discount = input.DiscountAmount is { } amount and not 0m
                ? DocumentFormat.Amount(amount, language)
                : DocumentFormat.Percent(input.DiscountPercent, language, blankZero: true),
            DiscountLabel = input.DiscountLabel,
            StatedGross = statedText,
            StatedShown = ShownOf(statedText),
            PaymentTerm = termChoice,
            TermShown = termChoice,
            PaymentTermDays = DocumentFormat.Whole(input.PaymentTermDays),
            CashDiscountPercent = DocumentFormat.Percent(input.CashDiscountPercent, language),
            CashDiscountDays = DocumentFormat.Whole(input.CashDiscountDays),
            Reference = input.Reference,
            Subject = input.Subject,
            IntroText = input.IntroText,
            ClosingText = input.ClosingText,
            Language = input.Language,
            Fields = Texts(input.Fields, language),
            EInvoiceFormat = (input.EInvoiceFormat ?? EInvoiceFormat.None).ToString(),
            BuyerReference = input.BuyerReference,
            NameShown = ShownOf(input.Contact?.Name),
            ContactPersonShown = ShownOf(input.Contact?.ContactPerson),
            DueShown = ShownOf(DocumentFormat.Iso(input.DueDate)),
        };
    }

    /// <summary>A line of a document as its page shows it, numbers in <paramref name="language"/> without grouping.</summary>
    public static DocumentLineForm Line(DocumentLineInput line, string language)
    {
        ArgumentNullException.ThrowIfNull(line);
        var isText = line.Kind == DocumentLineKind.Text;
        var price = isText || line.PriceMissing ? null : DocumentFormat.Price(line.UnitPrice, language);
        return new DocumentLineForm
        {
            Kind = line.Kind.ToString(),
            ItemId = line.ItemId?.ToString("D"),
            ItemOf = line.ItemId?.ToString("D") ?? NoItem,
            FilledBy = line.ItemId?.ToString("D"),
            ItemNumber = line.ItemNumber,
            Name = line.Name,
            Description = line.Description,
            Quantity = isText ? null : DocumentFormat.Quantity(line.Quantity, language),
            Unit = line.Unit,
            UnitPrice = price,
            AutoPrice = line.PriceSource is null ? null : price,
            DiscountPercent = isText ? null : DocumentFormat.Percent(line.DiscountPercent, language, blankZero: true),
            RateClass = line.RateClass,
            TaxCase = line.TaxCase,
            SourceLineId = line.SourceLineId?.ToString("D"),
            PriceSource = line.PriceSource,
            PriceMissing = line.PriceMissing,
            Fields = Texts(line.Fields, language),
            Ext = Flatten(line.Extensions, language),
        };
    }

    /// <summary>
    /// Puts the problems of the head of a document into <paramref name="state"/> at the field they are about (<see cref="FieldName"/>); a problem of a line
    /// is the line's (its page shows it, the table names it), so it is left out.
    /// </summary>
    public static void AddProblems(ModelStateDictionary state, IEnumerable<DocumentProblemDto> problems)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(problems);
        foreach (var problem in problems.Where(p => p.LineId is null))
        {
            Add(state, FieldName(problem.Field), problem.Text);
        }
    }

    /// <summary>Puts the problems of the line <paramref name="lineId"/> into <paramref name="state"/> at the fields of its page (<see cref="LineFieldName"/>).</summary>
    public static void AddLineProblems(ModelStateDictionary state, IEnumerable<DocumentProblemDto> problems, Guid lineId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(problems);
        foreach (var problem in problems.Where(p => p.LineId == lineId))
        {
            Add(state, LineFieldName(problem.Field), problem.Text);
        }
    }

    /// <summary>
    /// The name of the field of the head a problem is about: its <paramref name="field"/> (<c>Contact.VatId</c>, <c>Fields.project</c> …); empty for the
    /// whole document. A problem of the partner's tax data stands at the tax case (the editor shows the partner as a card).
    /// </summary>
    public static string FieldName(string? field)
    {
        var head = Prefix + ".";
        return field switch
        {
            null or "" => string.Empty,
            "TaxCase" or "Company" => head + nameof(DocumentForm.TaxCase),
            _ when field.StartsWith("Contact.", StringComparison.Ordinal) => head + nameof(DocumentForm.TaxCase),
            "Contact" or "ContactId" => head + nameof(DocumentForm.ContactId),
            "BillingAddress" => head + "Billing.City",
            "ShippingAddress" => head + "Shipping.City",
            _ when field.StartsWith("Lines", StringComparison.Ordinal) => head + "Lines",
            _ when field.StartsWith("Fields.", StringComparison.Ordinal) => $"{head}Fields[{field["Fields.".Length..]}]",
            "DiscountAmount" or "DiscountPercent" => head + nameof(DocumentForm.Discount),
            "PaymentTermDays" or "CashDiscountPercent" or "CashDiscountDays" => head + nameof(DocumentForm.PaymentTerm),
            "Stated" => head + nameof(DocumentForm.StatedGross),
            _ => head + field,
        };
    }

    /// <summary>
    /// The name of the field of the page of a line a problem of that line is about: its <paramref name="field"/> (<c>Lines.Quantity</c>,
    /// <c>ext.&lt;Id&gt;.&lt;Key&gt;</c>, <c>Lines.Fields.color</c> …); the text of the line for the line as a whole.
    /// </summary>
    public static string LineFieldName(string? field)
    {
        var prefix = LinePrefix + ".";
        return field switch
        {
            null or "Lines" or "Lines.Name" => prefix + nameof(DocumentLineForm.Name),
            _ when field.StartsWith(LineExtensionsResult.Prefix, StringComparison.Ordinal) => $"{prefix}Ext[{field[LineExtensionsResult.Prefix.Length..]}]",
            _ when field.StartsWith("Lines.Fields.", StringComparison.Ordinal) => $"{prefix}Fields[{field["Lines.Fields.".Length..]}]",
            "Lines.CaseKey" or "TaxCase" or "ExemptionReason" => prefix + nameof(DocumentLineForm.TaxCase),
            _ when field.StartsWith("Contact.", StringComparison.Ordinal) || field == "Company" => prefix + nameof(DocumentLineForm.TaxCase),
            "Lines.RateClass" or "Lines.SupplyDate" or "Lines.DestinationCountry" => prefix + nameof(DocumentLineForm.RateClass),
            _ when field.StartsWith("Lines.", StringComparison.Ordinal) => prefix + field["Lines.".Length..],
            _ => prefix + nameof(DocumentLineForm.Name),
        };
    }

    /// <summary>A value as a hidden field of what the form was drawn with: with a mark in front, so that an empty value still posts.</summary>
    public static string ShownOf(string? value) => "=" + (value ?? string.Empty);

    /// <summary>The value of a hidden field of <see cref="ShownOf"/>; null for an empty one.</summary>
    private static string? Shown(string? posted) => posted is { Length: > 1 } text && text[0] == '=' ? text[1..] : null;

    private static void Add(ModelStateDictionary state, string key, string text)
    {
        if (!state.TryGetValue(key, out var entry) || entry.Errors.All(e => e.ErrorMessage != text))
        {
            state.AddModelError(key, text);
        }
    }

    /// <summary>Reads dates and numbers of a form in the language of the person and notes what could not be read, by the name of its field.</summary>
    private sealed class Reader(string language)
    {
        public List<KeyValuePair<string, string>> List { get; } = [];

        public void Fail(string name, string key, params object[] args) => List.Add(new(name, Text.In(language, key, args)));

        public DateOnly? Date(string? text, string name)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return date;
            }

            Fail(name, "doc.Error.Date");
            return null;
        }

        public decimal? Number(string? text, string name)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DocumentFormat.TryRead(text, language, out var value))
            {
                return value;
            }

            Fail(name, "doc.Error.Number");
            return null;
        }

        public decimal? Within(decimal? value, decimal min, decimal max, string name, string key)
        {
            if (value is { } v && (v < min || v > max))
            {
                Fail(name, key, max);
                return null;
            }

            return value;
        }

        public int? Days(string? text, string name) =>
            Within(Number(text, name), 0m, MaxDays, name, "doc.Error.Days") is { } days ? (int)decimal.Round(days) : null;
    }

    // ------------------------------------------------------------------------------------------------------------- parts

    private static DocumentPartyDto? Party(DocumentPartyForm form, DocumentPartyDto? basis)
    {
        var party = (basis ?? new DocumentPartyDto()) with
        {
            Number = Clean(form.Number),
            Name = Clean(form.Name),
            NameLine2 = Clean(form.NameLine2),
            ContactPerson = Clean(form.ContactPerson),
            Email = Clean(form.Email),
            Country = Clean(form.Country)?.ToUpperInvariant(),
            IsBusiness = IsTrue(form.IsBusiness),
            VatId = Clean(form.VatId),
            TaxNumber = Clean(form.TaxNumber),
            BuyerReference = Clean(form.BuyerReference),
            InvoiceEmail = Clean(form.InvoiceEmail),
            Language = Clean(form.Language),
        };
        return party == (basis ?? new DocumentPartyDto()) with { Number = null, Name = null, NameLine2 = null, ContactPerson = null, Email = null, Country = null, IsBusiness = false, VatId = null, TaxNumber = null, BuyerReference = null, InvoiceEmail = null, Language = null }
            ? null
            : party;
    }

    private static DocumentPartyForm Party(DocumentPartyDto? party) => party is null ? new() : new()
    {
        Number = party.Number,
        Name = party.Name,
        NameLine2 = party.NameLine2,
        ContactPerson = party.ContactPerson,
        Email = party.Email,
        Country = party.Country,
        IsBusiness = party.IsBusiness ? "true" : "false",
        VatId = party.VatId,
        TaxNumber = party.TaxNumber,
        BuyerReference = party.BuyerReference,
        InvoiceEmail = party.InvoiceEmail,
        Language = party.Language,
    };

    private static DocumentAddressDto? Address(DocumentAddressForm form, DocumentAddressDto? basis) => form.IsEmpty ? null : (basis ?? new DocumentAddressDto()) with
    {
        Name = Clean(form.Name),
        NameLine2 = Clean(form.NameLine2),
        ContactPerson = Clean(form.ContactPerson),
        Street = Clean(form.Street),
        Street2 = Clean(form.Street2),
        PostalCode = Clean(form.PostalCode),
        City = Clean(form.City),
        Country = Clean(form.Country)?.ToUpperInvariant(),
    };

    private static DocumentAddressForm Address(DocumentAddressDto? address) => address is null ? new() : new()
    {
        Name = address.Name,
        NameLine2 = address.NameLine2,
        ContactPerson = address.ContactPerson,
        Street = address.Street,
        Street2 = address.Street2,
        PostalCode = address.PostalCode,
        City = address.City,
        Country = address.Country,
    };

    /// <summary>The declared fields of <paramref name="values"/> as JSON of their kind; every other key is dropped.</summary>
    private static Dictionary<string, JsonElement>? Fields(
        Dictionary<string, string?>? values,
        IReadOnlyList<DocumentFieldDto> definitions,
        string name,
        Func<string?, string, decimal?> number)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (!values.TryGetValue(definition.Key, out var text) || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            switch (definition.Type)
            {
                case DocumentFieldType.Number:
                    if (number(text, $"{name}[{definition.Key}]") is { } value)
                    {
                        fields[definition.Key] = JsonSerializer.SerializeToElement(value);
                    }

                    break;
                case DocumentFieldType.Bool:
                    fields[definition.Key] = JsonSerializer.SerializeToElement(IsTrue(text));
                    break;
                default:
                    fields[definition.Key] = JsonSerializer.SerializeToElement(text.Trim());
                    break;
            }
        }

        return fields.Count == 0 ? null : fields;
    }

    /// <summary>The fields of the extensions (<c>&lt;extension&gt;.&lt;key&gt;</c>) as one JSON object per extension.</summary>
    private static Dictionary<string, JsonElement>? Extensions(
        Dictionary<string, string?>? values,
        Func<string, LineFieldType?> kindOf,
        string name,
        Func<string?, string, decimal?> number)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var data = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var extension in values.Where(v => v.Key.LastIndexOf('.') > 0).GroupBy(v => v.Key[..v.Key.LastIndexOf('.')], StringComparer.Ordinal))
        {
            var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, text) in extension)
            {
                var field = key[(key.LastIndexOf('.') + 1)..];
                switch (kindOf(key))
                {
                    case LineFieldType.Bool:
                        fields[field] = IsTrue(text);
                        break;
                    case LineFieldType.Number:
                        if (number(text, $"{name}[{key}]") is { } value)
                        {
                            fields[field] = value;
                        }

                        break;
                    default:
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            fields[field] = text.Trim();
                        }

                        break;
                }
            }

            data[extension.Key] = JsonSerializer.SerializeToElement(fields);
        }

        return data.Count == 0 ? null : data;
    }

    /// <summary>JSON values as the form shows them.</summary>
    private static Dictionary<string, string?> Texts(IReadOnlyDictionary<string, JsonElement>? values, string language) =>
        values is null
            ? new(StringComparer.Ordinal)
            : values.ToDictionary(v => v.Key, v => Show(v.Value, language), StringComparer.Ordinal);

    /// <summary>The data of the extensions as <c>&lt;extension&gt;.&lt;key&gt;</c> → text.</summary>
    private static Dictionary<string, string?> Flatten(IReadOnlyDictionary<string, JsonElement>? data, string language)
    {
        var flat = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (extension, value) in data ?? new Dictionary<string, JsonElement>())
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var property in value.EnumerateObject())
            {
                flat[extension + "." + property.Name] = Show(property.Value, language);
            }
        }

        return flat;
    }

    private static string? Show(JsonElement value, string language) => value.ValueKind switch
    {
        JsonValueKind.Number => DocumentFormat.Number(value.GetDecimal(), language),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => value.GetRawText(),
    };

    private static bool IsTrue(string? text) =>
        text is not null && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text.Equals("on", StringComparison.OrdinalIgnoreCase));

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
