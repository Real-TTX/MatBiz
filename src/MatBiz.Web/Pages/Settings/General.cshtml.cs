using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The kernel's own settings (<c>/Settings/General</c>): public address and the limits of uploads of the installation, and what a package adds for the company.
/// The settings of the mail (<c>mail.*</c>, K-20) have their page <c>/Settings/Mail</c> and are left out here.
/// </summary>
public sealed class GeneralModel(SettingsService settings) : SettingsFormPageModel(settings)
{
    protected override string ModuleId => "kernel";

    protected override string PageUrl => "/Settings/General";

    protected override bool Shows(SettingDefinition definition) => KernelSettings.IsGeneral(definition);
}
