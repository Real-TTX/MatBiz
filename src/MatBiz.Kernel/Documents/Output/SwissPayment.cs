using MatBiz.Contracts.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Rendering;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The Swiss payment of a document (X-04), the one place that decides it for the paper (<see cref="PrintDocumentBuilder"/>), the e-invoice
/// (<see cref="EInvoiceDataBuilder"/>: the reference as BT-83) and the notice at the draft (<see cref="DocumentService"/>): the account of the
/// seller (CH or LI; a QR-IBAN only for CHF), the holder of the account as the creditor, the QR reference from the digits of the number with a
/// QR-IBAN, else a creditor reference (RF), the amount to pay, the billing address as the debtor when it is complete (else the blank field).
/// </summary>
internal static class SwissPayment
{
    /// <summary>The notice when the payment part cannot be made (<c>doc.Problem.&lt;code&gt;</c>).</summary>
    public const string NoAccount = "qr_bill_account";

    public const string QrIbanNeedsChf = "qr_bill_qr_iban_chf";

    public const string NoAddress = "qr_bill_address";

    public const string Invalid = "qr_bill_invalid";

    /// <summary>The payment part or why there is none; nothing at all (both null) when the profile has none or nothing is to be paid.</summary>
    public static (PrintSwissQrBill? Bill, string? Problem) Of(TaxProfile profile, string? number, string currency, decimal payable,
        DocumentSellerDto seller, DocumentAddressDto? billing, DocumentPartyDto? contact)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(seller);
        if (profile.PaymentSlip != PaymentSlip.SwissQrBill || payable <= 0m)
        {
            return (null, null);
        }

        var iban = Clean(seller.Iban)?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (iban is null || !(iban.StartsWith("CH", StringComparison.Ordinal) || iban.StartsWith("LI", StringComparison.Ordinal)))
        {
            return (null, NoAccount);
        }

        if (SwissQrBills.IsQrIban(iban) && !string.Equals(currency, "CHF", StringComparison.OrdinalIgnoreCase))
        {
            return (null, QrIbanNeedsChf);
        }

        if (Clean(seller.PostalCode) is null || Clean(seller.City) is null)
        {
            return (null, NoAddress);
        }

        // a draft has no number yet: its check takes a placeholder (a reference of zeros only is no valid QR reference)
        var digits = number ?? "1";
        var bill = new PrintSwissQrBill
        {
            Account = iban,
            Creditor = new QrBillAddress(Cut(Clean(seller.AccountHolder) ?? seller.Name, 70), Clean(seller.Street), null, Cut(seller.PostalCode, 16),
                Cut(seller.City, 35), (Clean(seller.Country) ?? profile.Country).ToUpperInvariant()),
            Amount = payable,
            Currency = currency,
            Debtor = Debtor(billing, contact, seller, profile),
            Reference = SwissQrBills.IsQrIban(iban) ? SwissQrBills.QrReference(digits) : SwissQrBills.CreditorReference(digits),
            Message = number,
        };
        return SwissQrBills.Check(bill).Count == 0 ? (bill, null) : (null, Invalid);
    }

    /// <summary>The debtor of the payment part: the billing address when name, postal code, town and country are there; else none (the blank field).</summary>
    private static QrBillAddress? Debtor(DocumentAddressDto? address, DocumentPartyDto? contact, DocumentSellerDto seller, TaxProfile profile)
    {
        var name = Clean(address?.Name) ?? Clean(contact?.Name);
        var country = (Clean(address?.Country) ?? Clean(contact?.Country) ?? Clean(seller.Country) ?? profile.Country).ToUpperInvariant();
        if (address is null || name is null || Clean(address.PostalCode) is null || Clean(address.City) is null || country.Length != 2)
        {
            return null;
        }

        return new QrBillAddress(Cut(name, 70), Clean(address.Street), null, Cut(address.PostalCode, 16), Cut(address.City, 35), country);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Cut(string? text, int length)
    {
        var clean = Clean(text) ?? string.Empty;
        return clean.Length <= length ? clean : clean[..length];
    }
}
