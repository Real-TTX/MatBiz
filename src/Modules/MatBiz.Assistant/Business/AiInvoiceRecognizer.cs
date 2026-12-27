using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Purchasing;
using Microsoft.Extensions.Logging;

namespace MatBiz.Assistant.Business;

/// <summary>
/// Reads an incoming invoice without data with the language model (C-06), after InvoiceMesh and only for files purchasing found no data in. While the module is
/// off, nothing is connected, the company switched it off, or nobody asks (background work), it is not there (null); a service that gives no answer is
/// <see cref="RecognizedInvoice.Failed"/>, and an answer of no use is nothing read. What it says is never exact.
/// </summary>
internal sealed class AiInvoiceRecognizer(AssistantAccess access, AssistantService assistant, ILogger<AiInvoiceRecognizer> logger) : IInvoiceRecognizer
{
    public int Order => 20;

    public async Task<RecognizedInvoice?> RecognizeAsync(RecognizerFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!AssistantService.Reads(file.ContentType) || !await access.IsAvailableAsync(AssistantModule.DocumentsKey, ct))
        {
            return null;
        }

        try
        {
            return await assistant.ReadInvoiceAsync(file, ct) is { } proposal ? new RecognizedInvoice { Read = proposal.Invoice } : null;
        }
        catch (BizException ex) when (ex.Code is AssistantErrors.Limit or AssistantErrors.Unreachable or AssistantErrors.Failed)
        {
            logger.LogInformation("An incoming invoice was read without the assistant ({Reason}).", ex.Code);
            return new RecognizedInvoice { Failed = true, FailedKey = ex.TextKey switch { "assistant.Error.Limit" => "assistant.Unread.Limit", "assistant.Error.Busy" => "assistant.Unread.Busy", _ => "assistant.Unread.Failed" } };
        }
    }
}
