using MatBiz.Contracts.Purchasing;
using MatBiz.Rendering.EInvoicing;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>
/// Reads the invoice in a file somebody else made (W-04): the seam of the modules to <see cref="EInvoiceReader"/>, for they do not know the package that reads.
/// It never throws because of the file, and it never takes longer than a person waits.
/// </summary>
public interface IInvoiceFileReader
{
    /// <summary>What <paramref name="content"/> says; null when it is no invoice that can be read (broken, locked, a scan, something else).</summary>
    /// <param name="content">The bytes of the file; its name and what the browser called it say nothing.</param>
    /// <param name="own">VAT ids, accounts and names of the company: a guess never takes them for the supplier's.</param>
    /// <param name="ct">Stops waiting.</param>
    Task<ReadInvoiceDto?> ReadAsync(byte[] content, IReadOnlyList<string> own, CancellationToken ct = default);

    /// <summary>
    /// The text of the first pages of a PDF, line by line, at most 20 000 characters, for whoever reads it another way (C-06); null when there is none (a scan),
    /// when it cannot be read, for a PDF that carries an e-invoice (also a broken one), and for a file that is no PDF. The text is a stranger's.
    /// </summary>
    /// <param name="content">The bytes of the file.</param>
    /// <param name="ct">Stops waiting.</param>
    Task<PdfText?> TextAsync(byte[] content, CancellationToken ct = default);
}

/// <summary>The text of a PDF as far as it is looked at (<see cref="IInvoiceFileReader.TextAsync"/>).</summary>
/// <param name="Text">The lines of the first pages.</param>
/// <param name="IsPartial">The file has more than that: whoever goes by the text says so.</param>
public sealed record PdfText(string Text, bool IsPartial);

/// <summary>
/// <see cref="IInvoiceFileReader"/>. A PDF is read in a process of its own (<see cref="InvoiceReaderProcess"/>), for a harmful one ends the process it is read
/// in; an XML, whose reader has limits on size, depth, elements and attributes, on a thread of its own. Two of each kind at a time, all with a time limit: a PDF that takes long keeps
/// nobody from an XML.
/// </summary>
/// <param name="logger">Hears of files that could not be read, never what is in them.</param>
/// <param name="program">How the process is started; null when the application does not say: then no PDF is read.</param>
internal sealed class InvoiceFileReader(ILogger<InvoiceFileReader> logger, InvoiceReaderProgram? program = null) : IInvoiceFileReader, IDisposable
{
    private const int AtOnce = 2;

    private readonly SemaphoreSlim _processes = new(AtOnce);
    private readonly SemaphoreSlim _threads = new(AtOnce);
    private readonly CancellationTokenSource _ended = new();

    /// <summary>The longest time a file is read, waiting for a place included.</summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(20);

    public Task<ReadInvoiceDto?> ReadAsync(byte[] content, IReadOnlyList<string> own, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(own);
        return LimitedAsync(
            content,
            limited => EInvoiceReader.IsPdf(content) ? PdfAsync(content, (p, c) => InvoiceReaderProcess.ReadAsync(p, content, own, c), limited) : XmlAsync(content, own, limited),
            ct);
    }

    public Task<PdfText?> TextAsync(byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return LimitedAsync(
            content,
            limited => EInvoiceReader.IsPdf(content) ? PdfAsync(content, (p, c) => InvoiceReaderProcess.TextAsync(p, content, c), limited) : Task.FromResult<PdfText?>(null),
            ct);
    }

    private async Task<T?> LimitedAsync<T>(byte[] content, Func<CancellationToken, Task<T?>> read, CancellationToken ct)
        where T : class
    {
        if (content.Length > new EInvoiceReadOptions().MaxBytes)
        {
            return null;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, _ended.Token);
        limit.CancelAfter(Limit);
        try
        {
            return await read(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("A file of {Length} bytes was not read as an invoice within {Seconds} seconds.", content.Length, Limit.TotalSeconds);
            return null;
        }
    }

    /// <summary>The application ends: what is still read ends with it.</summary>
    public void Dispose() => _ended.Cancel();

    private async Task<T?> PdfAsync<T>(byte[] content, Func<InvoiceReaderProgram, CancellationToken, Task<(T? Read, string? Failure)>> ask, CancellationToken ct)
        where T : class
    {
        if (program is null)
        {
            logger.LogWarning("No PDF is read: the application registers no {Program}.", nameof(InvoiceReaderProgram));
            return null;
        }

        await _processes.WaitAsync(ct);
        try
        {
            var (read, failure) = await ask(program, ct);
            if (failure is not null)
            {
                logger.LogWarning("A PDF of {Length} bytes could not be read as an invoice ({Failure}).", content.Length, failure);
            }

            return read;
        }
        finally
        {
            _processes.Release();
        }
    }

    private async Task<ReadInvoiceDto?> XmlAsync(byte[] content, IReadOnlyList<string> own, CancellationToken ct)
    {
        await _threads.WaitAsync(ct);
        return await Run(() => EInvoiceReader.Read(content, new EInvoiceReadOptions { Own = own }, ct)).WaitAsync(ct) is { } read ? Dto(read) : null;
    }

    /// <summary>A thread cannot be ended from outside: it keeps its place until it is through, the caller goes on without what the file says.</summary>
    private Task<ReadInvoice?> Run(Func<ReadInvoice?> read)
    {
        var done = new TaskCompletionSource<ReadInvoice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(read());
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled();
            }
            catch (Exception e)
            {
                logger.LogWarning("A file could not be read as an invoice ({Error}).", e.GetType().Name);
                done.TrySetResult(null);
            }
            finally
            {
                _threads.Release();
            }
        }, InvoiceReaderProcess.StackSize)
        { IsBackground = true, Name = "invoice-reader", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return done.Task;
    }

    internal static ReadInvoiceDto Dto(ReadInvoice read) => new()
    {
        Source = read.Origin switch
        {
            ReadInvoiceOrigin.Xml => InvoiceSources.Xml,
            ReadInvoiceOrigin.PdfXml => InvoiceSources.PdfXml,
            _ => InvoiceSources.Pdf,
        },
        Exact = read.IsExact,
        Syntax = read.Syntax,
        Profile = read.Profile,
        Kind = read.IsCreditNote ? ReadInvoiceKind.CreditNote : ReadInvoiceKind.Invoice,
        Seller = Party(read.Seller),
        Buyer = Party(read.Buyer),
        Number = read.Number,
        InvoiceDate = read.InvoiceDate,
        SupplyDate = read.SupplyDate,
        SupplyDateTo = read.SupplyDateTo,
        DueDate = read.DueDate,
        OrderReference = read.OrderReference,
        PrecedingInvoice = read.PrecedingInvoice,
        Currency = read.Currency,
        Lines =
        [
            .. read.Lines.Select(l => new ReadLineDto
            {
                SellerSku = l.SellerNumber,
                BuyerSku = l.BuyerNumber,
                Barcode = l.Barcode,
                Name = l.Name,
                Description = l.Description,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                PriceQuantity = l.PriceQuantity,
                Adjustment = l.Adjustment,
                Net = l.Net,
                TaxCategory = l.TaxCategory,
                TaxPercent = l.TaxPercent,
                OrderReference = l.OrderReference,
            }),
        ],
        LinesOmitted = read.LinesOmitted,
        Allowances = [.. read.Allowances.Select(a => new ReadAllowanceDto(a.IsCharge, a.Amount, a.Reason, a.TaxCategory, a.TaxPercent))],
        Taxes = [.. read.Taxes.Select(t => new ReadTaxDto(t.Category, t.Percent, t.Net, t.Tax, t.ExemptionReason))],
        Totals = read.Totals is { } sums ? new ReadTotalsDto(sums.Lines, sums.Net, sums.Tax, sums.Gross, sums.Prepaid, sums.Rounding, sums.Payable) : null,
        PaymentTerms = read.PaymentTerms,
        CashDiscountPercent = read.CashDiscountPercent,
        CashDiscountDays = read.CashDiscountDays,
        CashDiscountBase = read.CashDiscountBase,
        IsPartial = read.IsPartial,
        Note = read.Note,
    };

    private static ReadPartyDto? Party(ReadInvoiceParty? party) => party is null ? null : new ReadPartyDto
    {
        Name = party.Name,
        Street = party.Street,
        Street2 = party.Street2,
        PostalCode = party.PostalCode,
        City = party.City,
        Country = party.Country,
        VatId = party.VatId,
        TaxNumber = party.TaxNumber,
        Email = party.Email,
        Iban = party.Iban,
        Bic = party.Bic,
    };
}
