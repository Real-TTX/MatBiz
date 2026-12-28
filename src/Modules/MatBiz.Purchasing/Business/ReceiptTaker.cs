using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// Makes the draft of an incoming invoice of a receipt fetched from MatPaper (C-07): the way of every file of a supplier
/// (<see cref="IncomingInvoiceService.ImportAsync"/>), which reads it itself; what MatPaper says of it is not believed.
/// </summary>
internal sealed class ReceiptTaker(PurchasingContext context, IncomingInvoiceService invoices) : IReceiptTaker
{
    // a draft is made by whoever may read it too (the editor asks for both)
    public bool CanTake => context.Actor.Has(PurchasingRights.InvoicesWrite) && context.Actor.Has(PurchasingRights.InvoicesRead);

    public async Task<TakenReceipt> TakeAsync(Guid fileId, ReceiptFactsDto facts, CancellationToken ct = default)
    {
        var file = await context.Files.OpenAsync(fileId, ct) ?? throw new BizException("not_found", "archive.Error.FileGone");
        await using var content = file.Content;
        var import = await invoices.ImportAsync(new FileUpload(file.FileName, content.CanSeek ? content.Length : -1, content), null, ct);
        return new TakenReceipt(new RecordRef(import.Document.TypeId, import.Document.Id), import.AlreadyThere);
    }
}
