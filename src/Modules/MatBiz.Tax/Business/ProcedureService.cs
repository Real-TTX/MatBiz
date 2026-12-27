using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Archive;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The procedure documentation (S-03): how this installation works with the papers of the company, read from the installation itself, with what the company adds. Every version that was made is kept as a PDF
/// with its number, its day and its hash. The texts are a draft no tax adviser has confirmed (package S-04).
/// </summary>
public sealed class ProcedureService
{
    /// <summary>The purpose of the file (<see cref="IFiles"/>).</summary>
    public const string Purpose = "procedure";

    /// <summary>The kind of a version in the audit log.</summary>
    public const string RecordType = "tax.procedureVersion";

    /// <summary>How many confirmed findings it names, the newest first.</summary>
    private const int MostConfirmations = 50;

    private const string Company = "company";
    private const string Backup = "backup";
    private const string Control = "control";

    /// <summary>The sections in their order.</summary>
    public static IReadOnlyList<string> Sections { get; } =
        [Company, "modules", "documents", "numbers", "flow", "einvoices", "cases", "roles", Control, "connections", Backup, "retention", "periods"];

    private readonly TaxScope _scope;
    private readonly RetentionService _retention;

    internal ProcedureService(TaxScope scope, RetentionService retention)
    {
        _scope = scope;
        _retention = retention;
    }

    /// <summary>The documentation as it would be made now.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ProcedureSectionDto>> OutlineAsync(CancellationToken ct = default)
    {
        DemandRead();
        var own = await _scope.Db.ProcedureText.AsNoTracking().ToDictionaryAsync(t => t.Section, StringComparer.Ordinal, ct);
        using (_scope.AsMatBiz())
        {
            var list = new List<ProcedureSectionDto>();
            foreach (var key in Sections)
            {
                var (paragraphs, tables, missing) = await FactsAsync(key, ct);
                var text = own.GetValueOrDefault(key);
                var said = string.IsNullOrEmpty(text?.Text) ? null : text.Text;
                list.Add(new ProcedureSectionDto
                {
                    Key = key, Title = _scope.T("tax.Procedure." + key), Paragraphs = paragraphs, Tables = [.. tables.Where(t => t.Rows.Count > 0)], OwnText = said,
                    Missing = said is null && missing ? _scope.T("tax.Procedure." + key + ".Missing") : null, Revision = text?.Revision ?? 0,
                });
            }

            return list;
        }
    }

    /// <summary>Keeps what the company adds to a section; an empty text takes it away. It goes into the next version.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (no such section), <c>too_long</c>, <c>conflict</c> (somebody changed it meanwhile).</exception>
    public async Task SaveTextAsync(string section, ProcedureTextInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Manage);
        if (!Sections.Contains(section, StringComparer.Ordinal))
        {
            throw TaxScope.NotFound();
        }

        var text = (input.Text ?? string.Empty).Trim().ReplaceLineEndings("\n");
        if (text.Length > ProcedureText.TextLength)
        {
            throw new BizException("too_long", "tax.Error.TooLong", ProcedureText.TextLength) { Field = nameof(ProcedureTextInput.Text) };
        }

        var row = await _scope.Db.ProcedureText.FirstOrDefaultAsync(t => t.Section == section, ct);
        if ((row?.Text ?? string.Empty) == text)
        {
            return;
        }

        if (row is null)
        {
            // somebody saw a text that is gone, or none where there is one by now: the index tells the second one
            if (input.Revision != 0)
            {
                throw Conflict();
            }

            _scope.Db.Add(row = new ProcedureText { AppId = Guid.CreateVersion7(), Section = section });
        }
        else
        {
            if (input.Revision == 0)
            {
                throw Conflict();
            }

            _scope.Db.ExpectRevision(row, input.Revision);
        }

        row.Text = text;
        try
        {
            await _scope.Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && row.Id == 0)
        {
            _scope.Db.ChangeTracker.Clear();
            throw Conflict();
        }
    }

    /// <summary>Makes a version of the documentation and keeps it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>date_invalid</c> (before the last version).</exception>
    public async Task<ProcedureVersionDto> GenerateAsync(ProcedureVersionInput? input = null, CancellationToken ct = default)
    {
        input ??= new ProcedureVersionInput();
        _scope.Demand(TaxModule.Manage);
        var today = await _scope.TodayAsync(ct);
        var validFrom = input.ValidFrom ?? today;
        await using var transaction = await _scope.Db.Database.BeginTransactionAsync(ct);
        await _scope.Db.LockAllAsync<ProcedureVersion>(ct);
        var last = await _scope.Db.ProcedureVersion.AsNoTracking().OrderByDescending(v => v.Number).FirstOrDefaultAsync(ct);
        if (last is not null && input.After is { } known && last.Number > known)
        {
            return Dto(last);
        }

        if (validFrom.Year < 2000 || validFrom < last?.ValidFrom || validFrom > today.AddYears(1))
        {
            throw last is null
                ? new BizException("date_invalid", "tax.Procedure.Error.Date") { Field = nameof(ProcedureVersionInput.ValidFrom) }
                : new BizException("date_invalid", "tax.Procedure.Error.DateAfter", Day(last.ValidFrom)) { Field = nameof(ProcedureVersionInput.ValidFrom) };
        }

        var number = (last?.Number ?? 0) + 1;
        var name = _scope.T("tax.Procedure.File") + "_" + number.ToString(CultureInfo.InvariantCulture) + "_" + validFrom.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".pdf";
        var pdf = await RenderAsync(number, validFrom, ct);
        using var content = new MemoryStream(pdf, writable: false);
        var file = await _scope.Services.GetRequiredService<IFiles>().SaveMadeAsync(new FileUpload(name, content.Length, content), Purpose, ct);
        var row = new ProcedureVersion
        {
            AppId = Guid.CreateVersion7(), Number = number, ValidFrom = validFrom, GeneratedAt = _scope.Now, GeneratedBy = _scope.Actor.PersonId, GeneratedByName = file.CreatedBy, FileId = file.Id,
            FileName = file.FileName, Size = file.Size, Sha256 = file.Sha256,
        };
        _scope.Db.Add(row);
        await _scope.Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Dto(row);
    }

    /// <summary>The versions, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ProcedureVersionDto>> VersionsAsync(CancellationToken ct = default)
    {
        DemandRead();
        return [.. (await _scope.Db.ProcedureVersion.AsNoTracking().OrderByDescending(v => v.Number).ToListAsync(ct)).Select(Dto)];
    }

    /// <summary>The PDF of a version as it was made; the caller disposes it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<FileContent> FileAsync(Guid versionId, CancellationToken ct = default)
    {
        DemandRead();
        var row = await _scope.Db.ProcedureVersion.AsNoTracking().FirstOrDefaultAsync(v => v.AppId == versionId, ct) ?? throw TaxScope.NotFound();
        return await _scope.Services.GetRequiredService<IFiles>().OpenAsync(row.FileId, ct) ?? throw TaxScope.NotFound();
    }

    /// <summary>Who audits reads it, and who writes it.</summary>
    private void DemandRead()
    {
        _scope.Demand(TaxModule.Read);
        if (!_scope.Actor.Has(TaxModule.Manage))
        {
            _scope.Demand(TaxModule.Audit);
        }
    }

    private static BizConflictException Conflict() => new(null);

    private string Day(DateOnly day) => day.ToString("d", HomeClock.CultureOf(_scope.Language));

    // ------------------------------------------------------------------------------------------------------------- the paper

    private async Task<byte[]> RenderAsync(int number, DateOnly validFrom, CancellationToken ct)
    {
        var sections = await OutlineAsync(ct);
        var letter = new LetterInput
        {
            Title = _scope.T("tax.Procedure.Title"),
            Number = number.ToString(CultureInfo.InvariantCulture),
            Language = _scope.Language,
            RecipientName = (await _scope.CompanyAsync(ct)).Name,
            Facts =
            [
                new LetterFact(_scope.T("tax.Procedure.Version"), number.ToString(CultureInfo.InvariantCulture)),
                new LetterFact(_scope.T("tax.Procedure.ValidFrom"), Day(validFrom)),
                new LetterFact(_scope.T("tax.Procedure.Made"), Day(await _scope.TodayAsync(ct))),
            ],
            Text = _scope.T("tax.Procedure.Intro"),
            Sections =
            [
                .. sections.Select((s, i) => new LetterSection(
                    (i + 1).ToString(CultureInfo.InvariantCulture) + ". " + s.Title,
                    s.Paragraphs.Count == 0 ? null : string.Join("\n\n", s.Paragraphs),
                    [.. s.Tables.Select(t => new LetterTable([.. t.Columns.Select((c, n) => new LetterColumn(c, t.Columns.Count > 2 && n == t.Columns.Count - 1 ? 2f : 1.4f))], t.Rows))],
                    s.OwnText ?? s.Missing)),
            ],
            Closing = _scope.T("tax.Procedure.ToCheck"),
        };
        return await _scope.Services.GetRequiredService<ILetterOutput>().RenderAsync(letter, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- what MatBiz knows itself

    private async Task<(IReadOnlyList<string> Paragraphs, IReadOnlyList<ProcedureTableDto> Tables, bool Missing)> FactsAsync(string key, CancellationToken ct) => key switch
    {
        Company => await CompanyFactsAsync(ct),
        "modules" => ([P(key)], [await ModulesAsync(ct)], false),
        "documents" => ([P(key)], [DocumentsTable()], false),
        "numbers" => ([P(key)], [await NumbersAsync(ct)], false),
        "flow" => ([.. Enumerable.Range(1, 5).Select(n => P(key + "." + n.ToString(CultureInfo.InvariantCulture)))], [], false),
        "einvoices" => ([P(key)], [], false),
        "cases" => ([P(key)], [await CasesAsync(ct)], false),
        "roles" => ([P(key)], [await RolesAsync(ct)], false),
        "connections" => ([P(key)], [await ConnectionsAsync(ct)], false),
        Backup => await BackupAsync(ct),
        "retention" => (
            [P(key)],
            [Table([_scope.T("tax.Procedure.Column.What"), _scope.T("tax.Procedure.Column.Years")], _retention.Rules().Select(r => (IReadOnlyList<string>)[r.Label, r.Years.ToString(CultureInfo.InvariantCulture)]))],
            false),
        "periods" => await PeriodsAsync(ct),
        _ => ([], [], true),
    };

    private string P(string key) => _scope.T("tax.Procedure." + key + ".Text");

    private static ProcedureTableDto Table(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string>> rows) => new(columns, [.. rows]);

    private async Task<(IReadOnlyList<string>, IReadOnlyList<ProcedureTableDto>, bool)> CompanyFactsAsync(CancellationToken ct)
    {
        var company = await _scope.CompanyAsync(ct);
        List<(string Label, string? Value)> facts =
        [
            ("tax.Procedure.Fact.Name", company.Name),
            ("tax.Procedure.Fact.Address", string.Join(", ", new[] { company.Street, (company.PostalCode + " " + company.City).Trim(), _scope.CountryName(company.Country) }.Where(v => !string.IsNullOrWhiteSpace(v)))),
            ("tax.Procedure.Fact.Manager", company.Manager),
            ("tax.Procedure.Fact.TaxNumber", company.TaxNumber),
            ("tax.Procedure.Fact.VatId", company.VatId),
            ("tax.Procedure.Fact.Currency", company.Currency),
            ("tax.Procedure.Fact.Version", _scope.Services.GetRequiredService<IInstallation>().Version ?? _scope.T("tax.Procedure.Unknown")),
        ];
        return (
            [P(Company)],
            [Table([_scope.T("tax.Procedure.Column.What"), _scope.T("tax.Procedure.Column.Value")], facts.Where(f => !string.IsNullOrWhiteSpace(f.Value)).Select(f => (IReadOnlyList<string>)[_scope.T(f.Label), f.Value!]))],
            true);
    }

    private async Task<ProcedureTableDto> ModulesAsync(CancellationToken ct)
    {
        var switches = _scope.Services.GetRequiredService<ModuleSwitchService>();
        var rows = new List<IReadOnlyList<string>>();
        foreach (var module in (await switches.ListAsync(ct)).Where(m => m.IsOn))
        {
            var since = await switches.OnSinceAsync(module.Id, ct);
            rows.Add([module.Name, since is { } day ? Day(DateOnly.FromDateTime(HomeClock.Local(DateTime.SpecifyKind(day, DateTimeKind.Utc), _scope.Actor.TimeZone))) : "\u2013", module.Description]);
        }

        return Table([_scope.T("tax.Procedure.Column.Module"), _scope.T("tax.Procedure.Column.Since"), _scope.T("tax.Procedure.Column.Task")], rows);
    }

    private ProcedureTableDto DocumentsTable()
    {
        var company = _scope.RequireCompany();
        var rights = _scope.Services.GetRequiredService<IModules>().RightsOf(company).ToDictionary(r => r.Key, r => r.LabelKey, StringComparer.Ordinal);
        return Table(
            [_scope.T("tax.Procedure.Column.Type"), _scope.T("tax.Procedure.Column.Right"), _scope.T("tax.Procedure.Column.States")],
            _scope.Services.GetRequiredService<IDocumentTypes>().On(company).Select(t => t.Definition).Select(t => (IReadOnlyList<string>)
            [
                _scope.T(t.NameKey), rights.TryGetValue(t.IssuePermission, out var label) ? _scope.T(label) : t.IssuePermission, string.Join(", ", t.States.Select(s => _scope.T(s.LabelKey)).Distinct()),
            ]));
    }

    private async Task<ProcedureTableDto> NumbersAsync(CancellationToken ct) => Table(
        [_scope.T("tax.Procedure.Column.Range"), _scope.T("tax.Procedure.Column.Pattern"), _scope.T("tax.Procedure.Column.Next")],
        (await _scope.Services.GetRequiredService<NumberRangeService>().ListAsync(ct)).Select(r => (IReadOnlyList<string>)[r.Label, r.Pattern, r.Next]));

    private async Task<ProcedureTableDto> CasesAsync(CancellationToken ct)
    {
        var profile = await _scope.ProfileAsync(ct);
        return Table(
            [_scope.T("tax.Procedure.Column.Case"), _scope.T("tax.Procedure.Column.Rate")],
            (await _scope.Services.GetRequiredService<IDocumentArchive>().CasesAsync(ct)).GroupBy(c => c.TaxCase, StringComparer.Ordinal).Select(g => (IReadOnlyList<string>)
                [_scope.CaseName(profile, g.Key), string.Join(", ", g.Select(c => c.Percent.ToString("0.##", HomeClock.CultureOf(_scope.Language)) + "\u00a0%"))]));
    }

    private async Task<ProcedureTableDto> RolesAsync(CancellationToken ct)
    {
        var rights = _scope.Services.GetRequiredService<IModules>().RightsOf(_scope.RequireCompany()).ToDictionary(r => r.Key, r => r.LabelKey, StringComparer.Ordinal);
        return Table(
            [_scope.T("tax.Procedure.Column.Role"), _scope.T("tax.Procedure.Column.Accounts"), _scope.T("tax.Procedure.Column.Rights")],
            (await _scope.Services.GetRequiredService<RoleService>().ListAsync(ct)).Select(r => (IReadOnlyList<string>)
                [r.Name, r.MemberCount.ToString(CultureInfo.InvariantCulture), string.Join(", ", r.Rights.Where(rights.ContainsKey).Select(k => _scope.T(rights[k])))]));
    }

    /// <summary>The connections with their state in words; no address, no account.</summary>
    private async Task<ProcedureTableDto> ConnectionsAsync(CancellationToken ct) => Table(
        [_scope.T("tax.Procedure.Column.Connection"), _scope.T("tax.Procedure.Column.State")],
        (await _scope.Services.GetRequiredService<ConnectionsService>().ListAsync(ct)).Cards.Select(c => (IReadOnlyList<string>)[_scope.T(c.TitleKey), c.StateText]));

    private async Task<(IReadOnlyList<string>, IReadOnlyList<ProcedureTableDto>, bool)> BackupAsync(CancellationToken ct)
    {
        if (await _scope.Services.GetRequiredService<IInstallation>().BackupsAsync(ct) is not { } plans)
        {
            return ([_scope.T("tax.Procedure.backup.Unknown")], [], true);
        }

        if (!plans.Any(p => p.IsEnabled))
        {
            return ([_scope.T("tax.Procedure.backup.None")], [], true);
        }

        return (
            [P(Backup)],
            [
                Table(
                    [_scope.T("tax.Procedure.Column.Plan"), _scope.T("tax.Procedure.Column.Target"), _scope.T("tax.Procedure.Column.Content")],
                    plans.Where(p => p.IsEnabled).Select(p => (IReadOnlyList<string>)
                        [p.Name, p.TargetName, _scope.T(p.WithFiles ? "tax.Procedure.backup.Files" : "tax.Procedure.backup.Database") + (p.Encrypted ? ", " + _scope.T("tax.Procedure.backup.Encrypted") : string.Empty)])),
            ],
            false);
    }

    /// <summary>The last closed month, and what somebody confirmed instead of healing it: an auditor reads the reason here.</summary>
    private async Task<(IReadOnlyList<string>, IReadOnlyList<ProcedureTableDto>, bool)> PeriodsAsync(CancellationToken ct)
    {
        var last = await _scope.Db.PeriodLock.AsNoTracking().OrderByDescending(l => l.Year).ThenByDescending(l => l.Month).FirstOrDefaultAsync(ct);
        List<string> paragraphs =
        [
            last is null
                ? _scope.T("tax.Procedure.periods.None")
                : _scope.T("tax.Procedure.periods.Text", new DateOnly(last.Year, last.Month, 1).ToString("MMMM yyyy", HomeClock.CultureOf(_scope.Language)), last.Digest),
        ];
        var count = await _scope.Db.IntegrityConfirmation.CountAsync(ct);
        if (count == 0)
        {
            return (paragraphs, [], false);
        }

        var confirmed = await _scope.Db.IntegrityConfirmation.AsNoTracking().OrderByDescending(c => c.Id).Take(MostConfirmations).ToListAsync(ct);
        paragraphs.Add(count > confirmed.Count ? _scope.T("tax.Procedure.periods.ConfirmedMore", confirmed.Count, count) : _scope.T("tax.Procedure.periods.Confirmed"));
        return (
            paragraphs,
            [
                Table(
                    [_scope.T("tax.Procedure.Column.Finding"), _scope.T("tax.Procedure.Column.Confirmed"), _scope.T("tax.Integrity.Confirm.Reason")],
                    confirmed.Select(c => (IReadOnlyList<string>)
                    [
                        IntegrityService.What(_scope, c),
                        Day(DateOnly.FromDateTime(HomeClock.Local(DateTime.SpecifyKind(c.ConfirmedAt, DateTimeKind.Utc), _scope.Actor.TimeZone))) + ", " + (c.ConfirmedByName ?? "MatBiz"),
                        c.Reason,
                    ])),
            ],
            false);
    }

    internal static ProcedureVersionDto Dto(ProcedureVersion row) => new()
    {
        Id = row.AppId, Number = row.Number, ValidFrom = row.ValidFrom, GeneratedAt = DateTime.SpecifyKind(row.GeneratedAt, DateTimeKind.Utc), GeneratedBy = row.GeneratedByName, FileName = row.FileName,
        Size = row.Size, Sha256 = row.Sha256,
    };
}
