namespace MatBiz.Contracts.Contacts;

/// <summary>What a contact is: a company (an organisation) or a person.</summary>
public enum ContactKind
{
    /// <summary>A company, an authority, an association.</summary>
    Company = 0,

    /// <summary>A person: a private customer, or a contact person of companies (<c>ContactLink</c>).</summary>
    Person = 1,
}

/// <summary>The state of a contact.</summary>
public enum ContactStatus
{
    /// <summary>A prospect: not yet a customer.</summary>
    Lead = 0,

    /// <summary>In use: offered in pickers and the search.</summary>
    Active = 1,

    /// <summary>Out of use: kept, but no longer offered in pickers.</summary>
    Inactive = 2,

    /// <summary>
    /// Locked instead of deleted: a document within its retention period names the contact. It can no longer be changed, is offered nowhere
    /// and found by no search, but stays readable (history).
    /// </summary>
    Locked = 3,
}

/// <summary>A role of a contact: a contact may have both, one or none (a prospect).</summary>
public enum ContactRole
{
    /// <summary>A customer.</summary>
    Customer = 0,

    /// <summary>A supplier.</summary>
    Supplier = 1,
}

/// <summary>The kind of a further address of a contact (the main address is on the contact itself).</summary>
public enum AddressKind
{
    /// <summary>Where invoices go.</summary>
    Billing = 0,

    /// <summary>Where goods go.</summary>
    Shipping = 1,

    /// <summary>Any other address.</summary>
    Other = 2,
}

/// <summary>The kind of an entry of the history of a contact.</summary>
public enum NoteKind
{
    /// <summary>A note.</summary>
    Note = 0,

    /// <summary>A phone call.</summary>
    Call = 1,

    /// <summary>A meeting.</summary>
    Meeting = 2,

    /// <summary>An e-mail.</summary>
    Mail = 3,
}

/// <summary>What a delete of a contact did.</summary>
public enum ContactRemoval
{
    /// <summary>The contact is deleted (softly: the row stays for old documents and the audit).</summary>
    Deleted = 0,

    /// <summary>A document within its retention period names it: it is locked instead (<see cref="ContactStatus.Locked"/>).</summary>
    Locked = 1,
}
