using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Editions;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The section <c>templates</c> of an industry (K-06, V-07): the look of the company's documents, an object with <c>design</c>, <c>layout</c>,
/// <c>logoSize</c>, <c>accentColor</c> and <c>signature</c> (<c>{"design": "lines", "accentColor": "#8b5e3c"}</c>). Applying sets only what the
/// company has not chosen itself (<c>Skip</c> otherwise); a key or a value the paper does not know is <c>Unavailable</c>.
/// </summary>
internal sealed class StationeryEditionStep(StationeryService stationery) : IEditionStep
{
    private static readonly string[] Keys = ["design", "layout", "logoSize", "accentColor", "signature"];

    public string Section => EditionRules.Templates;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        (await PlanAsync(section, ct)).Changes;

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var plan = await PlanAsync(section, ct);
        if (plan.Changes.Any(c => c.Kind == EditionChangeKind.Set))
        {
            await stationery.SetUnchosenAsync(plan.Values, ct);
        }
    }

    private async Task<(List<EditionChangeDto> Changes, StationeryValues Values)> PlanAsync(JsonElement section, CancellationToken ct)
    {
        var changes = new List<EditionChangeDto>();
        var values = StationeryValues.None;
        if (section.ValueKind != JsonValueKind.Object)
        {
            return (changes, values);
        }

        var chosen = await stationery.ValuesAsync(ct);
        foreach (var property in section.EnumerateObject())
        {
            var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
            StationeryValues? one = null;
            if (Keys.Contains(property.Name, StringComparer.Ordinal) && !string.IsNullOrWhiteSpace(value))
            {
                try
                {
                    one = StationeryService.Check(property.Name switch
                    {
                        "design" => new StationeryInput { Design = value },
                        "layout" => new StationeryInput { Layout = value },
                        "logoSize" => new StationeryInput { LogoSize = value },
                        "accentColor" => new StationeryInput { AccentColor = value },
                        _ => new StationeryInput { Signature = value },
                    });
                }
                catch (BizException)
                {
                    one = null;
                }
            }

            if (one is null)
            {
                changes.Add(new EditionChangeDto(Section, EditionChangeKind.Unavailable, property.Name, null, value));
                continue;
            }

            var (taken, already) = property.Name switch
            {
                "design" => (values with { Design = one.Design }, chosen.Design),
                "layout" => (values with { Layout = one.Layout }, chosen.Layout),
                "logoSize" => (values with { LogoSize = one.LogoSize }, chosen.LogoSize),
                "accentColor" => (values with { AccentColor = one.AccentColor }, chosen.AccentColor),
                _ => (values with { Signature = one.Signature }, chosen.Signature),
            };
            if (already is not null)
            {
                changes.Add(new EditionChangeDto(Section, EditionChangeKind.Skip, property.Name, null, already));
                continue;
            }

            values = taken;
            changes.Add(new EditionChangeDto(Section, EditionChangeKind.Set, property.Name, null, value));
        }

        return (changes, values);
    }
}
