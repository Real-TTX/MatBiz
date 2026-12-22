using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Contacts.Models;

/// <summary>
/// A contact (table <c>contacts.Contact</c>, record type <c>contacts.contact</c>): a company or a person, customer, supplier, both or neither
/// (a prospect). Replaces generation 2's separate masters <c>Customer</c> and <c>Supplier</c>.
/// </summary>
internal sealed class Contact : CompanyEntity, IHasCustomValues
{
    public const int NameLength = 200;
    public const int NumberLength = 40;
    public const int TextLength = 200;
    public const int ShortLength = 60;
    public const int RemarksLength = 4000;

    public string Number { get; set; } = string.Empty;

    public ContactKind Kind { get; set; } = ContactKind.Company;

    public ContactStatus Status { get; set; } = ContactStatus.Active;

    public bool IsCustomer { get; set; }

    public bool IsSupplier { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Addition { get; set; }

    public string? Salutation { get; set; }

    public string? Title { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Mobile { get; set; }

    public string? Website { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    public string? Language { get; set; }

    public bool IsBusiness { get; set; }

    public string? VatId { get; set; }

    public string? TaxNumber { get; set; }

    public string? BuyerReference { get; set; }

    public string? InvoiceEmail { get; set; }

    public string? Iban { get; set; }

    public string? Bic { get; set; }

    public int? PaymentTermDays { get; set; }

    public string? TaxCase { get; set; }

    public string? PriceGroup { get; set; }

    public string? Industry { get; set; }

    public string? Group { get; set; }

    public string? Source { get; set; }

    /// <summary>The parent company (inner id); never the contact itself or one of its descendants.</summary>
    public long? ParentId { get; set; }

    public List<string> Tags { get; set; } = [];

    [NoAudit]
    public string? Remarks { get; set; }

    public string? CustomValues { get; set; }

    public List<ContactAddress> Addresses { get; set; } = [];
}
