using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The export for the tax adviser (S-02): documents and payments of a period as bookings in the DATEV format, with their papers, in one ZIP. A document counts by its own date; the day its tax counts
/// (<see cref="Domain.Tax.Reporting.TaxDay"/>) is told where it lies in another month. Nothing is guessed: while an account, a key or a cent is missing there is no file. A record is exported once,
/// unless somebody asks for it again; an export is never changed.
/// </summary>
public sealed class DatevExportService
{
    /// <summary>The purpose of the file (<see cref="IFiles"/>).</summary>
    public const string Purpose = "datev-export";

    /// <summary>The right to see invoices; the module invoicing owns it.</summary>
    private const string ReadInvoices = "invoicing.read";

    /// <summary>The right to see payments; the module payments owns it.</summary>
    private const string ReadPayments = "payments.read";

    /// <summary>How many numbers a line of the preview names.</summary>
    private const int Examples = 3;

    /// <summary>How far back the preview looks for documents that came after the export of their month.</summary>
    private const int MonthsBack = 3;

    private readonly TaxScope _scope;
    private readonly DatevSettingsService _settings;

    internal DatevExportService(TaxScope scope, DatevSettingsService settings)
    {
        _scope = scope;
        _settings = settings;
    }

    // ------------------------------------------------------------------------------------------------------------- for pages and API

    /// <summary>What of the company the one who acts can export: a source is a matter of the right to read its records, for the file names them all.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<DatevSource>> SourcesAsync(CancellationToken ct = default)
    {
        DemandExport();
        List<DatevSource> sources = [];
        var invoices = await _scope.ReadsAsync(InvoicingDocuments.Invoice, ct);
        if (invoices)
        {
            sources.Add(DatevSource.Invoices);
        }

        var purchases = await _scope.ReadsAsync(PurchasingDocuments.Invoice, ct);
        if (purchases)
        {
            sources.Add(DatevSource.SupplierInvoices);
        }

        // a payment names the documents it pays
        if (invoices && _scope.Actor.Has(ReadPayments) && _scope.Services.GetRequiredService<IReceivablesReader>().Available)
        {
            sources.Add(DatevSource.Payments);
        }

        if (purchases)
        {
            sources.Add(DatevSource.SupplierPayments);
        }

        return sources;
    }

    /// <summary>What an export would hold now, what is missing for it and what stays out. Nothing is kept.</summary>
    /// <exception cref="BizException"><c>forbidden</c> (also a source one may not read), <c>range_invalid</c>, <c>sources_missing</c>.</exception>
    public async Task<DatevPreviewDto> PreviewAsync(DatevRange range, CancellationToken ct = default)
    {
        var (from, to, sources) = await CheckAsync(range, ct);
        var work = await WorkAsync(from, to, sources, range.IncludeExported, keep: false, ct);
        return await PreviewOfAsync(work, ct);
    }

    /// <summary>
    /// Makes the export: the ZIP goes to the files of the company, the records are noted as exported and customers and suppliers get their numbers, all together or not at all. Two who export at once
    /// wait for each other; the second one finds what the first one left.
    /// </summary>
    /// <exception cref="BizException">as <see cref="PreviewAsync"/>; <c>gaps</c> (something is missing), <c>nothing_to_export</c>.</exception>
    public async Task<DatevExportDto> CreateAsync(DatevRange range, CancellationToken ct = default)
    {
        var (from, to, sources) = await CheckAsync(range, ct);
        Guid id;
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.Db.LockAllAsync<DatevExport>(ct);
            var work = await WorkAsync(from, to, sources, range.IncludeExported, keep: true, ct);
            if (work.Gaps.Count > 0)
            {
                throw new BizException("gaps", "tax.Datev.Error.Gaps");
            }

            if (work.Bookings.Count == 0)
            {
                throw new BizException("nothing_to_export", "tax.Datev.Error.Nothing");
            }

            var file = await StoreAsync(work, ct);
            var row = new DatevExport
            {
                AppId = Guid.CreateVersion7(), From = from, To = to, Sources = string.Join(',', sources), Bookings = work.Bookings.Count, Records = work.Records, FileId = file.Id, FileName = file.FileName,
                Size = file.Size, Sha256 = file.Sha256, CreatedAt = _scope.Now, CreatedByName = file.CreatedBy, Items = [.. work.Items],
            };
            _scope.Db.Add(row);
            await _scope.Db.SaveChangesAsync(ct);
            _scope.Db.Publish(TaxEvents.DatevExported, 1, new DatevExportedEvent(row.AppId, from, to, sources, row.Records, row.Bookings));
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            id = row.AppId;
        }

        _scope.Db.ChangeTracker.Clear();
        return Dto(await _scope.Db.DatevExport.AsNoTracking().FirstAsync(e => e.AppId == id, ct));
    }

    /// <summary>The exports, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<DatevExportDto>> ListAsync(PageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        DemandExport();
        var page = query.Normalized();
        var total = await _scope.Db.DatevExport.CountAsync(ct);
        var rows = await _scope.Db.DatevExport.AsNoTracking().OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return new PageResult<DatevExportDto>([.. rows.Select(Dto)], total, total, page.Page, page.PageSize);
    }

    /// <summary>The file of an export, as it was made; the caller disposes it. Whoever may no longer read one of its sources does not get it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<FileContent> FileAsync(Guid exportId, CancellationToken ct = default)
    {
        DemandExport();
        var row = await _scope.Db.DatevExport.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == exportId, ct) ?? throw TaxScope.NotFound();
        DemandSources(SourcesOf(row));
        return await _scope.Services.GetRequiredService<IFiles>().OpenAsync(row.FileId, ct) ?? throw TaxScope.NotFound();
    }

    // ------------------------------------------------------------------------------------------------------------- working out

    /// <summary>Everything one export is made of.</summary>
    private sealed class Work
    {
        public required DateOnly From { get; init; }

        public required DateOnly To { get; init; }

        public required string Currency { get; init; }

        public required DatevBook Book { get; init; }

        public required IReadOnlyList<DatevSource> Sources { get; init; }

        /// <summary>What the modules gave for the period.</summary>
        public required DatevRecords Known { get; init; }

        public List<DatevSourceDto> Counts { get; } = [];

        public List<DatevBooking> Bookings { get; } = [];

        public List<DatevGap> Gaps { get; } = [];

        public List<DatevLeftOut> LeftOut { get; } = [];

        public List<DatevExportItem> Items { get; } = [];

        public List<DatevDocument> Documents { get; } = [];

        public List<DatevPaper> Papers { get; } = [];

        /// <summary>The documents that are booked but have no paper to go with them.</summary>
        public List<DatevDocument> WithoutPaper { get; } = [];

        public List<DatevPartyRow> Parties { get; } = [];

        public int Records { get; set; }

        public int Exported { get; set; }
    }

    private async Task<Work> WorkAsync(DateOnly from, DateOnly to, IReadOnlyList<DatevSource> sources, bool again, bool keep, CancellationToken ct)
    {
        var book = await _settings.BookAsync(ct);
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var known = await ReadAsync(from, to, sources, ct);
        var work = new Work { From = from, To = to, Currency = currency, Book = book, Sources = sources, Known = known };
        if (book.Setting.Consultant is null)
        {
            work.Gaps.Add(new DatevGap(DatevGapCode.ConsultantMissing, null, Guid.Empty, default, null));
        }

        if (book.Setting.Client is null)
        {
            work.Gaps.Add(new DatevGap(DatevGapCode.ClientMissing, null, Guid.Empty, default, null));
        }

        var parties = new PartyBook(_scope, book, keep);
        await parties.LoadAsync(ct);
        var judge = await DatevJudge.CreateAsync(_scope, book, parties, known, again, ct);
        foreach (var record in judge.Decide())
        {
            if (record.IsExported)
            {
                work.Exported++;
                continue;
            }

            work.LeftOut.AddRange(record.LeftOut);
            work.Bookings.AddRange(record.Outcome.Bookings);
            work.Gaps.AddRange(record.Outcome.Gaps);
            work.Items.AddRange(record.Takes.Select(kind => new DatevExportItem { Kind = kind, RecordAppId = record.Id, Account = record.Party, PartyDay = record.Document?.PartyDay, Repeat = judge.Has(kind, record.Id) }));
            if (record.Document is { } document)
            {
                work.Documents.Add(document);
                if (record.WithoutPaper)
                {
                    work.WithoutPaper.Add(document);
                }
            }

            if (record.Paper is { } paper)
            {
                work.Papers.Add(paper);
            }

            if (record.IsWaiting)
            {
                Count(record);
            }
        }

        await PapersAsync(work, ct);
        work.Gaps.AddRange(DatevRules.SameNumbers(work.Documents));
        if (parties.IsFull)
        {
            work.Gaps.Add(new DatevGap(DatevGapCode.RangeFull, null, Guid.Empty, default, null));
        }

        // the file of customers and suppliers is only made for the export: the preview asks for no address
        if (keep && work.Gaps.Count == 0)
        {
            work.Parties.AddRange(await parties.RowsAsync(work.Documents, ct));
        }

        return work;

        void Count(DatevDecision record)
        {
            work.Records++;
            var at = work.Counts.FindIndex(c => c.Source == record.Source);
            var count = at < 0 ? new DatevSourceDto(record.Source, 0, 0, 0m) : work.Counts[at];
            count = count with { Records = count.Records + 1, Bookings = count.Bookings + record.Outcome.Bookings.Count, Total = count.Total + record.Total };
            if (at < 0)
            {
                work.Counts.Add(count);
            }
            else
            {
                work.Counts[at] = count;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    private async Task<DatevRecords> ReadAsync(DateOnly from, DateOnly to, IReadOnlyList<DatevSource> sources, CancellationToken ct)
    {
        var services = _scope.Services;
        return new DatevRecords(
            sources.Contains(DatevSource.Invoices) ? await services.GetRequiredService<IInvoiceReader>().IssuedAsync(from, to, InvoiceDateKind.InvoiceDate, ct) : [],
            sources.Contains(DatevSource.SupplierInvoices) ? await services.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.Invoice, ct) : [],
            sources.Contains(DatevSource.Payments) ? await services.GetRequiredService<IReceivablesReader>().PaymentsAsync(from, to, ct) : [],
            sources.Contains(DatevSource.SupplierPayments) ? await services.GetRequiredService<IPayablesReader>().PaymentsAsync(from, to, ct) : []);
    }

    /// <summary>Takes out the papers that are not there, before anybody exports: the preview names them.</summary>
    private async Task PapersAsync(Work work, CancellationToken ct)
    {
        var files = await _scope.Services.GetRequiredService<IFiles>().MissingAsync([.. work.Papers.Select(p => p.FileId).OfType<Guid>()], ct);
        var documents = await _scope.Services.GetRequiredService<IDocumentOutput>().WithoutPdfAsync([.. work.Papers.Where(p => p.FileId is null).Select(p => p.DocumentId)], ct);
        var gone = work.Papers.Where(p => p.FileId is { } id ? files.Contains(id) : documents.Contains(p.DocumentId)).ToHashSet();
        work.Papers.RemoveAll(gone.Contains);
        var ids = gone.Select(p => p.DocumentId).ToHashSet();
        work.WithoutPaper.AddRange(work.Documents.Where(d => ids.Contains(d.Id)));
    }

    // ------------------------------------------------------------------------------------------------------------- the file

    private async Task<FileDto> StoreAsync(Work work, CancellationToken ct)
    {
        var setting = work.Book.Setting;
        var header = new DatevHeader
        {
            CreatedAt = _scope.Now, Consultant = setting.Consultant!.Value, Client = setting.Client!.Value, AccountLength = setting.AccountLength, Currency = work.Currency, Chart = setting.Chart,
            FiscalYearStart = DatevRules.FiscalYearStart(work.To, setting.FiscalYearStartMonth), From = work.From, To = work.To,
        };
        var name = $"DATEV_{work.From:yyyyMMdd}_{work.To:yyyyMMdd}.zip";
        await using var zip = new DatevZip();
        foreach (var batch in DatevRules.Batches(work.Bookings, work.From, work.To, setting.FiscalYearStartMonth))
        {
            var text = ExtfWriter.Bookings(header with { From = batch.From, To = batch.To, FiscalYearStart = batch.FiscalYearStart }, batch.Bookings);
            await zip.AddTextAsync($"EXTF_Buchungsstapel_{batch.From:yyyyMMdd}_{batch.To:yyyyMMdd}{(batch.Part > 1 ? "_" + batch.Part.ToString(CultureInfo.InvariantCulture) : string.Empty)}.csv", text, ct);
        }

        if (work.Parties.Count > 0)
        {
            await zip.AddTextAsync("EXTF_Debitoren-Kreditoren.csv", ExtfWriter.Parties(header, work.Parties), ct);
        }

        // one paper after another: what is written is not held
        var output = _scope.Services.GetRequiredService<IDocumentOutput>();
        var files = _scope.Services.GetRequiredService<IFiles>();
        foreach (var paper in work.Papers)
        {
            if (paper.FileId is { } id)
            {
                if (await files.OpenAsync(id, ct) is { } original)
                {
                    await using (original.Content)
                    {
                        await zip.AddPaperAsync(paper.Name, Path.GetExtension(original.FileName), original.Content, ct);
                    }
                }
                else
                {
                    Missing(paper);
                }

                continue;
            }

            try
            {
                using var pdf = new MemoryStream((await output.PdfAsync(paper.DocumentId, ct)).Content, writable: false);
                await zip.AddPaperAsync(paper.Name, ".pdf", pdf, ct);
                if (paper.HasXml)
                {
                    using var xml = new MemoryStream((await output.XmlAsync(paper.DocumentId, ct)).Content, writable: false);
                    await zip.AddPaperAsync(paper.Name, ".xml", xml, ct);
                }
            }
            catch (BizException error) when (error.Code is "not_found" or "no_einvoice")
            {
                Missing(paper);
            }
        }

        work.LeftOut.AddRange(work.WithoutPaper.Select(d => new DatevLeftOut("paper", d.Id, d.Number, d.Date, d.Text, d.Total, d.Currency)));
        if (work.LeftOut.Count > 0)
        {
            await zip.AddListAsync(
                _scope.T("tax.Datev.File.LeftOut") + ".csv",
                [_scope.T("tax.Datev.Column.Reason"), _scope.T("tax.Column.Document"), _scope.T("tax.Column.Date"), _scope.T("tax.Column.Partner"), _scope.T("tax.Datev.Column.Amount"), _scope.T("tax.Datev.Column.Currency"),
                    _scope.T("tax.Datev.Column.Debit"), _scope.T("tax.Datev.Column.Credit")],
                work.LeftOut.Select(l => (IReadOnlyList<string?>)
                    [_scope.T("tax.Datev.LeftOut." + l.Code), l.Number, l.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), l.Partner, l.Amount.ToString("0.00", CultureInfo.InvariantCulture), l.Currency, l.Debit, l.Credit]),
                ct);
        }

        var content = await zip.FinishAsync(ct);
        return await files.SaveMadeAsync(new FileUpload(name, content.Length, content), Purpose, ct);

        // gone since it was looked for
        void Missing(DatevPaper paper) => work.WithoutPaper.Add(work.Documents.First(d => d.Id == paper.DocumentId));
    }

    // ------------------------------------------------------------------------------------------------------------- the preview

    private async Task<DatevPreviewDto> PreviewOfAsync(Work work, CancellationToken ct)
    {
        var name = await _settings.NamerAsync(ct);
        var gaps = work.Gaps.GroupBy(g => (g.Code, g.Slot)).OrderBy(g => g.Key.Code).ThenBy(g => g.Key.Slot?.Purpose).Select(g =>
        {
            var records = g.DistinctBy(x => x.RecordId).ToList();
            var text = g.Key.Slot is { } slot ? _scope.T("tax.Datev.Gap." + g.Key.Code, name(slot)) : _scope.T("tax.Datev.Gap." + g.Key.Code);
            return new DatevGapDto(g.Key.Code, text, g.Key.Slot?.Key, g.Key.Code is DatevGapCode.ConsultantMissing or DatevGapCode.ClientMissing or DatevGapCode.RangeFull ? 0 : records.Count, Some(records.Select(r => r.Number)));
        }).ToList();
        return new DatevPreviewDto
        {
            From = work.From,
            To = work.To,
            Currency = work.Currency,
            Sources = work.Counts,
            Bookings = work.Bookings.Count,
            Exported = work.Exported,
            Gaps = gaps,
            LeftOut =
            [
                .. work.LeftOut.GroupBy(l => l.Code).Select(g => new DatevLeftOutDto(
                    g.Key, _scope.T("tax.Datev.LeftOut." + g.Key), g.Count(), g.DistinctBy(l => l.Currency).Count() == 1 && g.First().Currency == work.Currency ? g.Sum(l => l.Amount) : null, Some(g.Select(l => l.Number)))),
            ],
            Notices = await NoticesAsync(work, ct),
            CanExport = gaps.Count == 0 && work.Bookings.Count > 0,
        };
    }

    private async Task<IReadOnlyList<DatevNoticeDto>> NoticesAsync(Work work, CancellationToken ct)
    {
        List<DatevNoticeDto> notices = [];
        void Add(string code, IReadOnlyCollection<string?> numbers, params object[] args)
        {
            if (numbers.Count > 0)
            {
                notices.Add(new DatevNoticeDto(code, _scope.T("tax.Datev.Notice." + code, args), numbers.Count, Some(numbers)));
            }
        }

        // only the accounts this export really uses
        var used = work.Bookings.SelectMany(b => new[] { b.Account, b.Contra }).ToHashSet(StringComparer.Ordinal);
        if (work.Book.Accounts.Where(a => !a.Confirmed && used.Contains(a.Account)).Select(a => a.Account).Distinct().Count() is > 0 and var unconfirmed)
        {
            notices.Add(new DatevNoticeDto("accounts_to_check", _scope.T("tax.Datev.Notice.accounts_to_check"), unconfirmed, []));
        }

        Add("tax_differs", [.. work.Documents.Where(d => work.Book.Plan.TaxDifferences(d.Amounts, d.InputTax).Count > 0).Select(d => d.Number)]);

        Add("paper", [.. work.WithoutPaper.Select(d => d.Number)]);

        static bool Elsewhere(DateOnly date, DateOnly taxDay) => (date.Year, date.Month) != (taxDay.Year, taxDay.Month);
        var taken = work.Documents.Select(d => d.Id).ToHashSet();
        Add("tax_day",
        [
            .. work.Known.Invoices.Where(i => taken.Contains(i.Invoice.AppId) && Elsewhere(i.Invoice.InvoiceDate, i.TaxDay)).Select(i => i.Invoice.Number),
            .. work.Known.Purchases.Where(p => taken.Contains(p.Id) && Elsewhere(p.InvoiceDate, p.TaxDay)).Select(p => p.Number),
        ]);

        // something that came after the export of its month
        if (await _scope.Db.DatevExport.OrderBy(e => e.From).Select(e => (DateOnly?)e.From).FirstOrDefaultAsync(ct) is { } first && first < work.From)
        {
            var since = work.From.AddMonths(-MonthsBack);
            var earlier = await ReadAsync(first > since ? first : since, work.From.AddDays(-1), work.Sources, ct);
            var parties = new PartyBook(_scope, work.Book, keep: false);
            await parties.LoadAsync(ct);
            var judge = await DatevJudge.CreateAsync(_scope, work.Book, parties, earlier, again: false, ct);
            var decisions = judge.Decide().ToList();
            Add("earlier", [.. decisions.Where(r => r.IsWaiting).Select(r => r.Number)]);
            Add("earlier_by_hand", await ByHandAsync(decisions, earlier, ct));
        }

        return notices;
    }

    /// <summary>
    /// What of earlier months no file ever named although somebody has to book it by hand: a document whose tax does not fit its rate, and what belongs from one personal account to another. An export
    /// notes the latter; the document is not exported, so it counts as named when it was there before an export of its day.
    /// </summary>
    private async Task<IReadOnlyCollection<string?>> ByHandAsync(IReadOnlyList<DatevDecision> decisions, DatevRecords earlier, CancellationToken ct)
    {
        List<string?> numbers = [.. decisions.SelectMany(d => d.LeftOut).Where(l => l.Code == DatevLeftOut.Transfer).Select(l => l.Number)];
        var documents = decisions.Where(d => d.Source is DatevSource.Invoices or DatevSource.SupplierInvoices).SelectMany(d => d.LeftOut.Where(l => l.Code == DatevLeftOut.Tax).Select(l => (d.Source, LeftOut: l))).ToList();
        if (documents.Count == 0)
        {
            return numbers;
        }

        var since = earlier.Purchases.ToDictionary(p => p.Id, p => p.ApprovedAt);
        if (documents.Where(d => d.Source == DatevSource.Invoices).Select(d => d.LeftOut.RecordId).ToList() is { Count: > 0 } invoices)
        {
            foreach (var invoice in await _scope.Documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote], Ids: invoices), ct))
            {
                since[invoice.Id] = invoice.IssuedAt;
            }
        }

        var oldest = documents.Min(d => d.LeftOut.Date);
        var exports = await _scope.Db.DatevExport.AsNoTracking().Where(e => e.To >= oldest).ToListAsync(ct);
        numbers.AddRange(documents.Where(d => !exports.Any(e => e.From <= d.LeftOut.Date && e.To >= d.LeftOut.Date && SourcesOf(e).Contains(d.Source) && since.GetValueOrDefault(d.LeftOut.RecordId) < e.CreatedAt))
            .Select(d => d.LeftOut.Number));
        return numbers;
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task<(DateOnly From, DateOnly To, IReadOnlyList<DatevSource> Sources)> CheckAsync(DatevRange range, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(range);
        DemandExport();
        if (range.From.Year is < 2000 or > 2999 || range.To < range.From || range.To >= range.From.AddYears(1))
        {
            throw new BizException("range_invalid", "tax.Datev.Error.Period") { Field = nameof(DatevRange.To) };
        }

        var allowed = await SourcesAsync(ct);
        if (range.Sources is null)
        {
            return (range.From, range.To, allowed);
        }

        DemandSources(range.Sources);
        IReadOnlyList<DatevSource> chosen = [.. allowed.Where(range.Sources.Contains)];
        return chosen.Count > 0 ? (range.From, range.To, chosen) : throw new BizException("sources_missing", "tax.Datev.Error.Sources") { Field = nameof(DatevRange.Sources) };
    }

    /// <summary>Exporting comes on top of seeing the taxes, as everywhere in the module.</summary>
    private void DemandExport()
    {
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Export);
    }

    private void DemandSources(IEnumerable<DatevSource> sources)
    {
        foreach (var source in sources)
        {
            // a payment names the documents it pays; payments to suppliers are a matter of their invoices alone
            _scope.Demand(source is DatevSource.Invoices or DatevSource.Payments ? ReadInvoices : PurchasingRights.InvoicesRead);
            if (source == DatevSource.Payments)
            {
                _scope.Demand(ReadPayments);
            }
        }
    }

    private static IReadOnlyList<string> Some(IEnumerable<string?> numbers) => [.. numbers.OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Take(Examples)];

    private static IReadOnlyList<DatevSource> SourcesOf(DatevExport row) => [.. row.Sources.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<DatevSource>)];

    private static DatevExportDto Dto(DatevExport row) => new()
    {
        Id = row.AppId, From = row.From, To = row.To, Sources = SourcesOf(row), Bookings = row.Bookings, Records = row.Records, FileName = row.FileName, Size = row.Size, Sha256 = row.Sha256,
        CreatedAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc), CreatedBy = row.CreatedByName,
    };
}
