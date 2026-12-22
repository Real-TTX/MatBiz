namespace MatBiz.Contracts.Editions;

/// <summary>An industry to choose when a company is created (K-22): the setup and the page of a new company show it as a card.</summary>
/// <param name="Id">The id of the industry; empty for "own choice" (every core module).</param>
/// <param name="Name">The name in the language of the reader.</param>
/// <param name="Text">The short text in the language of the reader.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="ModuleCount">How many modules a new company gets with it (with what they require).</param>
/// <param name="Modules">The names of those modules, in the order of the register.</param>
public sealed record EditionChoiceDto(string Id, string Name, string Text, string Icon, int ModuleCount, IReadOnlyList<string> Modules)
{
    /// <summary>Whether it is "own choice".</summary>
    public bool IsOwnChoice => Id.Length == 0;
}

/// <summary>What creating a company with its industry did (K-22).</summary>
/// <param name="CompanyId">The new company (its id outside the database).</param>
/// <param name="Edition">What applying the industry (or "own choice") did; its problems name what could not be switched on. The company stays.</param>
public sealed record CompanyCreatedDto(Guid CompanyId, EditionResultDto Edition);
