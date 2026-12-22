namespace MatBiz.Kernel.Numbers;

/// <summary>
/// A number range a module declares (<c>NumberRange(…)</c> in its manifest; the kernel's own with <c>services.AddNumberRange(…)</c>). Laid out by
/// K-05; <see cref="INumbers"/> (K-08) hands out its numbers, <see cref="NumberRangeService"/> keeps the pattern of each company.
/// </summary>
/// <param name="Key">The key, with the prefix of the module (<c>invoicing.invoice</c>).</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="DefaultPattern">The pattern a company starts with (<c>RE-{YYYY}-{NNNN}</c>, see <c>NumberPattern</c> of MatBill.Domain).</param>
/// <param name="ModuleId">The module that declared it.</param>
public sealed record NumberRangeDefinition(string Key, string LabelKey, string DefaultPattern, string ModuleId);
