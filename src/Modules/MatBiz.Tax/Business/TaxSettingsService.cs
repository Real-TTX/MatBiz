using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Tax.Data;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tax.Business;

/// <summary>
/// The tax rates and tax cases of the company over the profile of its country (S-01). Key, category and rules of a case are fixed; a company says whether it is offered, how its note reads
/// and which fields of the return it goes to. What an issued document says never changes by it.
/// </summary>
public sealed class TaxSettingsService
{
    private readonly TaxScope _scope;

    internal TaxSettingsService(TaxScope scope) => _scope = scope;

    // ------------------------------------------------------------------------------------------------------------- rates

    /// <summary>The rates that hold: those of the profile, cut where the company has its own (<see cref="RateDto.Id"/> only there).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<RateDto>> RatesAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        var own = await _scope.Db.Rate.AsNoTracking().ToListAsync(ct);
        var profile = (await BaseAsync(ct)).WithOwn(own.Select(CompanyTaxProfileSource.RateOf));
        return
        [
            .. profile.Rates.Select(r => (Rate: r, Own: own.FirstOrDefault(o => o.Country == r.Country && o.RateClass == r.RateClass && o.ValidFrom == r.ValidFrom)))
                .OrderByDescending(r => r.Rate.Country == profile.Country).ThenBy(r => _scope.CountryName(r.Rate.Country), StringComparer.Ordinal)
                .ThenByDescending(r => r.Rate.RateClass == TaxRateClasses.Standard).ThenBy(r => r.Rate.RateClass, StringComparer.Ordinal).ThenByDescending(r => r.Rate.ValidFrom)
                .Select(r => new RateDto
                {
                    Id = r.Own?.AppId, Country = r.Rate.Country, CountryName = _scope.CountryName(r.Rate.Country), RateClass = r.Rate.RateClass,
                    RateClassName = TaxTexts.Get(profile.ClassNameKey(r.Rate.RateClass), _scope.Language), Percent = r.Rate.Percent, ValidFrom = r.Rate.ValidFrom, ValidTo = r.Rate.ValidTo, Revision = r.Own?.Revision,
                }),
        ];
    }

    /// <summary>The classes a rate can have here, with their names.</summary>
    public async Task<IReadOnlyList<(string Key, string Name)>> RateClassesAsync(CancellationToken ct = default)
    {
        var profile = await BaseAsync(ct);
        return [.. profile.Rates.Select(r => r.RateClass).Distinct(StringComparer.Ordinal).OrderByDescending(c => c == TaxRateClasses.Standard).ThenBy(c => c, StringComparer.Ordinal)
            .Select(c => (c, TaxTexts.Get(profile.ClassNameKey(c), _scope.Language)))];
    }

    /// <summary>The countries a rate can be for: the company's own, and the member states goods of a distance sale go to.</summary>
    public async Task<IReadOnlyList<(string Code, string Name)>> RateCountriesAsync(CancellationToken ct = default)
    {
        var profile = await BaseAsync(ct);
        return [.. CountriesOf(profile).Select(c => (Code: c, Name: _scope.CountryName(c))).OrderByDescending(c => c.Code == profile.Country).ThenBy(c => c.Name, StringComparer.Ordinal)];
    }

    /// <summary>Adds a rate (<paramref name="id"/> null) or changes one of the company's own. New documents take it at once, issued ones keep theirs.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>country_unknown</c>, <c>rate_class_unknown</c>, <c>percent_invalid</c>, <c>period_invalid</c> (it ends before it starts), <c>rates_overlap</c>
    /// (another own rate of the class in the period), <c>conflict</c>.
    /// </exception>
    public async Task<RateDto> SaveRateAsync(RateInput input, Guid? id = null, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Manage);
        _scope.Demand(TaxModule.Read);
        var profile = await BaseAsync(ct);
        var country = EuCountries.Normalize(input.Country);
        if (!CountriesOf(profile).Contains(country, StringComparer.Ordinal))
        {
            throw new BizException("country_unknown", "tax.Error.CountryUnknown") { Field = nameof(RateInput.Country) };
        }

        if (!profile.KnowsClass(input.RateClass))
        {
            throw new BizException("rate_class_unknown", "tax.Error.RateClassUnknown") { Field = nameof(RateInput.RateClass) };
        }

        if (input.Percent is < 0m or > 100m || decimal.Round(input.Percent, 2) != input.Percent)
        {
            throw new BizException("percent_invalid", "tax.Error.PercentInvalid") { Field = nameof(RateInput.Percent) };
        }

        if (input.ValidFrom == default || input.ValidTo < input.ValidFrom)
        {
            throw new BizException("period_invalid", "tax.Error.PeriodInvalid") { Field = input.ValidFrom == default ? nameof(RateInput.ValidFrom) : nameof(RateInput.ValidTo) };
        }

        Guid saved;
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            // two who add a rate at once would both see no overlap
            await _scope.Db.LockAllAsync<Rate>(ct);
            var others = await _scope.Db.Rate.Where(r => r.Country == country && r.RateClass == input.RateClass).ToListAsync(ct);
            Rate row;
            if (id is { } known)
            {
                row = await _scope.Db.Rate.FirstOrDefaultAsync(r => r.AppId == known, ct) ?? throw TaxScope.NotFound();
                _scope.Db.ExpectRevision(row, revision);
            }
            else
            {
                row = new Rate { AppId = Guid.CreateVersion7() };
                _scope.Db.Add(row);
            }

            var next = new TaxRate(country, input.RateClass, input.Percent, input.ValidFrom, input.ValidTo);
            if (others.Where(o => o.AppId != row.AppId).Select(CompanyTaxProfileSource.RateOf).FirstOrDefault(next.Overlaps) is { } twice)
            {
                var from = twice.ValidFrom.ToString("d", Kernel.Home.HomeClock.CultureOf(_scope.Language));
                throw new BizException("rates_overlap", "tax.Error.RatesOverlap", from) { Field = nameof(RateInput.ValidFrom) };
            }

            (row.Country, row.RateClass, row.Percent, row.ValidFrom, row.ValidTo) = (country, input.RateClass, input.Percent, input.ValidFrom, input.ValidTo);
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            saved = row.AppId;
        }

        return (await RatesAsync(ct)).First(r => r.Id == saved);
    }

    /// <summary>Takes one of the company's own rates away: the rate of the profile holds again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteRateAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Manage);
        var row = await _scope.Db.Rate.FirstOrDefaultAsync(r => r.AppId == id, ct) ?? throw TaxScope.NotFound();
        _scope.Db.ExpectRevision(row, revision);
        _scope.Db.Remove(row);
        await _scope.Db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- cases

    /// <summary>Every tax case of the company's country, sales before purchases, with what the company changed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<TaxCaseDto>> CasesAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        var profile = await BaseAsync(ct);
        var form = await _scope.FormAsync((await _scope.TodayAsync(ct)).Year, ct);
        var rows = await _scope.Db.CaseSetting.AsNoTracking().ToDictionaryAsync(c => c.CaseKey, StringComparer.Ordinal, ct);
        return [.. profile.Cases.OrderBy(c => c.Direction).ThenBy(c => c.Sort).Select(c => CaseDto(profile, form, c, rows.GetValueOrDefault(c.Key)))];
    }

    /// <summary>
    /// Changes what a company may say about a case. A new wording of its note holds for documents from now on, issued ones keep the one they have; a case that is switched off is no longer
    /// offered, a document that has it keeps it.
    /// </summary>
    /// <param name="caseKey">The key of the case.</param>
    /// <param name="input">What to change.</param>
    /// <param name="revision">The revision one saw (<see cref="TaxCaseDto.Revision"/>), 0 for a case nobody had changed; null checks nothing.</param>
    /// <param name="ct">Cancels.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>note_unknown</c> (the case has no note), <c>too_long</c>, <c>fields_fixed</c> (the case goes to no field, or the country has no form),
    /// <c>field_unknown</c>, <c>fields_twice</c> (a rate twice), <c>fields_missing</c> (a rate the standard fields name is not there), <c>conflict</c>.
    /// </exception>
    public async Task<TaxCaseDto> SaveCaseAsync(string caseKey, CaseSettingInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Manage);
        _scope.Demand(TaxModule.Read);
        var profile = await BaseAsync(ct);
        var taxCase = profile.Case(caseKey) ?? throw TaxScope.NotFound();
        var form = await _scope.FormAsync((await _scope.TodayAsync(ct)).Year, ct);
        var de = NoteOf(taxCase, input.NoteDe, "de", nameof(CaseSettingInput.NoteDe));
        var en = NoteOf(taxCase, input.NoteEn, "en", nameof(CaseSettingInput.NoteEn));
        var reporting = ReportingOf(taxCase, form, input.Fields);

        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.Db.LockAllAsync<CaseSetting>(ct);
            var row = await _scope.Db.CaseSetting.FirstOrDefaultAsync(c => c.CaseKey == caseKey, ct);
            if (row is null)
            {
                row = new CaseSetting { CaseKey = caseKey };
                _scope.Db.Add(row);
            }
            else
            {
                _scope.Db.ExpectRevision(row, revision);
            }

            row.Active = input.Active;
            (row.NoteDe, row.NoteEn) = (de, en);
            row.NoteKey = await NoteKeyAsync(taxCase, de, en, ct);
            row.Reporting = reporting;
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return CaseDto(profile, form, taxCase, row);
        }
    }

    /// <summary>The fields of the form of this year a case can go to; none where the country has no form.</summary>
    public async Task<IReadOnlyList<(string Key, string Label, VatFieldSide Side, VatFieldContent Content)>> FormFieldsAsync(CancellationToken ct = default) =>
        await _scope.FormAsync((await _scope.TodayAsync(ct)).Year, ct) is not { } form
            ? []
            : [.. form.Groups.SelectMany(g => g.Fields.Select(f => (f.Key, f.Number + " \u00b7 " + TaxTexts.Get(f.LabelKey, _scope.Language), g.Side, f.Content)))];

    /// <summary>What an edition says about cases nobody touched yet: only those without a row are switched, the others stay (<see cref="TaxEditionStep"/>).</summary>
    internal async Task<HashSet<string>> ChosenCasesAsync(CancellationToken ct) =>
        [.. await _scope.Db.CaseSetting.AsNoTracking().Select(c => c.CaseKey).ToListAsync(ct)];

    /// <summary>Switches cases nobody touched yet.</summary>
    internal async Task SwitchAsync(IEnumerable<KeyValuePair<string, bool>> cases, CancellationToken ct)
    {
        foreach (var (key, active) in cases)
        {
            _scope.Db.Add(new CaseSetting { CaseKey = key, Active = active });
        }

        await _scope.Db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The profile of the country as MatBiz ships it, with nothing of the company in it.</summary>
    internal async Task<TaxProfile> BaseAsync(CancellationToken ct) => TaxProfiles.Find((await _scope.CompanyAsync(ct)).Country) ?? TaxProfiles.Germany;

    private static IEnumerable<string> CountriesOf(TaxProfile profile) =>
        profile.InEu ? EuCountries.All.Append(profile.Country).Distinct(StringComparer.Ordinal) : profile.Rates.Select(r => r.Country).Append(profile.Country).Distinct(StringComparer.Ordinal);

    private TaxCaseDto CaseDto(TaxProfile profile, VatReturnForm? form, TaxCase taxCase, CaseSetting? row)
    {
        var own = form is null ? null : CompanyTaxProfileSource.RulesOf(row);
        string? Standard(string language) => taxCase.NoteKey is { } key ? TaxTexts.Get(key, language) : null;
        return new TaxCaseDto
        {
            Key = taxCase.Key,
            Name = _scope.CaseName(profile, taxCase.Key),
            Direction = taxCase.Direction,
            Category = taxCase.Category,
            SelfAssessed = taxCase.SelfAssessed,
            Active = row?.Active ?? true,
            HasNote = taxCase.NoteKey is not null,
            NoteDe = row?.NoteDe ?? Standard("de"),
            NoteEn = row?.NoteEn ?? Standard("en"),
            OwnNote = row?.NoteKey is not null,
            Fields = form is null ? [] : [.. (own ?? taxCase.Reporting).Select(r => new TaxCaseFieldsDto(r.Percent, r.BaseField, r.TaxField, r.InputTaxField))],
            OwnFields = own is not null,
            CanChangeFields = form is not null && taxCase.Reporting.Count > 0,
            Revision = row?.Revision,
        };
    }

    /// <summary>The company's own words; null for the standard ones.</summary>
    private static string? NoteOf(TaxCase taxCase, string? note, string language, string field)
    {
        var text = note?.ReplaceLineEndings("\n").Trim();
        if (string.IsNullOrEmpty(text) || (taxCase.NoteKey is { } key && text == TaxTexts.Get(key, language)))
        {
            return null;
        }

        if (taxCase.NoteKey is null)
        {
            throw new BizException("note_unknown", "tax.Error.NoNote") { Field = field };
        }

        return text.Length <= CaseNote.TextLength ? text : throw new BizException("too_long", "tax.Error.TooLong", CaseNote.TextLength) { Field = field };
    }

    /// <summary>The key of the wording: one the company had before keeps its key, a new one gets the next.</summary>
    private async Task<string?> NoteKeyAsync(TaxCase taxCase, string? de, string? en, CancellationToken ct)
    {
        if (de is null && en is null)
        {
            return null;
        }

        var standard = taxCase.NoteKey!;
        var start = TaxProfile.OwnNoteKey(standard, 0)[..^1];
        var known = await _scope.Db.CaseNote.AsNoTracking().Where(n => n.NoteKey.StartsWith(start)).ToListAsync(ct);
        if (known.Find(n => n.De == de && n.En == en) is { } same)
        {
            return same.NoteKey;
        }

        var note = new CaseNote { NoteKey = TaxProfile.OwnNoteKey(standard, known.Count + 1), De = de, En = en };
        _scope.Db.Add(note);
        return note.NoteKey;
    }

    /// <summary>
    /// The company's own fields as they are stored; null for those of the profile. A purchase whose tax the company owes itself needs a field for that, and may have none for the input tax: a company
    /// that must not take it off reports only what it owes.
    /// </summary>
    private static string? ReportingOf(TaxCase taxCase, VatReturnForm? form, IReadOnlyList<TaxCaseFieldsDto>? fields)
    {
        if (fields is null or { Count: 0 })
        {
            return null;
        }

        BizException Unknown() => new("field_unknown", "tax.Error.FieldUnknown") { Field = nameof(CaseSettingInput.Fields) };
        if (fields.Any(f => f is null))
        {
            throw Unknown();
        }

        static string? Clean(string? field) => string.IsNullOrWhiteSpace(field) ? null : field.Trim();
        var rules = fields.Select(f => new TaxReportRule(f.Percent, Clean(f.Base), Clean(f.Tax), Clean(f.InputTax))).ToList();
        if (rules.OrderBy(r => r.Percent).SequenceEqual(taxCase.Reporting.OrderBy(r => r.Percent)))
        {
            return null;
        }

        if (form is null || taxCase.Reporting.Count == 0)
        {
            throw new BizException("fields_fixed", "tax.Error.FieldsFixed") { Field = nameof(CaseSettingInput.Fields) };
        }

        if (rules.GroupBy(r => r.Percent).Any(g => g.Count() > 1))
        {
            throw new BizException("fields_twice", "tax.Error.FieldsTwice") { Field = nameof(CaseSettingInput.Fields) };
        }

        if (taxCase.Reporting.Any(standard => rules.TrueForAll(r => r.Percent != standard.Percent)))
        {
            // without a rule the documents of that rate would have no field any more
            throw new BizException("fields_missing", "tax.Error.FieldsMissing") { Field = nameof(CaseSettingInput.Fields) };
        }

        // a field takes only what it has room for: a base where the form asks for one, a tax where it asks for one, input tax among the input taxes
        var output = form.Groups.Where(g => g.Side == VatFieldSide.Output).SelectMany(g => g.Fields).ToDictionary(f => f.Key, StringComparer.Ordinal);
        var input = form.Groups.Where(g => g.Side == VatFieldSide.Input).SelectMany(g => g.Fields).ToDictionary(f => f.Key, StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            var owes = taxCase.Direction == TaxDirection.Output || taxCase.SelfAssessed;
            var problem = (rule.BaseField is null && rule.TaxField is null && (owes || rule.InputTaxField is null))
                || (rule.BaseField is { } b && (!owes || !output.TryGetValue(b, out var baseField) || baseField.Content == VatFieldContent.Tax))
                || (rule.TaxField is { } t && (!owes || !output.TryGetValue(t, out var taxField) || taxField.Content == VatFieldContent.Base))
                || (rule.InputTaxField is { } i && (taxCase.Direction == TaxDirection.Output || !input.ContainsKey(i)));
            if (problem)
            {
                throw Unknown();
            }
        }

        return JsonSerializer.Serialize(rules, BizJson.Options);
    }
}

/// <summary>The data of the company over the profile of its country (V-04's seam): its rates, what it changed at the cases, every wording it ever gave a note, and whether it uses the one-stop shop.</summary>
internal sealed class CompanyTaxProfileSource(TaxDbContext db, Kernel.Settings.IModuleSettings<TaxModule> settings) : ITaxProfileSource
{
    public async Task<TaxProfileData> DataAsync(TaxProfile profile, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var rates = await db.Rate.AsNoTracking().ToListAsync(ct);
        var rows = await db.CaseSetting.AsNoTracking().ToListAsync(ct);
        var notes = await db.CaseNote.AsNoTracking().ToListAsync(ct);
        var hasForm = VatReturnForm.Find(profile.Country, int.MaxValue) is not null;
        var cases = new List<TaxCase>();
        foreach (var row in rows)
        {
            // a case of a country the company was in before: nothing to change
            if (profile.Case(row.CaseKey) is { } known)
            {
                cases.Add(known with { Active = row.Active, NoteKey = row.NoteKey ?? known.NoteKey, Reporting = hasForm ? RulesOf(row) ?? known.Reporting : known.Reporting });
            }
        }

        return new TaxProfileData([.. rates.Select(RateOf)], cases, settings.GetBool(TaxModule.OssEnabled)) { Notes = notes.ToDictionary(n => n.NoteKey, n => new TaxNote(n.De, n.En), StringComparer.Ordinal) };
    }

    /// <summary>A stored rate as the profile takes it.</summary>
    internal static TaxRate RateOf(Rate row) => new(row.Country, row.RateClass, row.Percent, row.ValidFrom, row.ValidTo);

    /// <summary>The company's own fields of a case; null without any, an empty list is none: a case without a field would be missing in the return without a word.</summary>
    internal static IReadOnlyList<TaxReportRule>? RulesOf(CaseSetting? row) =>
        row?.Reporting is { } json && JsonSerializer.Deserialize<List<TaxReportRule>>(json, BizJson.Options) is { Count: > 0 } rules ? rules : null;
}
