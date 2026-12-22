namespace MatBiz.Contracts.Fields;

/// <summary>
/// A value of a value list (K-10): the key is stored in the records, the label is shown. A value is never deleted: one that is switched off is
/// no longer offered, but still shown where it is used.
/// </summary>
/// <param name="Key">The key (<c>logistik</c>): made from the label when the value was added, then fixed.</param>
/// <param name="Label">The label in the company's words.</param>
/// <param name="Active">Whether it is offered.</param>
/// <param name="Color">A colour (<c>#rrggbb</c>) for a dot next to the label; null for none.</param>
/// <param name="SortOrder">The place in the list: lower first.</param>
public sealed record LookupValueDto(string Key, string Label, bool Active, string? Color, int SortOrder);

/// <summary>
/// A value list of the company: one a module brings (<c>contacts.industry</c>) or one of the company's own (<c>custom.condition</c>), with its
/// values in their order (the inactive ones included).
/// </summary>
/// <param name="Key">The key of the list.</param>
/// <param name="Label">Its name: the module's text in the language of the one who reads, or the name the company gave its own list.</param>
/// <param name="ModuleId">The module that brings it; null for an own list.</param>
/// <param name="IsOwn">An own list of the company (<c>custom.*</c>): it can be renamed.</param>
/// <param name="Values">The values, in their order.</param>
public sealed record LookupListDto(string Key, string Label, string? ModuleId, bool IsOwn, IReadOnlyList<LookupValueDto> Values);

/// <summary>A new own list of the company, or a new name for one.</summary>
/// <param name="Key">The list to rename (<c>custom.…</c>); null for a new one, whose key comes from the label.</param>
/// <param name="Label">The name.</param>
public sealed record LookupListInput(string? Key, string Label);

/// <summary>A new value of a list, or a change of one.</summary>
/// <param name="Key">The value to change; null for a new one, whose key comes from the label and never changes.</param>
/// <param name="Label">The label.</param>
/// <param name="Active">Whether it is offered.</param>
/// <param name="Color">A colour (<c>#rgb</c> or <c>#rrggbb</c>); null for none.</param>
/// <param name="SortOrder">The place in the list; null keeps it (a new value goes to the end).</param>
public sealed record LookupValueInput(string? Key, string Label, bool Active = true, string? Color = null, int? SortOrder = null);
