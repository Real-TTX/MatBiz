using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The kernel's own settings (<c>/Settings/General</c>): time zone of the company, public address and the limits of uploads of the installation.
/// The settings of the mail (<c>mail.*</c>, K-20) have their page <c>/Settings/Mail</c> and are left out here.
/// </summary>
public sealed class GeneralModel(SettingsService settings) : SettingsFormPageModel(settings)
{
    protected override string ModuleId => "kernel";

    protected override string PageUrl => "/Settings/General";

    protected override bool Shows(SettingDefinition definition) =>
        !definition.Key.StartsWith(MailSettings.Prefix, StringComparison.Ordinal);
}
