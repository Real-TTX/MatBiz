namespace MatBiz.Contracts.Records;

/// <summary>A pointer to one record of any module: its type (<c>sales.invoice</c>, <c>contacts.contact</c>) and its id.</summary>
/// <param name="Type">The type of the record: the id of its module, a dot and the name of the kind, lower case.</param>
/// <param name="Id">The id of the record.</param>
public sealed record RecordRef(string Type, long Id)
{
    /// <inheritdoc />
    public override string ToString() => $"{Type}:{Id}";
}
