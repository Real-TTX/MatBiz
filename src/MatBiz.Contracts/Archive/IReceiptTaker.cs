using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Archive;

/// <summary>What became of a receipt.</summary>
/// <param name="Record">The draft.</param>
/// <param name="AlreadyThere">Whether the same file had been captured before: then it is that document.</param>
public sealed record TakenReceipt(RecordRef Record, bool AlreadyThere);

/// <summary>
/// Makes a draft of a receipt that was fetched (C-07): the module <c>purchasing</c> captures it as a supplier invoice. While no module that can is on in the company
/// the kernel's empty implementation answers and no page offers it. It works for the one who acts and checks the right itself.
/// </summary>
public interface IReceiptTaker
{
    /// <summary>Whether the one who acts can have a draft made here.</summary>
    bool CanTake { get; }

    /// <summary>Makes the draft from the stored file, or finds the one that file has.</summary>
    /// <param name="fileId">The file in MatBiz.</param>
    /// <param name="facts">What the other side knows of it; a module that reads the file itself does not need it.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>module_off</c>, <c>not_found</c>: the file is gone; what the module says of the file.</exception>
    Task<TakenReceipt> TakeAsync(Guid fileId, ReceiptFactsDto facts, CancellationToken ct = default);
}
