namespace MatBiz.Kernel.Numbers;

/// <summary>
/// A number range a module declares (<c>NumberRange(…)</c> in its manifest). Laid out by K-05; handing out numbers comes with K-08.
/// </summary>
/// <param name="Key">The key, with the prefix of the module (<c>invoicing.invoice</c>).</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="DefaultPattern">The pattern a company starts with (<c>RE-{yyyy}-{n:5}</c>).</param>
/// <param name="ModuleId">The module that declared it.</param>
public sealed record NumberRangeDefinition(string Key, string LabelKey, string DefaultPattern, string ModuleId);
