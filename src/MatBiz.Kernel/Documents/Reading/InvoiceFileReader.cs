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
}

/// <summary>
/// <see cref="IInvoiceFileReader"/>: every file on a thread of its own with a time limit, two at a time. A thread cannot be ended from outside, so one that
/// hangs in a file keeps its place until it is through; the caller goes on without what the file says.
/// </summary>
internal sealed class InvoiceFileReader(ILogger<InvoiceFileReader> logger) : IInvoiceFileReader, IDisposable
{
    private const int AtOnce = 2;

    /// <summary>A stack that parsers of nested files do not get to the end of before their own limits hold.</summary>
    private const int StackSize = 16 * 1024 * 1024;

    private readonly SemaphoreSlim _places = new(AtOnce);

    /// <summary>The longest time a file is read, waiting for a place included.</summary>
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(20);

    public async Task<ReadInvoiceDto?> ReadAsync(byte[] content, IReadOnlyList<string> own, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(own);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await _places.WaitAsync(limit.Token);
            var read = await Run(() => EInvoiceReader.Read(content, new EInvoiceReadOptions { Own = own }, limit.Token)).WaitAsync(limit.Token);
            return read is null ? null : Dto(read);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("A file of {Length} bytes was not read as an invoice within {Seconds} seconds.", content.Length, Limit.TotalSeconds);
            return null;
        }
    }

    public void Dispose() => _places.Dispose();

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
                try
                {
                    _places.Release();
                }
                catch (ObjectDisposedException)
                {
                    // the application ended meanwhile
                }
            }
        }, StackSize)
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
