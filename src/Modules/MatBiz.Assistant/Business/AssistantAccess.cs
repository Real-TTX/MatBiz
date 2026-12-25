using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;

namespace MatBiz.Assistant.Business;

/// <summary>What of the assistant is there for the one who acts: the module, the connection, the switches of the company, the right. Asks nobody outside.</summary>
internal sealed class AssistantAccess(IBizHost host, IModules modules, IModuleSettings<AssistantModule> settings, IAiGateway gateway)
{
    public ISettingValues Settings => settings;

    /// <summary>The limit of a day for a person.</summary>
    public int DailyLimit => Math.Max(0, settings.GetInt(AssistantModule.DailyLimitKey, AssistantModule.DefaultDailyLimit));

    /// <summary>The model the company named for a service without virtual models; null for the one of the connection.</summary>
    public string? Model => settings.Get(AssistantModule.ModelKey)?.Trim() is { Length: > 0 } model ? model : null;

    /// <summary>Whether the company switched <paramref name="key"/> on and the installation is connected.</summary>
    public async Task<bool> IsOfferedAsync(string key, CancellationToken ct) => settings.GetBool(key) && await gateway.IsAvailableAsync(ct);

    /// <summary>Whether the person who acts gets it here. Only a person: the assistant never does anything by itself.</summary>
    public async Task<bool> IsAvailableAsync(string key, CancellationToken ct) =>
        host.Actor is { CompanyId: { } company, PersonId: not null } actor
        && modules.IsOn(ModuleIds.Assistant, company)
        && actor.Has(AssistantRights.Use)
        && await IsOfferedAsync(key, ct);

    /// <summary>The person and the company of the call, when both may ask for what <paramref name="key"/> switches.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <see cref="AssistantErrors.NotConnected"/>, <see cref="AssistantErrors.Off"/>.</exception>
    public async Task<(long Company, long Person)> DemandAsync(string key, CancellationToken ct)
    {
        var (company, person) = Demand();
        if (!await gateway.IsAvailableAsync(ct))
        {
            throw new BizException(AssistantErrors.NotConnected, "assistant.Error.NotConnected");
        }

        return settings.GetBool(key) ? (company, person) : throw new BizException(AssistantErrors.Off, "assistant.Error.Off");
    }

    /// <summary>Whether <paramref name="type"/> is a kind of record of a module that is on, and the one who acts may read it.</summary>
    public bool MayRead(string type) =>
        modules.Contributions<RecordTypeDefinition>(host.Actor.CompanyId).FirstOrDefault(d => d.Type == type) is { } known && (known.Right is not { } right || host.Actor.Has(right));

    /// <summary>Where the history of <paramref name="record"/> is kept: that of a document belongs to the core, whatever kind of document it is.</summary>
    public RecordRef HistoryOf(RecordRef record) =>
        modules.Contributions<DocumentTypeContribution>(host.Actor.CompanyId).Any(t => t.Definition.RecordType == record.Type) ? new RecordRef(DocumentRecord.Type, record.Id) : record;

    /// <summary>The person and the company of the call, when the person may use the assistant at all.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public (long Company, long Person) Demand()
    {
        var actor = host.Actor;
        actor.Demand(AssistantRights.Use);
        var company = actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        return (company, actor.PersonId ?? throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden"));
    }
}

/// <summary>The feature <c>assistant.texts</c>: switched on in the company and connected.</summary>
internal sealed class TextsCondition(AssistantAccess access) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => access.IsOfferedAsync(AssistantModule.TextsKey, ct);
}

/// <summary>The feature <c>assistant.documents</c>: switched on in the company and connected.</summary>
internal sealed class DocumentsCondition(AssistantAccess access) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => access.IsOfferedAsync(AssistantModule.DocumentsKey, ct);
}

/// <summary>The feature <c>assistant.history</c>: the installation is connected.</summary>
internal sealed class ConnectedCondition(IAiGateway gateway) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => gateway.IsAvailableAsync(ct);
}
