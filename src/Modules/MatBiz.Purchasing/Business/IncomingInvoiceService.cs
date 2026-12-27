using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Files;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The invoices and credit notes of suppliers (W-04): documents of the core (<see cref="PurchasingDocuments.Invoice"/>,
/// <see cref="PurchasingDocuments.CreditNote"/>), which are listed, written and deleted there. Here is what only they have: they come in as a file, are made from
/// an order, are checked, and are approved, refused or taken back. The file stays as it came in.
/// </summary>
public sealed partial class IncomingInvoiceService
{
    /// <summary>What the file of a supplier is stored for (K-15).</summary>
    public const string FilePurpose = "supplier-invoice";

    /// <summary>A deviation is approved only with a reason.</summary>
    public const string ReasonRequired = "reason_required";

    /// <summary>Whoever captured an invoice may not approve it (<see cref="PurchasingModule.FourEyesKey"/>).</summary>
    public const string FourEyes = "four_eyes";

    /// <summary>Nothing of the order came that is not billed.</summary>
    public const string NothingToBill = "nothing_to_bill";

    /// <summary>The largest file that is read, in bytes; the setting of the installation for uploads may be lower.</summary>
    public const long MaxFile = 25 * 1024 * 1024;

    /// <summary>The kinds of files an invoice comes in: XML and PDF are read, a picture is kept.</summary>
    public const string Accept = ".xml,.pdf,.png,.jpg,.jpeg,.tif,.tiff";

    /// <summary>How many lines are looked up among our items; what is beyond stays without one.</summary>
    private const int MostLookups = 200;

    private static readonly FileFamily[] Families = [FileFamily.Xml, FileFamily.Pdf, FileFamily.Png, FileFamily.Jpeg, FileFamily.Tiff];

    private readonly PurchasingContext _context;
    private readonly InvoiceMatching _matching;
    private readonly InvoiceChecks _checks;
    private readonly InvoiceRecognition _recognition;

    internal IncomingInvoiceService(PurchasingContext context, InvoiceMatching matching, InvoiceChecks checks, InvoiceRecognition recognition)
    {
        _context = context;
        _matching = matching;
        _checks = checks;
        _recognition = recognition;
    }

    /// <summary>
    /// Takes in the file of a supplier: it is stored as it is, read as far as it can be, and becomes a draft with what was found, the supplier proposed. A file
    /// nothing can be read of becomes a draft all the same. A file that is here already gives the document it has.
    /// </summary>
    /// <param name="upload">The file.</param>
    /// <param name="id">The id a client chose for the draft; null for a new one.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, at the field <c>file</c>: <c>empty</c>, <c>too_large</c>, <c>type_not_allowed</c>,
    /// <c>type_mismatch</c>: the content is not what the name says.</exception>
    public async Task<InvoiceImportDto> ImportAsync(FileUpload upload, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        _context.Demand(PurchasingRights.InvoicesWrite);
        var content = await BytesAsync(upload, ct);
        var kind = KindOf(content, upload.FileName);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        if (await ExistingAsync(hash, ct) is { } before)
        {
            return before;
        }

        await _context.Documents.RequireFreeIdAsync(id, ct);
        var found = await _recognition.ReadAsync(content, FileNames.Clean(upload.FileName), kind.ContentType, ct);
        var file = await _context.Files.SaveAsync(new FileUpload(upload.FileName, content.LongLength, new MemoryStream(content, writable: false)), FilePurpose, ct);
        if (file.Sha256 != hash)
        {
            throw new InvalidOperationException($"The stored file {file.Id} is not the one that came in.");
        }

        var report = await ReportOfAsync(found, ct);
        var read = found.Read;
        var (supplier, by) = await SupplierOfAsync(read?.Seller, ct);
        var import = new InvoiceImport
        {
            DocumentAppId = id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            FileId = file.Id,
            Hash = hash,
            FileName = file.FileName.Length > InvoiceImport.NameLength ? file.FileName[..InvoiceImport.NameLength] : file.FileName,
            Source = read?.Source ?? InvoiceSources.File,
            SupplierBy = by,
            SupplierId = supplier,
            ReportFileId = report,
            RecognizerSilent = found.Failed,
            RecognizerMessage = found.Failed && found.FailedKey is { Length: <= InvoiceImport.MessageLength } why ? why : null,
            Read = read is null ? null : JsonSerializer.Serialize(read, BizJson.Options),
        };
        _context.Importing = import;
        try
        {
            var document = await DraftAsync(import, read, ct);
            return new InvoiceImportDto(document, false, read, by);
        }
        catch (Exception e) when (e is BizException { Code: SupplierInvoiceHandler.AlreadyImported } or DbUpdateException)
        {
            // the same file came in at the same moment: the other one made the draft
            if (await ExistingAsync(hash, ct) is { } other)
            {
                return other;
            }

            throw;
        }
        finally
        {
            _context.Importing = null;
        }
    }

    /// <summary>Stores the report of a recogniser. It is only a help: one that is no file MatBiz takes, or that the company does not allow, is left out.</summary>
    private async Task<Guid?> ReportOfAsync(RecognizedInvoice found, CancellationToken ct)
    {
        if (found.Report is not { Length: > 0 } report)
        {
            return null;
        }

        try
        {
            var content = report.ToArray();
            return (await _context.Files.SaveAsync(new FileUpload(found.ReportName ?? "report.txt", content.LongLength, new MemoryStream(content, writable: false)), FilePurpose, ct)).Id;
        }
        catch (BizException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes a draft of an invoice over what came of an order and is on no other invoice, with the prices of the order. The person compares it with the paper.
    /// Sent twice with the same <see cref="OrderInvoiceInput.Id"/>, it makes one.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>nothing_to_bill</c>, <c>receipt_unknown</c>: a goods receipt of another order.</exception>
    public async Task<DocumentDto> CreateFromOrderAsync(Guid orderId, OrderInvoiceInput? input = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesWrite);
        input ??= new OrderInvoiceInput();
        if (await MadeAsync(input.Id, ct) is { } before)
        {
            return before;
        }

        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(orderId, ct) is not { TypeId: PurchasingDocuments.Order } order)
        {
            throw new BizException("not_found", "purchasing.Error.OrderNotFound");
        }

        var (takings, open) = await ToBillAsync(order, ct);
        if (input.Receipts.Any(r => takings.All(t => t.DocumentId != r)))
        {
            throw new BizException("receipt_unknown", "purchasing.Error.ReceiptUnknown") { Field = nameof(OrderInvoiceInput.Receipts) };
        }

        var billing = open.Where(o => input.Receipts.Count == 0 || input.Receipts.Contains(o.Taking.DocumentId)).ToList();
        var wanted = billing.Select(o => new SuccessorLineInput(o.Taking.LineId, o.Open)).ToList();
        var sources = billing.Select(o => o.Taking.DocumentId).ToList();
        if (wanted.Count == 0)
        {
            throw new BizException(NothingToBill, "purchasing.Error.NothingToBill");
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [PurchasingDocuments.ReceivedDate] = Day(await _context.TodayAsync(ct)),
        };
        if (!string.IsNullOrWhiteSpace(input.ExternalNumber))
        {
            fields[PurchasingDocuments.ExternalNumber] = JsonSerializer.SerializeToElement(input.ExternalNumber.Trim());
        }

        if (order.Number is { } number)
        {
            fields[PurchasingDocuments.OrderReference] = JsonSerializer.SerializeToElement(number);
        }

        try
        {
            return await _context.Documents.CreateSuccessorAsync(
                new SuccessorInput(PurchasingDocuments.Invoice, [.. sources.Distinct()], wanted, input.Id, Fields: fields, DocumentDate: input.InvoiceDate), ct);
        }
        catch (Exception e) when (input.Id is not null && e is BizException or DbUpdateException)
        {
            // the same form came in at the same moment: the other one made the draft
            if (await MadeAsync(input.Id, ct) is { } other)
            {
                return other;
            }

            throw;
        }
    }

    /// <summary>The invoice the one who acts already made under the id a client chose; null for none.</summary>
    private async Task<DocumentDto?> MadeAsync(Guid? id, CancellationToken ct)
    {
        if (id is not { } chosen)
        {
            return null;
        }

        using var read = _context.With(PurchasingRights.InvoicesRead);
        return await FindAsync(chosen, ct) is { TypeId: PurchasingDocuments.Invoice } made && made.CreatedBy == _context.Actor.PersonId ? made : null;
    }

    /// <summary>The goods receipts of an order with something no invoice has yet, drafts counted; null for no such order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<OrderToBillDto?> ToBillAsync(Guid orderId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesWrite);
        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(orderId, ct) is not { TypeId: PurchasingDocuments.Order } order)
        {
            return null;
        }

        var receipts = new List<ReceiptToBillDto>();
        foreach (var receipt in (await ToBillAsync(order, ct)).Open.GroupBy(o => o.Taking.DocumentId))
        {
            var stored = await _context.Documents.GetAsync(receipt.Key, ct);
            var first = receipt.First().Taking;
            receipts.Add(new ReceiptToBillDto(receipt.Key, first.Number, first.Day, stored is null ? null : PurchaseReader.TextOf(stored.Fields, PurchasingDocuments.DeliveryNote), receipt.Count()));
        }

        return new OrderToBillDto(order.Id, order.Number, order.Contact?.Name, receipts);
    }

    /// <summary>The order of a goods receipt with something no invoice has yet; null when all of it is billed, and for no such receipt.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<Guid?> OrderToBillAsync(Guid receiptId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesWrite);
        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(receiptId, ct) is not { TypeId: PurchasingDocuments.Receipt, Phase: DocumentPhase.Issued } receipt)
        {
            return null;
        }

        foreach (var order in (await _context.Documents.ChainAsync(receipt.Id, ct)).Predecessors.Where(d => d.TypeId == PurchasingDocuments.Order))
        {
            if (await ToBillAsync(order.Id, ct) is { } bill && bill.Receipts.Any(r => r.ReceiptId == receiptId))
            {
                return order.Id;
            }
        }

        return null;
    }

    /// <summary>How much of each line of an order came and is billed by approved invoices; null for no such order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<OrderLineBilledDto>?> BilledAsync(Guid orderId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        _context.Demand(PurchasingRights.Read);
        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(orderId, ct) is not { TypeId: PurchasingDocuments.Order } order)
        {
            return null;
        }

        var lines = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        List<Guid> ids = [.. lines.Select(l => l.Id)];
        var came = (await _context.Documents.TakingsAsync(ids, PurchasingDocuments.Receipt, ct)).GroupBy(t => t.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));
        var billed = await InvoiceMatching.BilledAsync(_context.Db, ids, null, ct);
        return [.. lines.Select(l => new OrderLineBilledDto(l.Id, l.ItemNumber, l.Name, l.Unit, l.Quantity, came.GetValueOrDefault(l.Id), billed.GetValueOrDefault(l.Id)))];
    }

    /// <summary>What came of the lines of an order, and what of each goods receipt no invoice has: the oldest goods are billed first.</summary>
    private async Task<(IReadOnlyList<DocumentTaking> All, IReadOnlyList<(DocumentTaking Taking, decimal Open)> Open)> ToBillAsync(DocumentDto order, CancellationToken ct)
    {
        var lines = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Id).ToList();
        var takings = await _context.Documents.TakingsAsync(lines, PurchasingDocuments.Receipt, ct);
        var billed = await InvoiceMatching.BilledAsync(_context.Db, lines, null, ct);
        foreach (var (line, quantity) in await DraftedAsync(lines, ct))
        {
            billed[line] = billed.GetValueOrDefault(line) + quantity;
        }

        var open = new List<(DocumentTaking, decimal)>();
        foreach (var taking in takings.Where(t => t.Quantity > 0m))
        {
            var before = Math.Clamp(billed.GetValueOrDefault(taking.SourceLineId), 0m, taking.Quantity);
            billed[taking.SourceLineId] = billed.GetValueOrDefault(taking.SourceLineId) - before;
            if (taking.Quantity > before)
            {
                open.Add((taking, taking.Quantity - before));
            }
        }

        return (takings, open);
    }

    /// <summary>What is to be said of an invoice: of a draft as it is now, of an approved one as it was then. Null for no such document.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<InvoiceChecksDto?> ChecksAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        if (await FindAsync(id, ct) is not { } document)
        {
            return null;
        }

        var report = await _context.Db.InvoiceImport.AsNoTracking().Where(i => i.DocumentAppId == id).Select(i => i.ReportFileId).FirstOrDefaultAsync(ct);
        if (document.Phase != DocumentPhase.Draft)
        {
            var stored = await _context.Db.InvoiceCheck.AsNoTracking().Where(c => c.InvoiceAppId == id).OrderBy(c => c.Position).ToListAsync(ct);
            return new InvoiceChecksDto
            {
                InvoiceId = id,
                Checks = [.. stored.Select(c => new InvoiceCheckDto(c.Code, c.Severity, c.Detail, c.LineId, c.OtherAppId))],
                NeedsReason = false,
                Reason = await _context.Db.SupplierInvoice.AsNoTracking().Where(i => i.DocumentAppId == id).Select(i => i.ApprovalReason).FirstOrDefaultAsync(ct),
                ReportFileId = report,
            };
        }

        IReadOnlyList<ComparedLine> compared = document.Kind == DocumentKind.Regular
            ? await _matching.CompareAsync(document, _context.Db, await SupplierInvoiceHandler.RowsAsync(_context.Db, id, ct), ct)
            : [];
        var checks = await _checks.OfAsync(document, document.Problems, compared, _context.Db, ct);
        return new InvoiceChecksDto
        {
            InvoiceId = id,
            Checks = checks,
            NeedsReason = checks.Any(c => c.Severity == InvoiceCheckSeverity.Deviation),
            CanApprove = _context.Actor.Has(PurchasingRights.InvoicesApprove) && checks.All(c => c.Severity != InvoiceCheckSeverity.Blocking) && !IsOwn(document),
            ReportFileId = report,
        };
    }

    /// <summary>Whether the one who acts captured <paramref name="document"/> and may therefore not approve it (<see cref="PurchasingModule.FourEyesKey"/>).</summary>
    public bool IsOwn(DocumentDto document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _context.Settings.GetBool(PurchasingModule.FourEyesKey) && document.Kind == DocumentKind.Regular && document.CreatedBy == _context.Actor.PersonId;
    }

    /// <summary>The file an invoice came in with, byte for byte; null for one without (or no such document). The caller disposes the content.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<FileContent?> OriginalAsync(Guid id, CancellationToken ct = default) => await FileAsync(id, i => i.FileId, ct);

    /// <summary>The report of the recogniser that read the file; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<FileContent?> ReportAsync(Guid id, CancellationToken ct = default) => await FileAsync(id, i => i.ReportFileId, ct);

    /// <summary>
    /// Approves a draft: it gets our number and is fixed (<see cref="PurchasingEvents.InvoiceApproved"/>).
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>document_problems</c>, <c>reason_required</c>, <c>four_eyes</c>, <c>duplicate</c>.</exception>
    public Task<DocumentDto> ApproveAsync(Guid id, string? reason = null, long? revision = null, CancellationToken ct = default) =>
        TakeAsync(id, PurchaseInvoiceActions.Approve, reason, revision, ct);

    /// <summary>Refuses a draft; the data and the file stay.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>: no reason.</exception>
    public Task<DocumentDto> RejectAsync(Guid id, string? reason, long? revision = null, CancellationToken ct = default) =>
        TakeAsync(id, PurchaseInvoiceActions.Reject, reason, revision, ct);

    /// <summary>Takes an approved invoice back with a document over everything that is not taken back yet.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>counter_drafts</c>, <c>required</c>: no reason.</exception>
    public Task<DocumentDto> CancelAsync(Guid id, string? reason, long? revision = null, CancellationToken ct = default) =>
        TakeAsync(id, PurchaseInvoiceActions.Cancel, reason, revision, ct);

    private async Task<DocumentDto> TakeAsync(Guid id, string action, string? reason, long? revision, CancellationToken ct)
    {
        _context.Demand(PurchasingRights.InvoicesApprove);
        _ = await FindAsync(id, ct) ?? throw NotFound();
        return await _context.Documents.TransitionAsync(id, action, revision, reason, ct);
    }

    private async Task<DocumentDto?> FindAsync(Guid id, CancellationToken ct) =>
        await _context.Documents.GetAsync(id, ct) is { } document && SupplierInvoiceTypes.Is(document.TypeId) ? document : null;

    private async Task<FileContent?> FileAsync(Guid id, Func<InvoiceImport, Guid?> file, CancellationToken ct)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return await FindAsync(id, ct) is not null
            && await _context.Db.InvoiceImport.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == id, ct) is { } import
            && file(import) is { } found
                ? await _context.Files.OpenAsync(found, ct)
                : null;
    }

    /// <summary>The document a file of this content has already; one whose document is gone may come in again.</summary>
    private async Task<InvoiceImportDto?> ExistingAsync(string hash, CancellationToken ct)
    {
        if (await _context.Db.InvoiceImport.FirstOrDefaultAsync(i => i.Hash == hash && !i.Released, ct) is not { } import)
        {
            return null;
        }

        if (await FindAsync(import.DocumentAppId, ct) is { Phase: not DocumentPhase.Cancelled } document)
        {
            return new InvoiceImportDto(document, true, import.ReadInvoice(), import.SupplierBy);
        }

        // deleted a moment ago: the event that says so is still on its way
        import.Released = true;
        await _context.Db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<DocumentDto> DraftAsync(InvoiceImport import, ReadInvoiceDto? read, CancellationToken ct)
    {
        // a new order of a supplier starts with our terms, its invoice with its own; what the profile of the supplier says is read whatever the person may read
        using var rights = _context.ReadOrders();
        var type = InvoiceMapping.TypeOf(read);
        var bare = await _context.Editor.NewAsync(type, new DocumentDefaults(PriceMode.Net, null, null, null), ct) with { Id = import.DocumentAppId };
        if (import.SupplierId is { } supplier)
        {
            bare = await _context.Editor.ApplyContactAsync(type, bare, supplier, null, ct);
        }

        // beside what the file brought: the mark of the days agreed with the supplier, so that another one can replace them
        var fields = FieldsOf(import, read, await _context.TodayAsync(ct));
        if (bare.Fields?.TryGetValue(PurchasingDocuments.TermsFrom, out var terms) == true)
        {
            fields[PurchasingDocuments.TermsFrom] = terms;
        }

        bare = bare with { Fields = fields };
        if (read is null)
        {
            return await _context.Documents.CreateAsync(type, bare, ct);
        }

        var company = await _context.CompanyAsync(ct);
        var profile = await _context.Taxes.ForCompanyAsync(ct);
        try
        {
            var full = InvoiceMapping.Onto(bare, read, profile, company.SmallBusiness, await ItemsAsync(read, import.SupplierId, ct), _context.Actor.Language);
            return await _context.Documents.CreateAsync(type, full, ct);
        }
        catch (Exception e) when (e is OverflowException
            || (e is BizException { Code: not SupplierInvoiceHandler.AlreadyImported and not "forbidden" and not "module_off" and not "no_company" }))
        {
            // the file says something no document can hold (a price of a hundred digits): the person has the file and a draft to write it into
            return await _context.Documents.CreateAsync(type, bare, ct);
        }
    }

    private static Dictionary<string, JsonElement> FieldsOf(InvoiceImport import, ReadInvoiceDto? read, DateOnly today)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [PurchasingDocuments.ReceivedDate] = Day(today),
            [PurchasingDocuments.SourceFormat] = JsonSerializer.SerializeToElement(import.Source),
            [PurchasingDocuments.OriginalFileId] = JsonSerializer.SerializeToElement(import.FileId.ToString()),
            [PurchasingDocuments.OriginalHash] = JsonSerializer.SerializeToElement(import.Hash),
        };
        void Set(string key, string? value, int length)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                var clean = value.Trim();
                fields[key] = JsonSerializer.SerializeToElement(clean.Length > length ? clean[..length] : clean);
            }
        }

        Set(PurchasingDocuments.ExternalNumber, read?.Number, SupplierInvoice.NumberLength);
        Set(PurchasingDocuments.OrderReference, read?.OrderReference ?? read?.Lines.Select(l => l.OrderReference).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)), SupplierInvoice.NumberLength);
        Set(PurchasingDocuments.InvoiceReference, read?.PrecedingInvoice, SupplierInvoice.NumberLength);
        Set(PurchasingDocuments.Iban, read?.Seller?.Iban, 50);
        return fields;
    }

    /// <summary>
    /// The contact the seller of a paper is: by its VAT id, else its IBAN, else its name; of several the suppliers first, and only one that is certain among
    /// them. An account or a name never decides against a VAT id that says somebody else. Nobody is created.
    /// </summary>
    private async Task<(Guid? Supplier, string? By)> SupplierOfAsync(ReadPartyDto? seller, CancellationToken ct)
    {
        if (seller is null)
        {
            return (null, null);
        }

        var matches = await _context.Contacts.MatchAsync(seller.VatId, seller.Iban, seller.Name, ct);
        foreach (var by in new[] { ContactMatch.ByVatId, ContactMatch.ByIban, ContactMatch.ByName })
        {
            var same = matches.Where(m => m.By == by).Select(m => m.Contact).ToList();
            if (same.Where(c => c.IsSupplier).ToList() is { Count: > 0 } suppliers)
            {
                same = suppliers;
            }

            if (same.Count > 1 || by == ContactMatch.ByName)
            {
                // one of several by its name; a name that only contains the other one ("Müller", "Müller & Sohn") is another company
                same = [.. same.Where(c => string.Equals(c.Name.Trim(), seller.Name?.Trim(), StringComparison.OrdinalIgnoreCase))];
            }

            if (same is [var only] && (by == ContactMatch.ByVatId || !await IsOtherAsync(only.AppId, seller, ct)))
            {
                return (only.AppId, by);
            }
        }

        return (null, null);
    }

    /// <summary>Whether the paper and the contact both have a VAT id, and not the same one.</summary>
    private async Task<bool> IsOtherAsync(Guid contact, ReadPartyDto seller, CancellationToken ct) =>
        VatId.IsPlausible(seller.VatId) && (await _context.Contacts.SnapshotAsync(contact, null, ct))?.VatId is { } known
        && VatId.Normalize(known).Length > 0 && !VatId.Same(known, seller.VatId);

    /// <summary>Our items of the lines of a paper: by the supplier's number in its conditions, by the barcode, by our own number, by what was ordered.</summary>
    private async Task<IReadOnlyDictionary<int, PaperItem>> ItemsAsync(ReadInvoiceDto read, Guid? supplier, CancellationToken ct)
    {
        var items = new Dictionary<int, PaperItem>();
        if (!_context.Items.Available || read.Lines.Count == 0)
        {
            return items;
        }

        var numbers = read.Lines.Select(l => l.SellerSku?.Trim()).OfType<string>().Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var known = supplier is null || numbers.Count == 0
            ? []
            : (await _context.Db.SupplierCondition.AsNoTracking()
                .Where(c => c.SupplierId == supplier && c.SupplierSku != null && numbers.Contains(c.SupplierSku))
                .Select(c => new { c.SupplierSku, c.ItemId })
                .ToListAsync(ct)).GroupBy(c => c.SupplierSku!, StringComparer.Ordinal).Where(g => g.Select(c => c.ItemId).Distinct().Count() == 1).ToDictionary(g => g.Key, g => g.First().ItemId, StringComparer.Ordinal);
        var refs = (await _context.Items.FindManyAsync([.. known.Values.Distinct()], ct)).ToDictionary(i => i.AppId, i => i.Number);
        var asked = new Dictionary<string, PaperItem?>(StringComparer.Ordinal);
        for (var i = 0; i < read.Lines.Count; i++)
        {
            var line = read.Lines[i];
            if (line.SellerSku?.Trim() is { } sku && known.TryGetValue(sku, out var item) && refs.TryGetValue(item, out var number))
            {
                items[i] = new PaperItem(item, number);
                continue;
            }

            foreach (var key in new[] { line.Barcode, line.BuyerSku }.Select(k => k?.Trim()).OfType<string>().Where(k => k.Length > 0))
            {
                if (!asked.TryGetValue(key, out var found) && asked.Count < MostLookups)
                {
                    found = (await _context.Items.SearchAsync(key, 5, ct: ct)).Where(r => r.Number == key || r.Gtin == key).ToList() is [var only] ? new PaperItem(only.AppId, only.Number) : null;
                    asked[key] = found;
                }

                if (found is not null)
                {
                    items[i] = found;
                    break;
                }
            }
        }

        if (supplier is { } from)
        {
            var ordered = await _matching.ItemsOfOrdersAsync(read, from, items.Keys, ct);
            var there = (await _context.Items.FindManyAsync([.. ordered.Values.Distinct()], ct)).ToDictionary(i => i.AppId, i => i.Number);
            foreach (var (place, id) in ordered.Where(o => there.ContainsKey(o.Value)))
            {
                items[place] = new PaperItem(id, there[id]);
            }
        }

        return items;
    }

    /// <summary>What drafts of invoices bill of lines of an order.</summary>
    private async Task<Dictionary<Guid, decimal>> DraftedAsync(IReadOnlyList<Guid> orderLines, CancellationToken ct)
    {
        var ids = orderLines.Select(l => (Guid?)l).ToList();
        var rows = await _context.Db.InvoiceLineMatch.AsNoTracking().Where(m => !m.Approved && ids.Contains(m.OrderLineId)).ToListAsync(ct);
        var drafted = new Dictionary<Guid, decimal>();
        foreach (var invoice in rows.GroupBy(r => r.InvoiceAppId))
        {
            if (await _context.Documents.GetAsync(invoice.Key, ct) is not { Phase: DocumentPhase.Draft } draft)
            {
                continue;
            }

            foreach (var row in invoice)
            {
                drafted[row.OrderLineId!.Value] = drafted.GetValueOrDefault(row.OrderLineId.Value) + Math.Max(0m, draft.Lines.FirstOrDefault(l => l.Id == row.InvoiceLineId)?.Quantity ?? 0m);
            }
        }

        return drafted;
    }

    private static async Task<byte[]> BytesAsync(FileUpload upload, CancellationToken ct)
    {
        if (upload.Content is null || upload.Length == 0)
        {
            throw new BizException("empty", "files.Error.Empty") { Field = "file" };
        }

        // the length the sender names is only a hint: what comes is counted
        using var buffer = new MemoryStream(upload.Length is > 0 and <= MaxFile ? (int)upload.Length : 0);
        var block = new byte[81920];
        int count;
        while ((count = await upload.Content.ReadAsync(block, ct)) > 0)
        {
            if (buffer.Length + count > MaxFile)
            {
                throw new BizException("too_large", "files.Error.TooLarge", MaxFile / 1024 / 1024) { Field = "file" };
            }

            buffer.Write(block, 0, count);
        }

        return buffer.Length == 0 ? throw new BizException("empty", "files.Error.Empty") { Field = "file" } : buffer.ToArray();
    }

    /// <summary>What the content is; the name only has to agree with it.</summary>
    private static FileKind KindOf(byte[] content, string? fileName)
    {
        var name = FileNames.Clean(fileName);
        var detection = FileTypes.Detect(content.AsSpan(0, Math.Min(content.Length, FileTypes.HeadLength)), name);
        return detection.Kind is { } kind && Families.Contains(kind.Family)
            ? kind
            : throw (detection.Refusal == FileRefusal.Mismatch
                ? new BizException("type_mismatch", "files.Error.Mismatch", FileTypes.ExtensionOf(name)) { Field = "file" }
                : new BizException("type_not_allowed", "purchasing.Error.FileType") { Field = "file" });
    }

    private static JsonElement Day(DateOnly day) => JsonSerializer.SerializeToElement(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

    internal static BizException NotFound() => new("not_found", "purchasing.Error.InvoiceNotFound");
}
