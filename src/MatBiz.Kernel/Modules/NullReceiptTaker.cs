using MatBiz.Contracts;
using MatBiz.Contracts.Archive;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IReceiptTaker"/> while no module that makes drafts of receipts (<c>purchasing</c>) is on in the company: no page offers it.</summary>
public sealed class NullReceiptTaker : IReceiptTaker
{
    public bool CanTake => false;

    public Task<TakenReceipt> TakeAsync(Guid fileId, ReceiptFactsDto facts, CancellationToken ct = default) =>
        throw new BizException(ArchiveErrors.NoTaker, "archive.Error.NoTaker");
}
