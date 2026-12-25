using System.Text.Json;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The section <c>tax</c> of an industry: <c>{ "period": "Quarter", "cases": { "margin": true, "oss": false } }</c>. Applying sets only what the company has not chosen itself (<c>Skip</c> otherwise);
/// a case the country does not have, or a value nobody knows, is <c>Unavailable</c>.
/// </summary>
internal sealed class TaxEditionStep(TaxScope scope, TaxSettingsService settings) : IEditionStep
{
    private const string Period = "period";
    private const string Cases = "cases";

    public string Section => EditionRules.Tax;

    public Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) => PlanAsync(section, ct);

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var plan = (await PlanAsync(section, ct)).Where(c => c.Kind == EditionChangeKind.Set).ToList();
        if (plan.Find(c => c.Key == Period) is { Value: { } period })
        {
            await scope.Services.GetRequiredService<SettingsService>()
                .SaveAsync(ModuleIds.Tax, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [TaxModule.VatPeriod] = period }), ct);
        }

        var cases = plan.Where(c => c.Key.StartsWith(Cases + ".", StringComparison.Ordinal)).ToDictionary(c => c.Key[(Cases.Length + 1)..], c => c.Value == bool.TrueString, StringComparer.Ordinal);
        if (cases.Count > 0)
        {
            await settings.SwitchAsync(cases, ct);
        }
    }

    private async Task<IReadOnlyList<EditionChangeDto>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        scope.RequireCompany();
        var plan = new List<EditionChangeDto>();
        if (section.ValueKind != JsonValueKind.Object)
        {
            return plan;
        }

        var profile = await settings.BaseAsync(ct);
        var chosen = await settings.ChosenCasesAsync(ct);
        foreach (var property in section.EnumerateObject())
        {
            if (property.Name == Period)
            {
                var known = property.Value.ValueKind == JsonValueKind.String && Enum.GetNames<TaxPeriodKind>().Contains(property.Value.GetString(), StringComparer.Ordinal);
                var kind = !known ? EditionChangeKind.Unavailable : scope.OwnSetting(TaxModule.VatPeriod) is null ? EditionChangeKind.Set : EditionChangeKind.Skip;
                plan.Add(new EditionChangeDto(Section, kind, Period, scope.T("tax.Setting.Period"), property.Value.ToString()));
            }
            else if (property.Name == Cases && property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in property.Value.EnumerateObject())
                {
                    var known = profile.Case(entry.Name) is not null;
                    var kind = !known || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ? EditionChangeKind.Unavailable
                        : chosen.Add(entry.Name) ? EditionChangeKind.Set : EditionChangeKind.Skip;
                    plan.Add(new EditionChangeDto(Section, kind, Cases + "." + entry.Name, known ? scope.CaseName(profile, entry.Name) : null, entry.Value.ToString()));
                }
            }
            else
            {
                plan.Add(new EditionChangeDto(Section, EditionChangeKind.Unavailable, property.Name, null, property.Value.ToString()));
            }
        }

        return plan;
    }
}
