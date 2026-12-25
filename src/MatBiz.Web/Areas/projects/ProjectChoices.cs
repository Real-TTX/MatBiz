using MatBiz.Projects.Business;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Projects;

/// <summary>The projects a form offers for hours.</summary>
public static class ProjectChoices
{
    /// <summary>The projects that take hours, the last used first, with <paramref name="chosen"/> even when it takes none any more.</summary>
    public static async Task<IReadOnlyList<Choice>> OfAsync(TimeService times, Guid? chosen, CancellationToken ct, string? chosenName = null)
    {
        ArgumentNullException.ThrowIfNull(times);
        var choices = (await times.ChoicesAsync(ct)).Select(p => new Choice(p.Id.ToString("D"), p.Name, string.Join(" \u00b7 ", new[] { p.Number, p.ContactName }.Where(t => !string.IsNullOrEmpty(t))))).ToList();
        if (chosenName is not null && chosen?.ToString("D") is { } id && choices.All(c => c.Value != id))
        {
            choices.Insert(0, new Choice(id, chosenName));
        }

        return choices;
    }
}
