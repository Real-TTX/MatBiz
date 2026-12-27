namespace MatBiz.Kernel.Records;

/// <summary>
/// A kind of record of a module and its page (<c>RecordType(…)</c> in its manifest): other modules link to a record by its type and id without
/// knowing the module. Laid out by K-05; its behaviour is K-13's: <see cref="IRecordLinks"/> makes the address, the module's
/// <see cref="IRecordSource"/> (<c>RecordSource&lt;T&gt;()</c>) answers the record in short and the search.
/// </summary>
/// <param name="Type">The type, with the prefix of the module (<c>contacts.contact</c>).</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="HrefTemplate">The page, below <c>/&lt;id&gt;</c>, with <c>{id}</c> where the id of the record goes.</param>
/// <param name="Right">The right to read it; null for every member.</param>
/// <param name="ModuleId">The module that declared it.</param>
/// <param name="DecideRight">
/// A right that shows a point of "Zu erledigen" about it without <paramref name="Right"/>: its holder decides about the record on a page that shows no
/// more than that needs (<c>staff.approve</c> of an absence). Null: only who may read the record sees points about it.
/// </param>
/// <param name="IsPersonal">
/// Whether it is about a person of the company (an absence, an employee): a title that names one leaves MatBiz for no other app, only the kind does (C-08).
/// </param>
public sealed record RecordTypeDefinition(string Type, string LabelKey, string Icon, string HrefTemplate, string? Right, string ModuleId, string? DecideRight = null, bool IsPersonal = false);
