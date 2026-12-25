using System.Text.Json;
using MatBiz.Domain.Pos;

namespace MatBiz.Contracts.Pos;

/// <summary>
/// Signs the receipts of a till with a technical security device (the seam for X-05, E-10). The till asks it in the transaction of the sale, before the receipt gets its number and
/// is drawn, and keeps the answer with the sale. The kernel's empty implementation signs nothing: in Germany the till then works for practice only and says so on every receipt.
/// </summary>
public interface IReceiptSigner
{
    /// <summary>Whether the company has a device: without one the till says that it is for practice, where the law asks for a signature.</summary>
    bool Available { get; }

    /// <summary>
    /// Signs <paramref name="receipt"/>. Null: it is not signed, and the receipt is one for practice where the law asks for a signature. An exception ends the sale: nothing is
    /// saved and no number is used. A sale that ends after the answer leaves a signature without a receipt: the implementation answers for that.
    /// </summary>
    Task<ReceiptSignature?> SignAsync(ReceiptToSign receipt, CancellationToken ct = default);
}

/// <summary>What is signed of a receipt.</summary>
public sealed record ReceiptToSign
{
    public required Guid RegisterId { get; init; }

    /// <summary>The short code of the till.</summary>
    public required string RegisterCode { get; init; }

    public required Guid ShiftId { get; init; }

    public TillSaleKind Kind { get; init; }

    /// <summary>The sale a cancellation takes back.</summary>
    public Guid? OriginalId { get; init; }

    /// <summary>When the sale began (UTC).</summary>
    public DateTime StartedAt { get; init; }

    public required string Currency { get; init; }

    /// <summary>What is paid; negative for a cancellation.</summary>
    public decimal Total { get; init; }

    public IReadOnlyList<PosTaxDto> Taxes { get; init; } = [];

    public IReadOnlyList<PosPaymentDto> Payments { get; init; } = [];
}

/// <summary>What a device answered.</summary>
/// <param name="Provider">Which one it was.</param>
/// <param name="Data">Everything to keep of the answer.</param>
/// <param name="PrintLines">What has to stand on the receipt, line by line.</param>
public sealed record ReceiptSignature(string Provider, JsonElement Data, IReadOnlyList<string> PrintLines);
