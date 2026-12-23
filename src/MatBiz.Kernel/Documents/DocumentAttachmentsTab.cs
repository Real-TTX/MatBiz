using MatBiz.Contracts.Records;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents;

/// <summary>The tab of the attachments at a document whose type is a kind of record: like every other tab it shows on each page of the document (V-11).</summary>
internal sealed class DocumentAttachmentsTab(IBizHost host, Data.KernelDbContext db, IDocumentTypes types, IAttachments attachments) : IRecordTabs
{
    public string RecordType => DocumentRecord.Type;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var typeId = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == record.Id).Select(d => d.TypeId).FirstOrDefaultAsync(ct);
        if (types.On(host.Actor.CompanyId).FirstOrDefault(t => t.Definition.Id == typeId)?.Definition is not { RecordType: { } kind, PagePath: { } path }
            || !(await attachments.RightsAsync(new RecordRef(kind, record.Id), ct)).CanRead)
        {
            return [];
        }

        var count = await attachments.CountAsync(new RecordRef(kind, record.Id), ct);
        return [new RecordTabDto("doc.attachments", Text.In(host.Actor.Language, "doc.View.Attachments"), "paperclip", path + "/Details?id=" + record.Id + "&tab=attachments", count == 0 ? null : count)];
    }
}
