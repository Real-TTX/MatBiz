using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>The registration of the sending and sharing of documents (V-11).</summary>
internal static class DispatchServices
{
    private const string Group = "doc.Setting.Group.Dispatch";

    /// <summary>
    /// <see cref="DocumentDispatchService"/>, <see cref="DocumentShareService"/>, the events <c>kernel.document.sent</c> and <c>.shared</c>, the settings, the buttons
    /// and the tab at every document, and the list of all shares.
    /// </summary>
    public static void AddDocumentDispatch(IServiceCollection services)
    {
        // documents of every module: no right of one of them guards the events, so only who reads the log of all events does
        services.DescribeKernel(kernel => kernel
            .Event<DocumentSentEvent>(DocumentEvents.Sent, DocumentEvents.Version, "events.Event.DocumentSent", KernelRights.EventsRead)
            .Event<DocumentSharedEvent>(DocumentEvents.Shared, DocumentEvents.Version, "events.Event.DocumentShared", KernelRights.EventsRead)
            .On<DispatchMailHandler>(MailEvents.Sent)
            .On<DispatchMailHandler>(MailEvents.Failed)
            .RecordActions<DispatchActions>()
            .RecordTabs<DispatchTab>()
            .Setting(new SettingDefinition(DocumentDispatchService.CopyToSetting, "doc.Setting.MailCopyTo", SettingType.Text)
            {
                HintKey = "doc.Setting.MailCopyTo.Hint", Max = 1000, Group = Group, Scope = SettingScope.Company,
            })
            .Setting(new SettingDefinition(DocumentDispatchService.IncludeLinkSetting, "doc.Setting.MailIncludeLink", SettingType.Bool)
            {
                HintKey = "doc.Setting.MailIncludeLink.Hint", Default = "false", Group = Group, Scope = SettingScope.Company,
            })
            .Setting(new SettingDefinition(DocumentShareService.DaysSetting, "doc.Setting.ShareDays", SettingType.Number)
            {
                Default = "30", Min = 1, Max = DocumentShareService.MaxDays, Required = true, Group = Group, Scope = SettingScope.Company,
            }));
        services.AddSettingsEntry(new SettingsEntry(
            "shares", "dispatch.Shares.Title", "dispatch.Shares.Entry", "share", DocumentShareService.ListPage, KernelRights.CompanyManage, SettingsGroup.Company, 45));
        services.AddSingleton(new ListSource(DocumentShareService.ListId, DocumentShareService.ListPage, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(KernelRights.CompanyManage) ? sp.GetRequiredService<DocumentShareService>().ListDefinition() : null)));

        // the wrong passwords are counted and the pictures kept over all requests
        services.TryAddSingleton(sp => new ShareLock(sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(_ => new SharedPictures());
        services.TryAddScoped(sp => new DispatchDocuments(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<IDocuments>(),
            sp.GetRequiredService<DocumentOutput>(), sp.GetRequiredService<IContactReader>(), sp.GetRequiredService<SharedPictures>()));
        services.TryAddScoped(sp => new DocumentShareService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<DispatchDocuments>(), sp.GetRequiredService<IDocumentTypes>(),
            sp.GetRequiredService<IKernelSettings>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<ShareLock>()));
        services.TryAddScoped(sp => new DocumentDispatchService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<DispatchDocuments>(), sp.GetRequiredService<DocumentShareService>(),
            sp.GetRequiredService<IMail>(), sp.GetRequiredService<IMailTemplates>(), sp.GetRequiredService<IKernelSettings>(), sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<ICompanyClock>()));
        services.AddScoped<IMailCheck>(sp => new DispatchMailCheck(sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped(sp => new DispatchMailHandler(sp.GetRequiredService<DocumentDispatchService>()));
        services.TryAddScoped(sp => new DispatchActions(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<DispatchDocuments>()));
        services.TryAddScoped(sp => new DispatchTab(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IDocumentTypes>()));
    }
}

/// <summary>The mail template of a document type in a manifest (V-11).</summary>
public static class DispatchManifest
{
    /// <summary>
    /// The template the documents of a type are sent with (<see cref="DocumentTypeDefinition.MailTemplate"/>): the placeholders every document has, and the default
    /// texts <c>&lt;nameKey&gt;.Subject</c> and <c>&lt;nameKey&gt;.Body</c> in the catalogue. A line of the text that names something the document does not have
    /// is left out of the mail.
    /// </summary>
    /// <param name="module">The manifest.</param>
    /// <param name="key">The key (<c>invoicing.invoice</c>).</param>
    /// <param name="nameKey">The text key of its name (<c>invoicing.Mail.Invoice</c>).</param>
    public static ModuleBuilder DocumentMailTemplate(this ModuleBuilder module, string key, string nameKey) =>
        module.MailTemplate(key, nameKey, DispatchText.Placeholders, nameKey + ".Subject", nameKey + ".Body");
}

/// <summary>What became of the mail of a document (<see cref="DocumentDispatchService.SettleAsync"/>); every other mail is not ours.</summary>
internal sealed class DispatchMailHandler(DocumentDispatchService dispatches) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return dispatches.SettleAsync(envelope.DataAs<MailEvent>(), envelope.Type == MailEvents.Sent, envelope.OccurredUtc, ct);
    }
}

/// <summary>
/// A mail with a document goes out only while the document holds: one that was cancelled meanwhile stays here. Other mails about a document (a rule that tells the staff
/// of the cancellation) have no row in the sending and go out.
/// </summary>
internal sealed class DispatchMailCheck(KernelDbContext db) : IMailCheck
{
    public string RecordType => DocumentRecord.Type;

    public async Task<string?> RefuseAsync(Guid delivery, Guid record, CancellationToken ct) =>
        await db.Set<DocumentDispatch>().AnyAsync(d => d.MailDeliveryAppId == delivery, ct)
        && !await db.Set<Document>().AnyAsync(d => d.AppId == record && d.Phase == DocumentPhase.Issued, ct)
            ? "dispatch.Error.Cancelled"
            : null;
}

/// <summary>
/// The buttons "Senden" and "Freigeben" at an issued document of a type that can be sent, for who may write it; "Freigeben" not for who may not see the prices on its paper.
/// </summary>
internal sealed class DispatchActions(IBizHost host, KernelDbContext db, IDocumentTypes types, DispatchDocuments documents) : IRecordActions
{
    public string RecordType => DocumentRecord.Type;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var document = await db.Set<Document>().AsNoTracking()
            .Where(d => d.AppId == record.Id && d.Phase == DocumentPhase.Issued)
            .Select(d => new { d.TypeId, d.LastSentDate })
            .FirstOrDefaultAsync(ct);
        var on = types.On(host.Actor.CompanyId);
        if (document is null
            || on.FirstOrDefault(t => t.Definition.Id == document.TypeId)?.Definition is not { MailTemplate: not null } type
            || !host.Actor.Has(type.ReadPermission) || !host.Actor.Has(type.WritePermission))
        {
            return [];
        }

        // the next step of a document nothing is made from (an invoice); of the others that is "Als ... uebernehmen"
        var isNext = document.LastSentDate is null && on.All(t => !t.Definition.Predecessors.Contains(type.Id));
        var id = record.Id.ToString("D");
        string T(string key) => Text.In(host.Actor.Language, key);
        var send = new RecordActionDto("doc.send", T("dispatch.Action.Send"), "mail", "/doc/Send?id=" + id, Tone: isNext ? RecordTone.Primary : RecordTone.Neutral);
        return await documents.HidesPricesAsync(record.Id, type, ct) ? [send] : [send, new RecordActionDto("doc.share", T("dispatch.Action.Share"), "share", "/doc/Share?id=" + id)];
    }
}

/// <summary>The tab "Versand" at a document that was issued: every dispatch and every share.</summary>
internal sealed class DispatchTab(IBizHost host, KernelDbContext db, IDocumentTypes types) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "doc.dispatch";

    public string RecordType => DocumentRecord.Type;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var typeId = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == record.Id && d.IssuedAt != null).Select(d => d.TypeId).FirstOrDefaultAsync(ct);
        if (types.On(host.Actor.CompanyId).FirstOrDefault(t => t.Definition.Id == typeId)?.Definition is not { MailTemplate: not null } type || !host.Actor.Has(type.ReadPermission))
        {
            return [];
        }

        var count = await db.Set<DocumentDispatch>().CountAsync(d => d.DocumentAppId == record.Id, ct) + await db.Set<DocumentShare>().CountAsync(s => s.DocumentAppId == record.Id, ct);
        return [new RecordTabDto(Key, Text.In(host.Actor.Language, "dispatch.Tab"), "mail", "/doc/Dispatch?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}
