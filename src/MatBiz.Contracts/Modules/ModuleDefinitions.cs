namespace MatBiz.Contracts.Modules;

/// <summary>The smallest default role that has a right (K-04 gives every default role the rights up to its level).</summary>
public enum RightLevel
{
    /// <summary>Reading: every default role.</summary>
    Viewer = 0,

    /// <summary>Working with the data: staff and managers.</summary>
    Staff = 1,

    /// <summary>Managing: only managers.</summary>
    Manager = 2,
}

/// <summary>
/// A right a module declares (<c>contacts.contact.write</c>): lower case, at most 64 characters, letters, digits, <c>_</c> and dots, no dash
/// (the platform contract turns every dot into a dash, C-01), with the prefix of its module.
/// </summary>
/// <param name="Key">The key.</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="Level">The smallest default role that has it.</param>
/// <param name="HintKey">The text key of a hint; null for none.</param>
/// <param name="ModuleId">The module that declared it.</param>
public sealed record RightDefinition(string Key, string LabelKey, RightLevel Level, string? HintKey, string ModuleId)
{
    /// <summary>
    /// Another module without which the right is good for nothing (E-05: billing hours without invoices): nobody has it and no role shows it while that module is off.
    /// Null for none.
    /// </summary>
    public string? WithModule { get; init; }

    /// <summary>
    /// Other rights whoever has this one has too, because it is good for nothing without them (E-05: changing projects without seeing them). A role shows only what somebody
    /// chose; people and keys get the rest with it (<c>RoleRules.WithIncluded</c>).
    /// </summary>
    public IReadOnlyList<string> Includes { get; init; } = [];
}

/// <summary>An entry of the main menu (drawn by K-11). It points into the area of its module (<c>/&lt;id&gt;/…</c>).</summary>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="Href">The page, below <c>/&lt;id&gt;</c>.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Right">The right without which it is hidden; null for every member.</param>
/// <param name="Order">The place among the entries of its area.</param>
/// <param name="Children">Entries below it.</param>
public sealed record MenuEntry(string TitleKey, string Href, string Icon, string? Right = null, int Order = 0, IReadOnlyList<MenuEntry>? Children = null)
{
    /// <summary>A feature of the module without which the entry (with everything below it) is hidden; null for none (C-06).</summary>
    public string? Feature { get; init; }

    /// <summary>Another module whose entries this one stands in front of, in the area of that module, while that one is on (suppliers: purchasing); null for none.</summary>
    public string? BesideModule { get; init; }

    /// <summary>The entry and every entry below it.</summary>
    public IEnumerable<MenuEntry> Flatten() => (Children ?? []).SelectMany(c => c.Flatten()).Prepend(this);
}

/// <summary>An entry of the menu "New" (drawn by K-11): a page of the module that creates a record.</summary>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="Href">The page, below <c>/&lt;id&gt;</c>.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Right">The right without which it is hidden; null for every member.</param>
/// <param name="Order">The place among the entries.</param>
/// <param name="ModuleId">The module that declared it.</param>
public sealed record CreateEntry(string TitleKey, string Href, string Icon, string? Right, int Order, string ModuleId);

/// <summary>
/// A name the client sees in <c>GET me</c> (<c>features</c>, K-16) while the module is on, with the prefix of its module. With a
/// <paramref name="Condition"/> (an <c>IFeatureCondition</c> of the kernel) it is there only when the condition says so.
/// </summary>
/// <param name="Name">The name (<c>assistant.chat</c>).</param>
/// <param name="ModuleId">The module that declared it.</param>
/// <param name="Condition">The type of the condition; null for none.</param>
public sealed record FeatureDefinition(string Name, string ModuleId, Type? Condition = null);
