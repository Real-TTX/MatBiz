using System.Globalization;
using MatBiz.Assistant.Business;
using MatBiz.Assistant.Data;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Assistant;

/// <summary>
/// The assistant (id <c>assistant</c>, C-06): suggests texts for documents, items and dunning letters (<see cref="ITextSuggester"/>) and reads incoming invoices that
/// carry no data (<see cref="IInvoiceRecognizer"/>), with the language model the installation is connected with (<see cref="IAiGateway"/>). Everything is a suggestion:
/// it calls no writing service of another module, a person takes it into a form and saves. Without a connection there is nothing to see of it.
/// </summary>
public sealed class AssistantModule : BizModule
{
    /// <summary>Whether texts are suggested.</summary>
    public const string TextsKey = "assistant.texts";

    /// <summary>Whether invoices are read.</summary>
    public const string DocumentsKey = "assistant.documents";

    /// <summary>The model; empty for the one of the connection.</summary>
    public const string ModelKey = "assistant.model";

    /// <summary>The tone of the texts.</summary>
    public const string ToneKey = "assistant.tone";

    /// <summary>How a text addresses its reader.</summary>
    public const string AddressKey = "assistant.address";

    /// <summary>What the company adds to every instruction for a text.</summary>
    public const string InstructionsKey = "assistant.instructions";

    /// <summary>How many questions a person may ask a day.</summary>
    public const string DailyLimitKey = "assistant.dailyLimitPerPerson";

    /// <summary>How many days a proposal is kept.</summary>
    public const string KeepDaysKey = "assistant.keepDays";

    /// <summary>The default of <see cref="DailyLimitKey"/>.</summary>
    public const int DefaultDailyLimit = 100;

    /// <summary>The default of <see cref="KeepDaysKey"/>.</summary>
    public const int DefaultKeepDays = 365;

    /// <summary>The tones, the first is the default.</summary>
    public static readonly IReadOnlyList<string> Tones = ["sachlich", "freundlich"];

    /// <summary>The ways to address a reader, the first is the default.</summary>
    public static readonly IReadOnlyList<string> Addresses = ["Sie", "du"];

    /// <summary>The history is there while there is a connection: the entry of the menu depends on it.</summary>
    public const string HistoryFeature = "assistant.history";

    /// <summary>The history.</summary>
    public const string Pages = "/assistant";

    /// <summary>The settings, with what leaves the house.</summary>
    public const string SettingsPage = Pages + "/Settings";

    public override string Id => ModuleIds.Assistant;

    public override string Icon => "sparkles";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 90;

    public override IReadOnlyList<string> Requires => [];

    public override IReadOnlyList<string> Uses => [ModuleIds.Items, ModuleIds.Sales, ModuleIds.Invoicing, ModuleIds.Purchasing, ModuleIds.Payments];

    public override void Describe(ModuleBuilder module) => module
        .Database<AssistantDbContext>()
        .Right(AssistantRights.Use, "assistant.Right.Use", RightLevel.Staff)
        .Right(AssistantRights.Manage, "assistant.Right.Manage", RightLevel.Manager)
        .Feature<TextsCondition>(AssistantFeatures.Texts)
        .Feature<DocumentsCondition>(AssistantFeatures.Documents)
        .Feature<ConnectedCondition>(HistoryFeature)
        .Menu(new MenuEntry("assistant.Menu.Assistant", Pages, "sparkles", AssistantRights.Use, Order: 90) { Feature = HistoryFeature })
        .Setting(new SettingDefinition(TextsKey, "assistant.Setting.Texts", SettingType.Bool) { Default = "true", HintKey = "assistant.Setting.Texts.Hint", Group = "assistant.Group.Suggestions" })
        .Setting(new SettingDefinition(DocumentsKey, "assistant.Setting.Documents", SettingType.Bool) { Default = "true", HintKey = "assistant.Setting.Documents.Hint", Group = "assistant.Group.Suggestions" })
        .Setting(Choice(ToneKey, "assistant.Setting.Tone", Tones, "assistant.Tone."))
        .Setting(Choice(AddressKey, "assistant.Setting.Address", Addresses, "assistant.Address."))
        .Setting(new SettingDefinition(InstructionsKey, "assistant.Setting.Instructions", SettingType.Textarea) { Max = 2000, HintKey = "assistant.Setting.Instructions.Hint", Group = "assistant.Group.Texts" })
        .Setting(new SettingDefinition(ModelKey, "assistant.Setting.Model", SettingType.Text) { Max = 100, HintKey = "assistant.Setting.Model.Hint", Group = "assistant.Group.Limits" })
        .Setting(Number(DailyLimitKey, "assistant.Setting.DailyLimit", DefaultDailyLimit, 0, 10_000))
        .Setting(Number(KeepDaysKey, "assistant.Setting.KeepDays", DefaultKeepDays, 1, 3650))
        .Event<ProposalEvent>(AssistantEvents.ProposalAccepted, 1, "assistant.Event.ProposalAccepted", AssistantRights.Use)
        .Provides<ITextSuggester, TextSuggester>()
        .Job<ProposalCleanup>(TimeSpan.FromDays(1));

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.TryAddSingleton<AssistantFlights>();
        services.AddScoped(sp => new AssistantAccess(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<IModuleSettings<AssistantModule>>(), sp.GetRequiredService<IAiGateway>()));
        services.AddScoped<TextsCondition>();
        services.AddScoped<DocumentsCondition>();
        services.AddScoped<ConnectedCondition>();
        services.AddScoped(sp => new AssistantService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<AssistantDbContext>(), sp.GetRequiredService<AssistantAccess>(), sp.GetRequiredService<IAiGateway>(),
            sp.GetRequiredService<AssistantFlights>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<IPeopleReader>(),
            sp.GetRequiredService<IInvoiceFileReader>(), sp.GetRequiredService<IAuditLog>()));
        services.AddScoped(sp => new TextSuggester(sp.GetRequiredService<AssistantAccess>(), sp.GetRequiredService<AssistantService>()));
        services.AddScoped<IInvoiceRecognizer>(sp => new AiInvoiceRecognizer(
            sp.GetRequiredService<AssistantAccess>(), sp.GetRequiredService<AssistantService>(), sp.GetRequiredService<ILogger<AiInvoiceRecognizer>>()));
        services.AddScoped(sp => new ProposalCleanup(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<AssistantDbContext>(), sp.GetRequiredService<IModuleSettings<AssistantModule>>()));
    }

    private static SettingDefinition Choice(string key, string label, IReadOnlyList<string> values, string prefix) => new(key, label, SettingType.Select)
    {
        Default = values[0],
        Options = [.. values.Select(v => new SettingOption(v, prefix + v))],
        Group = "assistant.Group.Texts",
    };

    private static SettingDefinition Number(string key, string label, int normal, int min, int max) => new(key, label, SettingType.Number)
    {
        Default = normal.ToString(CultureInfo.InvariantCulture),
        Min = min,
        Max = max,
        Group = "assistant.Group.Limits",
    };
}
