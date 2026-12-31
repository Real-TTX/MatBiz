using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Pages.Shared;

/// <summary>
/// The choice of the industry when a company is created (K-22, partial <c>_EditionChoice</c>): the setup (<c>/Account/Setup</c>) and the page of a
/// new company (<c>/Settings/Companies/Edit</c>) draw it as a group of radio cards; under it one sentence says what the chosen one switches on.
/// </summary>
/// <param name="Choices">The industries and last "own choice" (<c>CompanyCreationService.ChoicesAsync</c>).</param>
/// <param name="Selected">The chosen id; null or empty for "own choice".</param>
/// <param name="Name">The name of the form field.</param>
public sealed record EditionChoiceView(IReadOnlyList<EditionChoiceDto> Choices, string? Selected, string Name = "Edition")
{
    /// <summary>The industries whose till is only for practice (<see cref="TillPractice"/>): their sentence says so.</summary>
    public IReadOnlySet<string> Practice { get; init; } = new HashSet<string>();

    /// <summary>Whether <paramref name="choice"/> is the chosen one (an id the list does not have falls back to "own choice").</summary>
    public bool IsSelected(EditionChoiceDto choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var selected = Selected ?? string.Empty;
        return Choices.Any(c => c.Id == selected) ? choice.Id == selected : choice.IsOwnChoice;
    }

    /// <summary>The id of the radio of <paramref name="choice"/>.</summary>
    public static string InputId(EditionChoiceDto choice) => "edition-" + (choice is { IsOwnChoice: true } ? "own" : choice.Id);

    /// <summary>"12 Module" on the card.</summary>
    public static string CountText(EditionChoiceDto choice) =>
        choice.ModuleCount == 1 ? Text.T("editions.Choice.CountOne") : Text.T("editions.Choice.Count", choice.ModuleCount);

    /// <summary>The sentence under the choice: what <paramref name="choice"/> switches on.</summary>
    public static string Sentence(EditionChoiceDto choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice.ModuleCount switch
        {
            0 => Text.T("editions.Choice.PreviewNone", choice.Name),
            1 => Text.T("editions.Choice.PreviewOne", choice.Name, choice.Modules[0]),
            _ => Text.T("editions.Choice.Preview", choice.Name, choice.ModuleCount, string.Join(", ", choice.Modules)),
        };
    }
}
