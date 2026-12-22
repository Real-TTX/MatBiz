namespace MatBiz.Contracts.Changes;

/// <summary>One change of a record, as the change log (<c>kernel.ChangeLog</c>) keeps it.</summary>
/// <param name="Seq">The position in the change log: the cursor a reader passes on as <c>since</c>.</param>
/// <param name="RecordType">The kind of record: schema, a dot, the class name with a small first letter (<c>sample.note</c>).</param>
/// <param name="Id">The id of the record (its <c>AppId</c>).</param>
/// <param name="Revision">The revision of the record after the change.</param>
/// <param name="Kind"><c>created</c>, <c>updated</c> or <c>deleted</c>.</param>
/// <param name="ChangedAt">When it changed (UTC).</param>
public sealed record ChangeDto(long Seq, string RecordType, Guid Id, long Revision, string Kind, DateTimeOffset ChangedAt);

/// <summary>A page of the change log of one company.</summary>
/// <param name="Items">The changes, oldest first.</param>
/// <param name="Next">The cursor for the next page: the <see cref="ChangeDto.Seq"/> of the last item, or the cursor asked with when there is none.</param>
/// <param name="HasMore">Whether more changes are ready now.</param>
public sealed record ChangePage(IReadOnlyList<ChangeDto> Items, long Next, bool HasMore);
