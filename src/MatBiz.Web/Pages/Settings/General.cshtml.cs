using MatBiz.Kernel.Settings;

namespace MatBiz.Web.Pages.Settings;

/// <summary>The kernel's own settings (<c>/Settings/General</c>): time zone of the company, public address and the limits of uploads of the installation.</summary>
public sealed class GeneralModel(SettingsService settings) : SettingsFormPageModel(settings)
{
    protected override string ModuleId => "kernel";

    protected override string PageUrl => "/Settings/General";
}
