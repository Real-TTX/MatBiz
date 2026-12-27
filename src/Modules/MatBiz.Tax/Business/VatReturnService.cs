using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The VAT return of a period (S-01): worked out from the documents when somebody looks (<see cref="ComputeAsync"/>), checked, and kept for good (<see cref="FinalizeAsync"/>). It is sent by hand:
/// <see cref="MarkSubmittedAsync"/> only notes that; X-03 will send it with the same calls.
/// </summary>
public sealed class VatReturnService
{
    /// <summary>The most things a point of the check names.</summary>
    private const int MostItems = 20;

    private readonly TaxScope _scope;
    private readonly TaxReader _reader;
    private readonly DueReturns _due;

    internal VatReturnService(TaxScope scope, TaxReader reader, DueReturns due)
    {
        _scope = scope;
        _reader = reader;
        _due = due;
    }

    /// <summary>Whether the company's returns are monthly or quarterly.</summary>
    public TaxPeriodKind PeriodKind => _scope.PeriodKind;

    /// <summary>The last period that is over, of the length the company chose.</summary>
    public Task<TaxPeriod> LastPeriodAsync(CancellationToken ct = default) => _due.LastAsync(ct);

    /// <summary>The oldest period a return is to do for; the last one that is over when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<TaxPeriod> DuePeriodAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        return (await _due.ListAsync(ct)) is [var oldest, ..] ? oldest : await _due.LastAsync(ct);
    }

    /// <summary>The returns kept for <paramref name="year"/>, the newest period first, a correction before what it corrects.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<VatReturnListDto>> ListAsync(int year, CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        var rows = await _scope.Db.Return.AsNoTracking().Where(r => r.Year == year).ToListAsync(ct);
        return [.. rows.OrderByDescending(r => TaxPeriod.FromKey(r.Year, r.Period).Last).ThenBy(r => r.Period, StringComparer.Ordinal).ThenByDescending(r => r.Sequence).Select(ListDto)];
    }

    /// <summary>
    /// The return of <paramref name="period"/>: a draft with the figures of now, or the last one that was kept with its own figures and what changed since. In a country without a form the
    /// figures stand per tax case and rate.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<VatReturnDto> ComputeAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Read);
        var data = await _reader.ReadAsync(period.First, period.Last, ct: ct);
        var kept = await LatestAsync(period, ct);
        return await DtoAsync(period, await WorkOutAsync(period, data, kept, ct), data, kept, ct);
    }

    /// <summary>
    /// The documents <paramref name="field"/> of the return is made of, a page of them, the oldest first; over all pages they add up to its figure. Of a return that was kept these are the ones
    /// it was kept with; <paramref name="current"/> asks for those of now. The margins of used goods stand one by one only for who may see them (<see cref="UsedRights.Margin"/>): price and margin
    /// of a sale tell what the piece had cost. For everybody else they are one row per rate.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (the form has no such field).</exception>
    public async Task<VatDocumentsDto> DocumentsAsync(TaxPeriod period, string field, PageQuery? page = null, bool current = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Read);
        var query = (page ?? new PageQuery()).Normalized();
        var profile = await _scope.ProfileAsync(ct);
        var kept = await LatestAsync(period, ct);
        if (!current && kept is not null)
        {
            var form = FormOf(kept);
            var figure = Figures(kept).FirstOrDefault(f => f.Field == field) ?? throw TaxScope.NotFound();
            var rows = _scope.Db.ReturnEntry.AsNoTracking().Where(e => e.ReturnId == kept.Id && e.Field == field);
            var hidden = SeesMargins ? [] : await rows.Where(e => e.CaseKey == TaxCaseKeys.Margin).GroupBy(e => e.Percent)
                .Select(g => new { Percent = g.Key, Documents = g.Select(e => e.DocumentAppId).Distinct().Count(), Base = g.Sum(e => e.Base), Tax = g.Sum(e => e.Tax) }).ToListAsync(ct);
            var summed = hidden.OrderByDescending(h => h.Percent).Select(h => Summed(period, profile, h.Percent, h.Documents, h.Base, h.Tax)).ToList();
            if (!SeesMargins)
            {
                rows = rows.Where(e => e.CaseKey != TaxCaseKeys.Margin);
            }

            var count = summed.Count + await rows.CountAsync(ct);
            var stored = summed.Skip(query.Skip).Take(query.PageSize).ToList();
            var entries = await rows.OrderBy(e => e.EntryDate).ThenBy(e => e.DocumentNumber).ThenBy(e => e.Id)
                .Skip(Math.Max(0, query.Skip - summed.Count)).Take(query.PageSize - stored.Count).ToListAsync(ct);
            foreach (var e in entries)
            {
                var names = await _scope.NamesAsync(e.DocumentType, ct);
                stored.Add(new VatEntryDto
                {
                    DocumentId = e.DocumentAppId, DocumentType = e.DocumentType, DocumentNumber = names ? e.DocumentNumber : null, Source = e.Source, Date = e.EntryDate,
                    Partner = names ? e.Partner : null, TaxCase = e.CaseKey,
                    TaxCaseName = _scope.CaseName(profile, e.CaseKey), Percent = e.Percent, Base = e.Base, Tax = e.Tax, Href = await _scope.HrefAsync(e.DocumentType, e.DocumentAppId, ct),
                });
            }

            return new VatDocumentsDto(period.ToString(), FieldDtos(form, [figure], onlyGiven: true).Single(), new PageResult<VatEntryDto>(stored, count, count, query.Page, query.PageSize));
        }

        var now = await WorkOutAsync(period, await _reader.ReadAsync(period.First, period.Last, ct: ct), kept, ct);
        var shown = now.Figures.FirstOrDefault(f => f.Field == field) ?? throw TaxScope.NotFound();
        var ofField = now.Postings.Where(p => p.Field == field).ToLookup(p => !SeesMargins && p.Entry.TaxCase == TaxCaseKeys.Margin);
        var margins = ofField[true].GroupBy(p => p.Entry.Percent).OrderByDescending(g => g.Key)
            .Select(g => Summed(period, profile, g.Key, g.Select(p => p.Entry.DocumentId).Distinct().Count(), g.Sum(p => p.Base), g.Sum(p => p.Tax))).ToList();
        var postings = ofField[false].OrderBy(p => p.Entry.Date).ThenBy(p => p.Entry.DocumentNumber, StringComparer.Ordinal).ToList();
        var matching = margins.Count + postings.Count;
        var live = margins.Skip(query.Skip).Take(query.PageSize).ToList();
        foreach (var (entry, _, net, tax) in postings.Skip(Math.Max(0, query.Skip - margins.Count)).Take(query.PageSize - live.Count))
        {
            var names = await _scope.NamesAsync(entry.DocumentType, ct);
            live.Add(new VatEntryDto
            {
                DocumentId = entry.DocumentId, DocumentType = entry.DocumentType, DocumentNumber = names ? entry.DocumentNumber : null, Source = entry.Source, Date = entry.Date,
                Partner = names ? entry.Partner : null,
                TaxCase = entry.TaxCase, TaxCaseName = _scope.CaseName(profile, entry.TaxCase), Percent = entry.Percent, Base = net, Tax = tax,
                Href = await _scope.HrefAsync(entry.DocumentType, entry.DocumentId, ct),
            });
        }

        return new VatDocumentsDto(period.ToString(), FieldDtos(now.Form, [shown], onlyGiven: true).Single(), new PageResult<VatEntryDto>(live, matching, matching, query.Page, query.PageSize));
    }

    /// <summary>Whether the one who acts may see the margin of a single sale.</summary>
    private bool SeesMargins => _scope.Actor.Has(UsedRights.Margin);

    /// <summary>The margins of a rate in one row: no document, no partner, no day of a sale.</summary>
    private VatEntryDto Summed(TaxPeriod period, TaxProfile profile, decimal percent, int documents, decimal net, decimal tax) => new()
    {
        Summed = documents, DocumentId = Guid.Empty, Source = TaxEntrySource.Invoice, Date = period.Last, TaxCase = TaxCaseKeys.Margin, TaxCaseName = _scope.CaseName(profile, TaxCaseKeys.Margin),
        Percent = percent, Base = net, Tax = tax,
    };

    /// <summary>
    /// Checks <paramref name="period"/>: numbers without a gap, a field for every document, no drafts, VAT IDs written like one, nothing left out, nothing written off. It changes nothing. The numbers and customers it names need
    /// <see cref="TaxModule.Returns"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<TaxCheckDto> CheckAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Returns);
        var data = await _reader.ReadAsync(period.First, period.Last, ct: ct);
        var latest = await LatestAsync(period, ct);
        var now = await WorkOutAsync(period, data, latest, ct);
        var profile = await _scope.ProfileAsync(ct);
        var gaps = await GapsAsync(period, ct);
        var drafts = await DraftsAsync(period, ct);
        var badIds = data.Entries.Concat(data.OtherCurrency)
            .Where(e => e.IsDocument && !data.Withdrawn.Contains(e.DocumentId) && NeedsVatId(profile.Case(e.TaxCase)) && !VatId.IsPlausible(e.PartnerVatId))
            .DistinctBy(e => e.DocumentId).ToList();
        var missing = MarginMissing(data, await NoInputTaxAsync(latest, ct)).Concat(data.OtherCurrency).DistinctBy(e => e.DocumentId).ToList();
        var writtenOff = data.WrittenOff.DistinctBy(e => e.DocumentId).ToList();
        List<TaxCheckPointDto> points =
        [
            Point(TaxCheckCodes.Numbers, "Numbers", gaps.Count, [.. gaps.Take(MostItems).Select(g => new TaxCheckItemDto(g.First == g.Last ? g.First : g.First + " \u2013 " + g.Last, null))]),
            await HashesAsync(period, ct),
            Point(TaxCheckCodes.Cases, "Cases", now.Unassigned.DistinctBy(e => e.DocumentId).Count(), await ItemsAsync(now.Unassigned.DistinctBy(e => e.DocumentId), profile, ct)),
            Point(TaxCheckCodes.Drafts, "Drafts", drafts.Count, drafts.Items),
            Point(TaxCheckCodes.VatIds, "VatIds", badIds.Count, await ItemsAsync(badIds, null, ct)),
            Point(TaxCheckCodes.Complete, "Complete", missing.Count, await ItemsAsync(missing, null, ct)),
            Point(TaxCheckCodes.WriteOff, "WriteOff", writtenOff.Count, await ItemsAsync(writtenOff, null, ct)),
        ];
        return new TaxCheckDto(period.ToString(), points.TrueForAll(p => p.Passed), points);
    }

    /// <summary>
    /// Keeps the figures of now as the return of <paramref name="period"/>: the first one, or a corrected one when documents changed the figures since. When nothing changed the return that is there
    /// is the answer, so two who finalize at once make one return.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_form</c> (a country without a form), <c>period_not_over</c>, <c>period_overlaps</c> (a return of the month or the quarter around it is there), <c>check_open</c> (the check
    /// found something and <see cref="VatFinalizeInput.AcceptOpen"/> is not set), <c>figures_changed</c> (others than the ones one saw).
    /// </exception>
    public async Task<VatReturnDto> FinalizeAsync(TaxPeriod period, VatFinalizeInput? input = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Returns);
        _scope.Demand(TaxModule.Read);
        input ??= new VatFinalizeInput();
        if (await _scope.FormAsync(period.Year, ct) is null)
        {
            throw new BizException("no_form", "tax.Error.NoForm");
        }

        if (await _scope.TodayAsync(ct) <= period.Last)
        {
            throw new BizException("period_not_over", "tax.Error.PeriodNotOver", _scope.PeriodName(period));
        }

        if (!input.AcceptOpen && !(await CheckAsync(period, ct)).Passed)
        {
            throw new BizException("check_open", "tax.Error.CheckOpen");
        }

        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.Db.LockAllAsync<Return>(ct);
            var latest = await LatestAsync(period, ct);
            await RefuseOverlapAsync(period, ct);

            // read again behind the lock: what one keeps is what stands there now
            var now = await WorkOutAsync(period, await _reader.ReadAsync(period.First, period.Last, fresh: true, ct), latest, ct);
            if (input.Stamp is { Length: > 0 } seen && seen != StampOf(now))
            {
                throw new BizException("figures_changed", "tax.Error.FiguresChanged");
            }

            if (latest is null || VatReturnMath.Difference(Figures(latest), now.Figures).Count > 0)
            {
                var row = await NewReturnAsync(period, latest, now, ct);
                _scope.Db.Add(row);
                await _scope.Db.SaveChangesAsync(ct);
                _scope.Db.Publish(TaxEvents.ReturnFinalized, 1, EventOf(row, period));
                await _scope.Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                _scope.Db.ChangeTracker.Clear();
            }
        }

        return await ComputeAsync(period, ct);
    }

    /// <summary>Notes that the tax office has the return <paramref name="returnId"/>. Its figures stay; day and reference can be put right by calling it again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>date_invalid</c> (after today, before the period was over), <c>too_long</c>.</exception>
    public async Task<VatReturnListDto> MarkSubmittedAsync(Guid returnId, VatSubmittedInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Returns);
        _scope.Demand(TaxModule.Read);
        var row = await _scope.Db.Return.FirstOrDefaultAsync(r => r.AppId == returnId, ct) ?? throw TaxScope.NotFound();
        if (input.Date > await _scope.TodayAsync(ct) || input.Date <= TaxPeriod.FromKey(row.Year, row.Period).Last)
        {
            throw new BizException("date_invalid", "tax.Error.SubmittedDate") { Field = nameof(VatSubmittedInput.Date) };
        }

        var reference = input.Reference?.Trim() is { Length: > 0 } text ? text : null;
        if (reference?.Length > Return.ReferenceLength)
        {
            throw new BizException("too_long", "tax.Error.TooLong", Return.ReferenceLength) { Field = nameof(VatSubmittedInput.Reference) };
        }

        row.State = VatReturnState.Submitted;
        row.SubmittedDate = input.Date;
        row.Reference = reference;
        await _scope.Db.SaveChangesAsync(ct);
        return ListDto(row);
    }

    /// <summary>The figures of <paramref name="period"/> as a CSV file, as <see cref="ComputeAsync"/> shows them: a line per field, then the two sums and the amount to pay. Needs <see cref="TaxModule.Export"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(string Name, byte[] Content)> CsvAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Export);
        var dto = await ComputeAsync(period, ct);
        static string? Amount(decimal value, bool shown) => shown ? value.ToString("0.00", CultureInfo.InvariantCulture) : null;
        var rows = dto.Fields
            .Select(f => (IReadOnlyList<string?>)
            [
                f.Number, f.Label, f.Documents.ToString(CultureInfo.InvariantCulture), Amount(f.Base, f.Content != VatFieldContent.Tax), Amount(f.Tax, f.Content != VatFieldContent.Base),
            ])
            .Append([null, _scope.T("tax.Sum.Output"), null, null, Amount(dto.OutputTax, true)])
            .Append([null, _scope.T("tax.Sum.Input"), null, null, Amount(dto.InputTax, true)])
            .Append([dto.PayableNumber, _scope.T(dto.Payable < 0m ? "tax.Refund" : "tax.Payable"), null, null, Amount(dto.Payable, true)]);
        var name = _scope.T("tax.File.VatReturn") + "-" + period + (dto.Sequence > 0 ? "-" + dto.Sequence.ToString(CultureInfo.InvariantCulture) : string.Empty) + ".csv";
        return (name, Csv.Write([_scope.T("tax.Column.Field"), _scope.T("tax.Column.Label"), _scope.T("tax.Column.Documents"), _scope.T("tax.Column.Base"), _scope.T("tax.Column.Tax")], rows));
    }

    /// <summary>
    /// The figures of <paramref name="period"/> as a PDF on the paper of the company, as <see cref="ComputeAsync"/> shows them: the fields that have a value, the two sums and the amount to pay. It is for
    /// the files of the company, not the form of the tax office. Needs <see cref="TaxModule.Export"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(string Name, byte[] Content)> PdfAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Export);
        var dto = await ComputeAsync(period, ct);
        string Money(decimal value) => _scope.Money(value, dto.Currency);
        string Day(DateOnly day) => day.ToString("d", HomeCulture);
        List<LetterFact> facts =
        [
            new(_scope.T("tax.Sheet.Period"), _scope.PeriodName(period)),
            new(_scope.T("tax.Sheet.State"), _scope.T("tax.State." + dto.State)),
        ];
        if (dto.SubmittedDate is { } submitted)
        {
            facts.Add(new LetterFact(_scope.T("tax.Sheet.Submitted"), Day(submitted)));
        }

        if (dto.Reference is { } reference)
        {
            facts.Add(new LetterFact(_scope.T("tax.Sheet.Reference"), reference));
        }

        // input tax with a minus, as the page and the sum below write it
        var input = dto.Groups.Where(g => g.Side == VatFieldSide.Input).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var letter = new LetterInput
        {
            Title = _scope.T(!dto.IsOfficial ? "tax.Return.TitlePlain" : dto.Sequence > 0 ? "tax.Return.TitleCorrected" : "tax.Return.Title", _scope.PeriodName(period)),
            Language = _scope.Language,
            Facts = facts,
            Columns =
            [
                new LetterColumn(_scope.T("tax.Column.Field"), 1.2f), new LetterColumn(_scope.T("tax.Column.Label"), 5f), new LetterColumn(_scope.T("tax.Column.Base"), 2f, Right: true),
                new LetterColumn(_scope.T("tax.Column.Tax"), 2f, Right: true),
            ],
            Rows =
            [
                .. dto.Fields.Where(f => f.Documents > 0).Select(f => (IReadOnlyList<string>)
                    [f.Number ?? "\u2013", f.Label, f.Content == VatFieldContent.Tax ? "\u2013" : Money(f.Base), f.Content == VatFieldContent.Base ? "\u2013" : Money(input.Contains(f.Group) ? -f.Tax : f.Tax)]),
            ],
            Sums = [new LetterFact(_scope.T("tax.Sum.Output"), Money(dto.OutputTax)), new LetterFact(_scope.T("tax.Sum.Input"), Money(-dto.InputTax))],
            Total = new LetterFact(_scope.T(dto.Payable < 0m ? "tax.Refund" : "tax.Payable"), Money(Math.Abs(dto.Payable))),
        };
        var name = _scope.T("tax.File.VatReturn") + "-" + period + (dto.Sequence > 0 ? "-" + dto.Sequence.ToString(CultureInfo.InvariantCulture) : string.Empty) + ".pdf";
        return (name, await _scope.Services.GetRequiredService<ILetterOutput>().RenderAsync(letter, ct));
    }

    // ------------------------------------------------------------------------------------------------------------- for the module

    /// <summary>The last return kept for <paramref name="period"/>, with nothing of what it is made of; null for none.</summary>
    internal Task<Return?> LatestAsync(TaxPeriod period, CancellationToken ct) =>
        _scope.Db.Return.AsNoTracking().Where(r => r.Year == period.Year && r.Period == period.Key).OrderByDescending(r => r.Sequence).FirstOrDefaultAsync(ct);

    /// <summary>The figures of now over <paramref name="data"/>, on the form of the country or per tax case; <paramref name="latest"/> is the last return kept for the period.</summary>
    internal async Task<VatReturnResult> WorkOutAsync(TaxPeriod period, TaxData data, Return? latest, CancellationToken ct)
    {
        var profile = await _scope.ProfileAsync(ct);
        var noInputTax = await NoInputTaxAsync(latest, ct);
        return await _scope.FormAsync(period.Year, ct) is { } form
            ? VatReturnMath.Compute(form, data.Entries, profile, noInputTax)
            : VatReturnMath.ComputeByCase(data.Entries, profile, noInputTax);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>
    /// Whether a period is worked out without input tax. A small business takes none off; the company says that without a date, so a period that was kept once stays with what it was kept with, and the
    /// company of today decides for the others (S-04).
    /// </summary>
    private async Task<bool> NoInputTaxAsync(Return? latest, CancellationToken ct) => latest?.NoInputTax ?? (await _scope.CompanyAsync(ct)).SmallBusiness;

    /// <summary>
    /// The documents under the margin scheme whose tax is missing: those with a margin nobody knows, all of them while the module used is off. An invoice that was cancelled and what took it back are
    /// nothing, and a small business has no tax in its margins.
    /// </summary>
    private static IEnumerable<VatEntry> MarginMissing(TaxData data, bool smallBusiness) =>
        data.HasMargins ? data.MarginMissing : smallBusiness ? [] : data.MarginSales.Where(e => e.IsDocument && !data.Withdrawn.Contains(e.DocumentId));

    private static bool NeedsVatId(TaxCase? taxCase) => taxCase is { RecapitulativeStatement: true } || taxCase?.Key == TaxCaseKeys.InputIntraEu;

    private async Task<VatReturnDto> DtoAsync(TaxPeriod period, VatReturnResult now, TaxData data, Return? kept, CancellationToken ct)
    {
        var company = await _scope.CompanyAsync(ct);
        var form = kept is null ? now.Form : FormOf(kept);
        var figures = kept is null ? now.Figures : Figures(kept);

        // figures of two forms cannot be compared: after a change of the country the kept return stands as it is
        var comparable = kept is not null && now.Form.IsOfficial && string.Equals(now.Form.Country, kept.Country, StringComparison.OrdinalIgnoreCase);
        var difference = comparable ? VatReturnMath.Difference(figures, now.Figures) : [];
        return new VatReturnDto
        {
            Period = period.ToString(),
            From = period.First,
            To = period.Last,
            Country = kept?.Country ?? company.Country,
            Currency = kept?.Currency ?? await _scope.CurrencyAsync(ct),
            IsOfficial = form.IsOfficial,
            FormYear = kept?.FormYear ?? form.Year,
            State = kept?.State ?? VatReturnState.Draft,
            ReturnId = kept?.AppId,
            Sequence = kept?.Sequence ?? 0,
            FinalizedAt = kept?.FinalizedAt,
            SubmittedDate = kept?.SubmittedDate,
            Reference = kept?.Reference,
            DueDate = period.DueDate(_scope.DueDay, _scope.Extension),
            Groups = [.. form.Groups.Select(g => new VatGroupDto(g.Key, TaxTexts.Get(g.LabelKey, _scope.Language), g.Side))],
            Fields = FieldDtos(form, figures),
            OutputTax = kept?.OutputTax ?? now.OutputTax,
            InputTax = kept?.InputTax ?? now.InputTax,
            Payable = kept?.Payable ?? now.Payable,
            PayableNumber = form.PayableNumber,
            Documents = kept is null
                ? now.Postings.Where(p => p.Entry.IsDocument).Select(p => p.Entry.DocumentId).Distinct().Count()
                : await _scope.Db.ReturnEntry.AsNoTracking()
                    .Where(e => e.ReturnId == kept.Id && e.Source != TaxEntrySource.CashDiscount && e.Source != TaxEntrySource.SupplierCashDiscount)
                    .Select(e => e.DocumentAppId).Distinct().CountAsync(ct),
            Difference = difference.Count == 0 ? null : new VatDifferenceDto(
                FieldDtos(form, difference, onlyGiven: true), now.OutputTax - kept!.OutputTax, now.InputTax - kept.InputTax, now.Payable - kept.Payable),
            Notices = Notices(period, form, now, data, await NoInputTaxAsync(kept, ct)),
            Stamp = StampOf(now),
        };
    }

    /// <summary>What the figures leave out, the most important first. The last one always holds: what was never a document is not there.</summary>
    private List<TaxNoticeDto> Notices(TaxPeriod period, VatReturnForm shown, VatReturnResult now, TaxData data, bool smallBusiness)
    {
        var notices = new List<TaxNoticeDto>();
        if (!shown.IsOfficial)
        {
            notices.Add(new TaxNoticeDto(TaxNoticeCodes.NoForm, _scope.T("tax.Notice.NoForm"), 0));
        }

        Count(TaxNoticeCodes.Unassigned, "tax.Notice.Unassigned", now.Unassigned);
        if (data.HasMargins)
        {
            var page = UsedNames.MarginPage + "?period=" + period.Kind.ToString().ToLowerInvariant() + "&from=" + period.First.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&by=" + InvoiceDateKind.TaxDay;
            Count(TaxNoticeCodes.Margin, "tax.Notice.Margin", MarginMissing(data, smallBusiness), SeesMargins ? page : null);
        }
        else
        {
            Count(TaxNoticeCodes.UsedOff, "tax.Notice.UsedOff", MarginMissing(data, smallBusiness));
        }

        Count(TaxNoticeCodes.Currency, "tax.Notice.Currency", data.OtherCurrency);
        Count(TaxNoticeCodes.WriteOff, "tax.Notice.WriteOff", data.WrittenOff);
        Count(TaxNoticeCodes.WriteOffTakenBack, "tax.Notice.WriteOffTakenBack", data.WriteOffsTakenBack);
        if (data.Incoming is null)
        {
            notices.Add(new TaxNoticeDto(TaxNoticeCodes.PurchasingOff, _scope.T("tax.Notice.PurchasingOff"), 0));
        }

        if (!data.HasPayments)
        {
            notices.Add(new TaxNoticeDto(TaxNoticeCodes.PaymentsOff, _scope.T("tax.Notice.PaymentsOff"), 0));
        }

        notices.Add(new TaxNoticeDto(TaxNoticeCodes.OnlyDocuments, _scope.T("tax.Notice.OnlyDocuments"), 0));
        return notices;

        void Count(string code, string key, IEnumerable<VatEntry> entries, string? href = null)
        {
            var count = entries.Select(e => e.DocumentId).Distinct().Count();
            if (count > 0)
            {
                notices.Add(new TaxNoticeDto(code, count == 1 ? _scope.T(key + ".One") : _scope.T(key, count.ToString(HomeCulture)), count) { Href = href });
            }
        }
    }

    private CultureInfo HomeCulture => Kernel.Home.HomeClock.CultureOf(_scope.Language);

    private List<VatFieldDto> FieldDtos(VatReturnForm form, IReadOnlyList<VatFigure> figures, bool onlyGiven = false)
    {
        var byKey = figures.ToDictionary(f => f.Field, StringComparer.Ordinal);
        return
        [
            .. form.Groups.SelectMany(g => g.Fields.Select(f => (Group: g.Key, Field: f)))
                .Where(f => !onlyGiven || byKey.ContainsKey(f.Field.Key))
                .Select(f => (f.Group, f.Field, Figure: byKey.GetValueOrDefault(f.Field.Key)))
                .Select(f => new VatFieldDto(f.Field.Key, f.Field.Number, f.Group, LabelOf(f.Field), f.Field.Content, f.Figure?.Documents ?? 0, f.Figure?.Base ?? 0m, f.Figure?.Tax ?? 0m)),
        ];
    }

    private string LabelOf(VatFormField field) =>
        TaxTexts.Get(field.LabelKey, _scope.Language) + (field.Percent is { } percent ? " \u00b7 " + percent.ToString("0.##", HomeCulture) + "\u00a0%" : string.Empty);

    /// <summary>The form a kept return was made on; a version that is gone would be a mistake of the program, not of the person.</summary>
    private static VatReturnForm FormOf(Return kept) =>
        VatReturnForm.Find(kept.Country, kept.FormYear) ?? throw new InvalidOperationException($"There is no form {kept.Country}/{kept.FormYear}.");

    private static IReadOnlyList<VatFigure> Figures(Return kept) => JsonSerializer.Deserialize<List<VatFigure>>(kept.Figures, BizJson.Options) ?? [];

    /// <summary>A mark of the figures: the same figures have the same one.</summary>
    private static string StampOf(VatReturnResult result)
    {
        var text = new StringBuilder(result.Form.Country).Append('/').Append(result.Form.Year);
        foreach (var figure in result.Figures.Where(f => f.HasValue))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{figure.Field}:{figure.Documents}:{figure.Base:0.00}:{figure.Tax:0.00}");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    private async Task<Return> NewReturnAsync(TaxPeriod period, Return? latest, VatReturnResult now, CancellationToken ct)
    {
        static string? Cut(string? text, int length) => text?.Length > length ? text[..length] : text;
        return new Return
        {
            Year = period.Year,
            Period = period.Key,
            Sequence = latest is null ? 0 : latest.Sequence + 1,
            Country = now.Form.Country!,
            FormYear = now.Form.Year!.Value,
            Currency = await _scope.CurrencyAsync(ct),
            NoInputTax = await NoInputTaxAsync(latest, ct),
            Figures = JsonSerializer.Serialize(now.Figures, BizJson.Options),
            OutputTax = now.OutputTax,
            InputTax = now.InputTax,
            Payable = now.Payable,
            FinalizedAt = _scope.Now,
            FinalizedBy = _scope.Actor.PersonId,
            Entries =
            [
                .. now.Postings.Select(p => new ReturnEntry
                {
                    DocumentAppId = p.Entry.DocumentId,
                    DocumentType = p.Entry.DocumentType,
                    DocumentNumber = p.Entry.DocumentNumber,
                    Source = p.Entry.Source,
                    EntryDate = p.Entry.Date,
                    Partner = Cut(p.Entry.Partner, ReturnEntry.PartnerLength),
                    CaseKey = p.Entry.TaxCase,
                    Percent = p.Entry.Percent,
                    Field = p.Field,
                    Base = p.Base,
                    Tax = p.Tax,
                }),
            ],
        };
    }

    private static TaxReturnEvent EventOf(Return row, TaxPeriod period) => new()
    {
        Id = row.AppId, Period = period.ToString(), From = period.First, To = period.Last, Sequence = row.Sequence, FormYear = row.FormYear, Currency = row.Currency, OutputTax = row.OutputTax,
        InputTax = row.InputTax, Payable = row.Payable,
    };

    /// <summary>A month and its quarter would give the tax office the same documents twice.</summary>
    private async Task RefuseOverlapAsync(TaxPeriod period, CancellationToken ct)
    {
        var kept = await _scope.Db.Return.AsNoTracking().Where(r => r.Year == period.Year && r.Period != period.Key).Select(r => r.Period).Distinct().ToListAsync(ct);
        if (kept.Select(key => TaxPeriod.FromKey(period.Year, key)).OrderBy(p => p.First).FirstOrDefault(p => p.Overlaps(period)) is { } other)
        {
            throw new BizException("period_overlaps", "tax.Error.PeriodOverlaps", _scope.PeriodName(other));
        }
    }

    private static VatReturnListDto ListDto(Return row) => new()
    {
        Id = row.AppId, Period = TaxPeriod.FromKey(row.Year, row.Period).ToString(), Sequence = row.Sequence, State = row.State, Currency = row.Currency, OutputTax = row.OutputTax, InputTax = row.InputTax,
        Payable = row.Payable, FinalizedAt = row.FinalizedAt, SubmittedDate = row.SubmittedDate, Reference = row.Reference,
    };

    // ------------------------------------------------------------------------------------------------------------- the check

    private TaxCheckPointDto Point(string code, string part, int count, IReadOnlyList<TaxCheckItemDto> items) =>
        new(code, count == 0, count switch { 0 => _scope.T("tax.Check." + part + ".Ok"), 1 => _scope.T("tax.Check." + part + ".One"), _ => _scope.T("tax.Check." + part + ".Many", count.ToString(HomeCulture)) }, count, items);

    /// <summary>
    /// Whether the documents of the period still are what they were at their issue, and whether their numbers were given in order (S-03). It is worked out now, not read from an old run. Gaps are the
    /// point above it. What somebody gave a reason for is settled. Files of partners are only looked for: they are read before the closing.
    /// </summary>
    private async Task<TaxCheckPointDto> HashesAsync(TaxPeriod period, CancellationToken ct)
    {
        var pass = new PeriodPass(_scope, TimeSpan.Zero);
        await pass.CheckAsync(period.First, period.Last, null, ct);
        var found = pass.Findings.Where(f => f.Code is IntegrityCodes.Hashes or IntegrityCodes.Papers).ToList();
        var items = new List<TaxCheckItemDto>();
        foreach (var item in found.SelectMany(f => f.Items).Where(i => i.Reason is null).Take(MostItems))
        {
            items.Add(new TaxCheckItemDto(item.Number ?? _scope.T("tax.Integrity.NoNumber"), item.DocumentId is { } id ? await _scope.HrefAsync(item.TypeId, id, ct) : null));
        }

        return Point(TaxCheckCodes.Hashes, "Hashes", found.Sum(f => f.Count - f.Confirmed), items);
    }

    /// <summary>The gaps in the numbers of our invoices and credit notes that end at a document of the period.</summary>
    private async Task<List<NumberGap>> GapsAsync(TaxPeriod period, CancellationToken ct)
    {
        IReadOnlyList<IssuedNumber> numbers;
        using (_scope.Host.RunAs(BizActor.System(_scope.RequireCompany())))
        {
            // a year back and everything after: a number may stand on a document dated in another month
            numbers = await _scope.Documents.IssuedNumbersAsync([InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote], period.First.AddYears(-1), DateOnly.MaxValue, ct);
        }

        var gaps = new List<NumberGap>();
        foreach (var type in numbers.GroupBy(n => n.TypeId, StringComparer.Ordinal))
        {
            var dates = type.DistinctBy(n => n.Number).ToDictionary(n => n.Number, n => n.DocumentDate, StringComparer.Ordinal);
            gaps.AddRange(NumberGaps.Find(type.Select(n => new RangeNumber(n.Number, n.DocumentDate, n.NumberRange, n.Pattern) { Counter = n.Counter, Period = n.Period })).Where(g => dates[g.Before] >= period.First && dates[g.Before] <= period.Last));
        }

        return gaps;
    }

    /// <summary>The drafts of invoices and credit notes, ours and those of suppliers, dated in the period.</summary>
    private async Task<(int Count, IReadOnlyList<TaxCheckItemDto> Items)> DraftsAsync(TaxPeriod period, CancellationToken ct)
    {
        DocumentPage page;
        using (_scope.Host.RunAs(BizActor.System(_scope.RequireCompany())))
        {
            var on = (await _scope.Documents.TypesAsync(ct)).Select(t => t.Id).ToList();
            var types = new[] { InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote, PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote }.Where(t => on.Contains(t)).ToList();
            if (types.Count == 0)
            {
                return (0, []);
            }

            page = await _scope.Documents.ListAsync(
                new DocumentQuery(types[0], Phase: DocumentPhase.Draft, From: period.First, To: period.Last, Page: new PageQuery(1, MostItems), Descending: false) { AlsoTypes = [.. types.Skip(1)] }, ct);
        }

        var items = new List<TaxCheckItemDto>();
        foreach (var draft in page.Items)
        {
            // without the right to the document the check says that there is one, not whose it is
            var href = await _scope.HrefAsync(draft.TypeId, draft.Id, ct);
            var date = draft.DocumentDate.ToString("d", HomeCulture);
            items.Add(new TaxCheckItemDto(href is null || draft.ContactName is null ? _scope.T("tax.Check.Draft", date) : _scope.T("tax.Check.DraftOf", draft.ContactName, date), href));
        }

        return (page.Matching, items);
    }

    /// <summary>The documents of <paramref name="entries"/> by number, with the case that has no field where <paramref name="profile"/> is given.</summary>
    private async Task<IReadOnlyList<TaxCheckItemDto>> ItemsAsync(IEnumerable<VatEntry> entries, TaxProfile? profile, CancellationToken ct)
    {
        var items = new List<TaxCheckItemDto>();
        foreach (var entry in entries.Take(MostItems))
        {
            var name = entry.DocumentNumber ?? entry.Partner ?? string.Empty;
            var text = profile is null
                ? entry.Partner is { Length: > 0 } partner && partner != name ? name + " \u00b7 " + partner : name
                : name + " \u00b7 " + _scope.CaseName(profile, entry.TaxCase) + " " + entry.Percent.ToString("0.##", HomeCulture) + "\u00a0%";
            items.Add(new TaxCheckItemDto(text, await _scope.HrefAsync(entry.DocumentType, entry.DocumentId, ct)));
        }

        return items;
    }
}
