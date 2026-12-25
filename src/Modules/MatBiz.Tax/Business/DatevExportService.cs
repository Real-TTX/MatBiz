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
        if (await _scope.ReadsAsync(InvoicingDocuments.Invoice, ct))
        {
            sources.Add(DatevSource.Invoices);
        }

        var purchases = await _scope.ReadsAsync(PurchasingDocuments.Invoice, ct);
        if (purchases)
        {
            sources.Add(DatevSource.SupplierInvoices);
        }

        if (_scope.Actor.Has(ReadPayments) && _scope.Services.GetRequiredService<IReceivablesReader>().Available)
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

    /// <summary>A line of what stays out of the file.</summary>
    internal sealed record LeftOut(string Code, Guid RecordId, string? Number, DateOnly Date, string? Partner, decimal Amount, string Currency);

    /// <summary>A paper that belongs to the file.</summary>
    private sealed record Paper(string Name, Guid DocumentId, bool HasXml, Guid? FileId);

    /// <summary>Everything one export is made of.</summary>
    private sealed class Work
    {
        public required DateOnly From { get; init; }

        public required DateOnly To { get; init; }

        public required string Currency { get; init; }

        public required DatevBook Book { get; init; }

        public required IReadOnlyList<DatevSource> Sources { get; init; }

        /// <summary>What the modules gave for the period.</summary>
        public required Records Known { get; init; }

        public List<DatevSourceDto> Counts { get; } = [];

        public List<DatevBooking> Bookings { get; } = [];

        public List<DatevGap> Gaps { get; } = [];

        public List<LeftOut> LeftOut { get; } = [];

        public List<DatevExportItem> Items { get; } = [];

        public List<DatevDocument> Documents { get; } = [];

        public List<Paper> Papers { get; } = [];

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

        var before = await ExportedAsync(known.Ids, ct);
        bool Done(DatevRecordKind kind, Guid id) => before.Contains((kind, id));
        void Note(DatevRecordKind kind, Guid id) => work.Items.Add(new DatevExportItem { Kind = kind, RecordAppId = id, Repeat = Done(kind, id) });
        bool Own(string of) => string.Equals(of, currency, StringComparison.OrdinalIgnoreCase);
        var parties = new PartyBook(_scope, book, keep);
        await parties.LoadAsync(ct);

        if (sources.Contains(DatevSource.Invoices))
        {
            foreach (var invoice in known.Invoices)
            {
                if (!again && Done(DatevRecordKind.Invoice, invoice.Invoice.AppId))
                {
                    work.Exported++;
                    continue;
                }

                if (!Own(invoice.Invoice.Currency))
                {
                    work.LeftOut.Add(new LeftOut("currency", invoice.Invoice.AppId, invoice.Invoice.Number, invoice.Invoice.InvoiceDate, invoice.Invoice.ContactName, invoice.Invoice.Payable, invoice.Invoice.Currency));
                    continue;
                }

                var document = Sale(invoice, book.Setting.TaxDayColumns, parties.Of(invoice.Invoice.ContactAppId, DatevRole.Debtor, invoice.Invoice.ContactName));
                Take(DatevSource.Invoices, document);
                work.Papers.Add(new Paper(DatevText.Reference(document.Number), document.Id, invoice.EInvoiceFormat != EInvoiceFormat.None, null));
                Note(DatevRecordKind.Invoice, document.Id);
            }
        }

        if (sources.Contains(DatevSource.SupplierInvoices))
        {
            foreach (var invoice in known.Purchases)
            {
                if (!again && Done(DatevRecordKind.SupplierInvoice, invoice.Id))
                {
                    work.Exported++;
                    continue;
                }

                if (!Own(invoice.Currency))
                {
                    work.LeftOut.Add(new LeftOut("currency", invoice.Id, invoice.Number, invoice.InvoiceDate, invoice.SupplierName, invoice.Payable, invoice.Currency));
                    continue;
                }

                if (invoice.Prepaid != 0m)
                {
                    work.LeftOut.Add(new LeftOut("prepaid", invoice.Id, invoice.Number, invoice.InvoiceDate, invoice.SupplierName, invoice.Prepaid, invoice.Currency));
                }

                var document = Purchase(invoice, book.Setting.TaxDayColumns, parties.Of(invoice.SupplierId, DatevRole.Creditor, invoice.SupplierName));
                Take(DatevSource.SupplierInvoices, document);
                if (invoice.OriginalFileId is { } original)
                {
                    work.Papers.Add(new Paper(DatevText.Reference(document.Number), document.Id, false, original));
                }
                else if (invoice.CounterOfDate is null)
                {
                    // written by hand; what the company itself takes back never has a paper
                    work.WithoutPaper.Add(document);
                }

                Note(DatevRecordKind.SupplierInvoice, document.Id);
            }
        }

        if (sources.Contains(DatevSource.Payments))
        {
            var destinations = await DestinationsAsync(known, ct);
            foreach (var payment in known.Payments)
            {
                var writesOff = payment.Allocations.Any(a => a.Kind == AllocationKind.WriteOff && a.Amount != 0m);
                var (paid, wrote) = (!again && Done(DatevRecordKind.Payment, payment.Id), !again && Done(DatevRecordKind.WriteOff, payment.Id));
                if (paid && (!writesOff || wrote))
                {
                    work.Exported++;
                    continue;
                }

                var number = payment.Allocations.Select(a => a.DocumentNumber).FirstOrDefault(n => n is not null);
                if (!Own(payment.Currency))
                {
                    if (payment.Amount != 0m)
                    {
                        work.LeftOut.Add(new LeftOut("currency", payment.Id, number, payment.Date, payment.ContactName, payment.Amount, payment.Currency));
                    }

                    continue;
                }

                // what is booked of it decides whether the customer needs a number: an offset alone moves nothing
                var outcome = DatevRules.Payment(Received(payment, destinations, string.Empty), book.Plan);
                var needsParty = outcome.Gaps.Any(g => g.Slot?.Purpose == DatevPurpose.DebtorCollective);
                if (needsParty)
                {
                    outcome = DatevRules.Payment(Received(payment, destinations, parties.Of(payment.ContactAppId, DatevRole.Debtor, payment.ContactName)), book.Plan);
                }

                // a rest that was written off goes out when there is an account for it, maybe later than the payment itself
                outcome = outcome with { Bookings = [.. outcome.Bookings.Where(b => b.Kind == DatevRecordKind.WriteOff ? !wrote : !paid)] };
                foreach (var (purpose, amount) in outcome.LeftOut.Where(l => l.Purpose == DatevPurpose.Fee ? !paid : !wrote))
                {
                    work.LeftOut.Add(new LeftOut(purpose == DatevPurpose.Fee ? "fee" : "write_off", payment.Id, number, payment.Date, payment.ContactName, amount, payment.Currency));
                }

                Book(DatevSource.Payments, outcome, paid ? 0m : payment.Amount);
                // whatever is in the file never goes out again; a fee nothing was booked of waits for its account
                if (!paid && (outcome.Bookings.Any(b => b.Kind == DatevRecordKind.Payment) || outcome.LeftOut.All(l => l.Purpose != DatevPurpose.Fee)))
                {
                    Note(DatevRecordKind.Payment, payment.Id);
                }

                if (writesOff && !wrote && outcome.LeftOut.All(l => l.Purpose != DatevPurpose.WriteOff))
                {
                    Note(DatevRecordKind.WriteOff, payment.Id);
                }
            }
        }

        if (sources.Contains(DatevSource.SupplierPayments))
        {
            foreach (var payment in known.SupplierPayments)
            {
                if (!again && Done(DatevRecordKind.SupplierPayment, payment.Id))
                {
                    work.Exported++;
                    continue;
                }

                if (!Own(payment.Currency))
                {
                    if (payment.Amount != 0m)
                    {
                        work.LeftOut.Add(new LeftOut("currency", payment.Id, payment.InvoiceNumber, payment.Date, payment.SupplierName, payment.Amount, payment.Currency));
                    }

                    continue;
                }

                if (payment.Amount != 0m || payment.CashDiscount != 0m)
                {
                    Book(DatevSource.SupplierPayments, DatevRules.Payment(Paid(payment, parties.Of(payment.SupplierId, DatevRole.Creditor, payment.SupplierName)), book.Plan), payment.Amount);
                }

                Note(DatevRecordKind.SupplierPayment, payment.Id);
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

        void Take(DatevSource source, DatevDocument document)
        {
            work.Documents.Add(document);
            Book(source, DatevRules.Document(document, book.Plan), document.Total);
        }

        void Book(DatevSource source, DatevOutcome outcome, decimal total)
        {
            work.Bookings.AddRange(outcome.Bookings);
            work.Gaps.AddRange(outcome.Gaps);
            if (outcome.Bookings.Count == 0 && outcome.Gaps.Count == 0)
            {
                return;
            }

            work.Records++;
            var at = work.Counts.FindIndex(c => c.Source == source);
            var count = at < 0 ? new DatevSourceDto(source, 0, 0, 0m) : work.Counts[at];
            count = count with { Records = count.Records + 1, Bookings = count.Bookings + outcome.Bookings.Count, Total = count.Total + total };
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

    /// <summary>The records of some days through the contracts of their modules.</summary>
    private sealed record Records(
        IReadOnlyList<IssuedInvoiceDto> Invoices, IReadOnlyList<ApprovedPurchaseInvoiceDto> Purchases, IReadOnlyList<ReceivedPaymentDto> Payments, IReadOnlyList<SupplierPaymentDto> SupplierPayments)
    {
        public IReadOnlyCollection<Guid> Ids =>
            [.. Invoices.Select(i => i.Invoice.AppId).Concat(Purchases.Select(p => p.Id)).Concat(Payments.Select(p => p.Id)).Concat(SupplierPayments.Select(p => p.Id))];
    }

    private async Task<Records> ReadAsync(DateOnly from, DateOnly to, IReadOnlyList<DatevSource> sources, CancellationToken ct)
    {
        var services = _scope.Services;
        return new Records(
            sources.Contains(DatevSource.Invoices) ? await services.GetRequiredService<IInvoiceReader>().IssuedAsync(from, to, InvoiceDateKind.InvoiceDate, ct) : [],
            sources.Contains(DatevSource.SupplierInvoices) ? await services.GetRequiredService<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.Invoice, ct) : [],
            sources.Contains(DatevSource.Payments) ? await services.GetRequiredService<IReceivablesReader>().PaymentsAsync(from, to, ct) : [],
            sources.Contains(DatevSource.SupplierPayments) ? await services.GetRequiredService<IPayablesReader>().PaymentsAsync(from, to, ct) : []);
    }

    private async Task<HashSet<(DatevRecordKind Kind, Guid Id)>> ExportedAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => ids.Count == 0
        ? []
        : [.. (await _scope.Db.DatevExportItem.AsNoTracking().Where(i => !i.Repeat && ids.Contains(i.RecordAppId)).Select(i => new { i.Kind, i.RecordAppId }).ToListAsync(ct)).Select(i => (i.Kind, i.RecordAppId))];

    /// <summary>Where the invoices went whose cash discount belongs into the columns of the EU; the invoice itself may lie in another month.</summary>
    private async Task<Dictionary<Guid, DatevDestination>> DestinationsAsync(Records known, CancellationToken ct)
    {
        var ids = known.Payments.SelectMany(p => p.Allocations).Where(a => a.Taxes.Any(t => t.TaxCase is TaxCaseKeys.IntraEuSupply or TaxCaseKeys.EuService or TaxCaseKeys.Oss)).Select(a => a.DocumentAppId).Distinct().ToList();
        return ids.Count == 0 ? [] : (await _scope.Services.GetRequiredService<IInvoiceReader>().FindAsync(ids, ct)).ToDictionary(i => i.Invoice.AppId, i => new DatevDestination(i.CustomerCountry, i.CustomerVatId));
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

    private static DatevDocument Sale(IssuedInvoiceDto issued, bool taxDay, string party)
    {
        var invoice = issued.Invoice;
        return new DatevDocument
        {
            Id = invoice.AppId, Kind = DatevRecordKind.Invoice, Number = invoice.Number ?? string.Empty, CounterOf = invoice.CounterOfNumber, Date = invoice.InvoiceDate,
            TaxDay = taxDay ? issued.TaxDay : invoice.InvoiceDate, Party = party, Text = invoice.ContactName, Currency = invoice.Currency, Total = invoice.Payable, Rounding = invoice.Rounding, Tax = invoice.Tax,
            Amounts = [.. invoice.Taxes.Select(t => new DatevAmount(t.TaxCase, t.Percent, t.Gross))], Destination = new DatevDestination(issued.CustomerCountry, issued.CustomerVatId),
        };
    }

    private static DatevDocument Purchase(ApprovedPurchaseInvoiceDto invoice, bool taxDay, string party) => new()
    {
        Id = invoice.Id, Kind = DatevRecordKind.SupplierInvoice, Number = invoice.Number ?? string.Empty, CounterOf = invoice.CounterOfNumber, Date = invoice.InvoiceDate,
        TaxDay = taxDay ? invoice.TaxDay : invoice.InvoiceDate, Party = party, Text = string.Join(' ', invoice.ExternalNumber, invoice.SupplierName), Currency = invoice.Currency,

        // what was paid before the invoice came is no part of it: the invoice is owed whole
        Total = invoice.Gross + invoice.Rounding, Rounding = invoice.Rounding, Tax = invoice.Tax,
        Amounts = [.. invoice.Costs.Select(c => new DatevAmount(c.TaxCase, c.Percent, c.Gross, c.CostCategory ?? string.Empty))],
    };

    private static DatevPayment Received(ReceivedPaymentDto payment, Dictionary<Guid, DatevDestination> destinations, string party) => new()
    {
        Id = payment.Id, Kind = DatevRecordKind.Payment, Date = payment.Date, Amount = payment.Amount, Fee = payment.Fee, Method = payment.Method ?? string.Empty, Party = party,
        Text = string.Join(' ', payment.ContactName, payment.Reference), Currency = payment.Currency,
        Lines =
        [
            .. payment.Allocations.Where(a => a.Kind != AllocationKind.Offset).Select(a => new DatevPaymentLine(
                a.Kind switch { AllocationKind.Payment => DatevPaymentPart.Money, AllocationKind.WriteOff => DatevPaymentPart.WriteOff, _ => DatevPaymentPart.Discount },
                a.DocumentNumber, a.Amount, a.Taxes, destinations.GetValueOrDefault(a.DocumentAppId))),
        ],
    };

    private static DatevPayment Paid(SupplierPaymentDto payment, string party) => new()
    {
        Id = payment.Id, Kind = DatevRecordKind.SupplierPayment, Date = payment.Date, Amount = payment.Amount, Method = payment.Method ?? string.Empty, Party = party,
        Text = string.Join(' ', payment.ExternalNumber, payment.SupplierName), Currency = payment.Currency,
        Lines =
        [
            new DatevPaymentLine(DatevPaymentPart.Money, payment.InvoiceNumber, payment.Amount, []),
            new DatevPaymentLine(DatevPaymentPart.Discount, payment.InvoiceNumber, payment.CashDiscount, payment.DiscountTaxes),
        ],
    };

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

        work.LeftOut.AddRange(work.WithoutPaper.Select(d => new LeftOut("paper", d.Id, d.Number, d.Date, d.Text, d.Total, d.Currency)));
        if (work.LeftOut.Count > 0)
        {
            await zip.AddListAsync(
                _scope.T("tax.Datev.File.LeftOut") + ".csv",
                [_scope.T("tax.Datev.Column.Reason"), _scope.T("tax.Column.Document"), _scope.T("tax.Column.Date"), _scope.T("tax.Column.Partner"), _scope.T("tax.Datev.Column.Amount"), _scope.T("tax.Datev.Column.Currency")],
                work.LeftOut.Select(l => (IReadOnlyList<string?>)
                    [_scope.T("tax.Datev.LeftOut." + l.Code), l.Number, l.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), l.Partner, l.Amount.ToString("0.00", CultureInfo.InvariantCulture), l.Currency]),
                ct);
        }

        var content = await zip.FinishAsync(ct);
        return await files.SaveMadeAsync(new FileUpload(name, content.Length, content), Purpose, ct);

        // gone since it was looked for
        void Missing(Paper paper) => work.WithoutPaper.Add(work.Documents.First(d => d.Id == paper.DocumentId));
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

        var profile = await _scope.ProfileAsync(ct);
        var small = (await _scope.CompanyAsync(ct)).SmallBusiness;
        Add("tax_differs", [.. work.Documents.Where(d => !(small && d.Kind == DatevRecordKind.SupplierInvoice) && DatevRules.TaxDifference(d, profile) != 0m).Select(d => d.Number)]);

        Add("paper", [.. work.WithoutPaper.Select(d => d.Number)]);

        // the switch has no date: whoever became a small business (or stopped being one) before exporting an older month sees it at the invoices of that month
        Add("small_business", [.. work.Documents.Where(d => d.Kind == DatevRecordKind.Invoice && d.Amounts.Any(a => small ? a.TaxCase == TaxCaseKeys.Taxable && a.Percent != 0m : a.TaxCase == TaxCaseKeys.SmallBusiness)).Select(d => d.Number)]);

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
            var done = await ExportedAsync(earlier.Ids, ct);
            Add("earlier",
            [
                .. earlier.Invoices.Where(i => i.Invoice.Currency == work.Currency && i.Invoice.Payable != 0m && !done.Contains((DatevRecordKind.Invoice, i.Invoice.AppId))).Select(i => i.Invoice.Number),
                .. earlier.Purchases.Where(p => p.Currency == work.Currency && p.Gross != 0m && !done.Contains((DatevRecordKind.SupplierInvoice, p.Id))).Select(p => p.Number),
                .. earlier.Payments.Where(p => p.Currency == work.Currency && p.Amount != 0m && !done.Contains((DatevRecordKind.Payment, p.Id))).Select(p => p.Allocations.Select(a => a.DocumentNumber).FirstOrDefault()),
                .. earlier.SupplierPayments.Where(p => p.Currency == work.Currency && p.Amount != 0m && !done.Contains((DatevRecordKind.SupplierPayment, p.Id))).Select(p => p.InvoiceNumber),
            ]);
        }

        return notices;
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task<(DateOnly From, DateOnly To, IReadOnlyList<DatevSource> Sources)> CheckAsync(DatevRange range, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(range);
        DemandExport();
        if (range.From.Year < 2000 || range.To < range.From || range.To >= range.From.AddYears(1))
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
            _scope.Demand(source switch { DatevSource.Invoices => ReadInvoices, DatevSource.Payments => ReadPayments, _ => PurchasingRights.InvoicesRead });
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
