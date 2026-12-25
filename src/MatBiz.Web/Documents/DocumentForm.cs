namespace MatBiz.Web.Documents;

/// <summary>
/// The form of the head of a document (V-05) as it is posted: every value as text, as it was typed ("1.234,56"). The lines are not part of it: each
/// has a page of its own (<see cref="DocumentLineForm"/>). <see cref="DocumentFormBinder"/> turns it into a <c>DocumentInput</c> and back. The snapshot
/// of the contact and its addresses travel as fields too (hidden while a contact is chosen, free fields without the module <c>contacts</c>).
/// </summary>
public sealed class DocumentForm
{
    /// <summary>The document (empty for a new one).</summary>
    public string? Id { get; set; }

    /// <summary>The revision the form was drawn from.</summary>
    public long? Revision { get; set; }

    public string? DocumentDate { get; set; }

    public string? SupplyDate { get; set; }

    public string? SupplyDateTo { get; set; }

    public string? ValidUntil { get; set; }

    /// <summary>A due date of its own; empty is the date plus the days of the payment term.</summary>
    public string? DueDate { get; set; }

    /// <summary>The contact chosen in the picker: its id, or (without the script) a number or a name to look for.</summary>
    public string? ContactId { get; set; }

    /// <summary>The contact the snapshot of the form belongs to: when <see cref="ContactId"/> differs, the page takes the contact first.</summary>
    public string? ContactOf { get; set; }

    /// <summary>The contact person chosen (an id); empty for the main one; <c>kept</c> leaves the person of the document as it is.</summary>
    public string? PersonId { get; set; }

    /// <summary>The address chosen for billing: <c>main</c> or the id of a further address; <c>kept</c> leaves the address of the document.</summary>
    public string? BillingChoice { get; set; }

    /// <summary>The address chosen for shipping: empty (the billing address), <c>main</c>, the id of a further address or <c>kept</c>.</summary>
    public string? ShippingChoice { get; set; }

    public DocumentPartyForm Contact { get; set; } = new();

    public DocumentAddressForm Billing { get; set; } = new();

    public DocumentAddressForm Shipping { get; set; } = new();

    /// <summary><c>Net</c> or <c>Gross</c>.</summary>
    public string? PriceMode { get; set; }

    public string? Currency { get; set; }

    public string? TaxCase { get; set; }

    public string? ExemptionReason { get; set; }

    /// <summary><c>percent</c> or <c>amount</c>: what <see cref="Discount"/> means.</summary>
    public string? DiscountKind { get; set; }

    public string? Discount { get; set; }

    public string? DiscountLabel { get; set; }

    /// <summary>The total on the paper of a partner (W-04), as it was typed; empty: the total is worked out. Only types that are received have it.</summary>
    public string? StatedGross { get; set; }

    /// <summary>The total the form was drawn with (<c>=</c> in front): only another one replaces the amounts of an e-invoice.</summary>
    public string? StatedShown { get; set; }

    /// <summary>The payment term chosen: the id of a term of the company, or <c>custom</c> for the days and percent below.</summary>
    public string? PaymentTerm { get; set; }

    /// <summary>The payment term the form was drawn with: when another one is chosen, a due date of its own goes.</summary>
    public string? TermShown { get; set; }

    public string? PaymentTermDays { get; set; }

    public string? CashDiscountPercent { get; set; }

    public string? CashDiscountDays { get; set; }

    public string? Reference { get; set; }

    public string? Subject { get; set; }

    public string? IntroText { get; set; }

    public string? ClosingText { get; set; }

    public string? Language { get; set; }

    /// <summary>The fields of the document type, by key.</summary>
    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The e-invoice (V-08): <c>None</c>, <c>Zugferd</c> or <c>XRechnung</c>; only for types that support it.</summary>
    public string? EInvoiceFormat { get; set; }

    /// <summary>The Leitweg-ID (BT-10): only read for an XRechnung (the field is hidden otherwise and posts nothing).</summary>
    public string? BuyerReference { get; set; }

    /// <summary>The name of the partner the form was drawn with (<c>=</c> in front; free fields only): an address with this name follows a new one.</summary>
    public string? NameShown { get; set; }

    /// <summary>The contact person the form was drawn with (<c>=</c> in front; free fields only).</summary>
    public string? ContactPersonShown { get; set; }

    /// <summary>The due date the form was drawn with (<c>=</c> in front): only that one goes with another term or date.</summary>
    public string? DueShown { get; set; }

    /// <summary>The choices of person and addresses the form was drawn with: only a select whose value differs changes something.</summary>
    public string? PersonChoiceShown { get; set; }

    public string? BillingChoiceShown { get; set; }

    public string? ShippingChoiceShown { get; set; }

    /// <summary>The gross total the page showed last (invariant; the script keeps it up to date): an action issues only what was shown.</summary>
    public string? ShownGross { get; set; }

    /// <summary>A new document as a copy of this one: its lines come with it when it is saved first.</summary>
    public string? CopyOf { get; set; }

    /// <summary>The snapshot of the partner and its addresses as fields of the form: what a page does not show travels hidden, so that saving erases nothing.</summary>
    public IEnumerable<(string Name, string? Value)> Snapshot()
    {
        var c = Contact;
        yield return ("Input.Contact.Number", c.Number);
        yield return ("Input.Contact.Name", c.Name);
        yield return ("Input.Contact.NameLine2", c.NameLine2);
        yield return ("Input.Contact.ContactPerson", c.ContactPerson);
        yield return ("Input.Contact.Email", c.Email);
        yield return ("Input.Contact.Country", c.Country);
        yield return ("Input.Contact.IsBusiness", c.IsBusiness);
        yield return ("Input.Contact.VatId", c.VatId);
        yield return ("Input.Contact.TaxNumber", c.TaxNumber);
        yield return ("Input.Contact.BuyerReference", c.BuyerReference);
        yield return ("Input.Contact.InvoiceEmail", c.InvoiceEmail);
        yield return ("Input.Contact.Language", c.Language);
        foreach (var (prefix, a) in new[] { ("Input.Billing.", Billing), ("Input.Shipping.", Shipping) })
        {
            yield return (prefix + "Name", a.Name);
            yield return (prefix + "NameLine2", a.NameLine2);
            yield return (prefix + "ContactPerson", a.ContactPerson);
            yield return (prefix + "Street", a.Street);
            yield return (prefix + "Street2", a.Street2);
            yield return (prefix + "PostalCode", a.PostalCode);
            yield return (prefix + "City", a.City);
            yield return (prefix + "Country", a.Country);
        }
    }
}

/// <summary>The partner of the document as the form holds it.</summary>
public sealed class DocumentPartyForm
{
    public string? Number { get; set; }

    public string? Name { get; set; }

    public string? NameLine2 { get; set; }

    public string? ContactPerson { get; set; }

    public string? Email { get; set; }

    public string? Country { get; set; }

    /// <summary><c>true</c> for a business.</summary>
    public string? IsBusiness { get; set; }

    public string? VatId { get; set; }

    public string? TaxNumber { get; set; }

    public string? BuyerReference { get; set; }

    public string? InvoiceEmail { get; set; }

    public string? Language { get; set; }
}

/// <summary>An address of the document as the form holds it.</summary>
public sealed class DocumentAddressForm
{
    public string? Name { get; set; }

    public string? NameLine2 { get; set; }

    public string? ContactPerson { get; set; }

    public string? Street { get; set; }

    public string? Street2 { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    /// <summary>Whether nothing is filled in.</summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Street) && string.IsNullOrWhiteSpace(PostalCode) && string.IsNullOrWhiteSpace(City);
}

/// <summary>A line of the document as the page of the line holds it (<c>Line.&lt;Field&gt;</c>).</summary>
public sealed class DocumentLineForm
{

    /// <summary>The fields the page drew, by name (<c>ItemId,Name,…,Ext[vtest.serial.serial]</c>): only these overlay the stored line.</summary>
    public string? Drawn { get; set; }

    /// <summary><c>Item</c> or <c>Text</c>.</summary>
    public string? Kind { get; set; }

    /// <summary>The item chosen in the picker: its id, or (without the script) a number to look for.</summary>
    public string? ItemId { get; set; }

    /// <summary>The item the text, unit, number and price of the line belong to: when <see cref="ItemId"/> differs, the page takes the item first.</summary>
    public string? ItemOf { get; set; }

    /// <summary>
    /// The item whose text, unit, rate and fields MatBiz wrote into the form last, also after the picker was cleared: on a new line of a paper of a partner they
    /// are not what the paper says, and another item replaces them (W-04).
    /// </summary>
    public string? FilledBy { get; set; }

    public string? ItemNumber { get; set; }

    /// <summary>The text of the line (free text is allowed); the text of a line of text.</summary>
    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Quantity { get; set; }

    public string? Unit { get; set; }

    public string? UnitPrice { get; set; }

    public string? DiscountPercent { get; set; }

    public string? RateClass { get; set; }

    /// <summary>A tax case of the line itself; empty follows the document.</summary>
    public string? TaxCase { get; set; }

    public string? SourceLineId { get; set; }

    /// <summary>Where the price came from (the item, a tier, a source), a hint only; empty for a price typed by hand.</summary>
    public string? PriceSource { get; set; }

    /// <summary>The item has no price and no source gave one: the field stays empty and asks for one (not posted).</summary>
    public bool PriceMissing { get; set; }

    /// <summary>The price as the editor gave it: while the price field still shows it, the price follows quantity, contact, date and price mode.</summary>
    public string? AutoPrice { get; set; }

    /// <summary>The fields of the lines of the type, by key.</summary>
    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The fields of the extensions of lines (K-13), by <c>&lt;extension id&gt;.&lt;key&gt;</c>.</summary>
    public Dictionary<string, string?> Ext { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Whether it is a line of text.</summary>
    public bool IsText => string.Equals(Kind, "Text", StringComparison.OrdinalIgnoreCase);
}
