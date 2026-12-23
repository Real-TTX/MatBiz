using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Mail;

/// <summary>The registration of the mail service (K-20).</summary>
public static class MailServices
{
    /// <summary>
    /// The settings <c>mail.*</c>, the events <c>kernel.mail.sent</c>/<c>kernel.mail.failed</c> and the template of the test mail in the
    /// kernel's manifest; the rights <c>kernel.mail.manage</c> and <c>kernel.mail.read</c> (K-04); the entries "Mail" and "Mail-Protokoll" of <c>/Settings</c>; the transports of MatSMTP and the own server
    /// (the one of MatCloud comes with the host's account, C-05); the
    /// services and the background service <see cref="MailSender"/>. MatSMTP stays off until the host registers its <see cref="PlatformSmtp"/>.
    /// </summary>
    internal static void AddMail(IServiceCollection services)
    {
        services.DescribeKernel(kernel =>
        {
            foreach (var setting in MailSettings.All)
            {
                kernel.Setting(setting);
            }

            kernel
                .Event<MailEvent>(MailEvents.Sent, MailEvents.Version, "mail.Event.Sent")
                .Event<MailEvent>(MailEvents.Failed, MailEvents.Version, "mail.Event.Failed")
                .MailTemplate(MailService.TestTemplate, "mail.Template.Test", [("Company", "Klangwerk HiFi GmbH")], "mail.Template.Test.Subject", "mail.Template.Test.Body");
        });

        services.AddKernelRight(KernelRights.MailManage, "mail.Right.Manage", RightLevel.Manager, "mail.Right.Manage.Hint");
        services.AddKernelRight(KernelRights.MailRead, "mail.Right.Read", RightLevel.Manager, "mail.Right.Read.Hint");
        services.AddSettingsEntry(new SettingsEntry("mail", "mail.Entry", "mail.Entry.Text", "mail", "/Settings/Mail", KernelRights.MailManage, SettingsGroup.Company, 40));
        services.AddSettingsEntry(new SettingsEntry("mail-log", "mail.Entry.Log", "mail.Entry.Log.Text", "archive", "/Settings/Mail/Log", KernelRights.MailRead, SettingsGroup.Data, 60));

        services.TryAddSingleton(PlatformSmtp.None);
        services.AddScoped<IMailTransport, MatSmtpTransport>();
        services.AddScoped<IMailTransport, SmtpTransport>();
        services.TryAddScoped(sp => new CloudMailPause(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<IKernelSettings>()));
        services.TryAddScoped<IMailTemplateSource>(sp => new ModuleMailTemplateSource(sp.GetRequiredService<IModules>(), sp.GetRequiredService<IBizHost>()));
        services.TryAddScoped<IMailTemplates>(sp => new MailTemplateService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IMailTemplateSource>()));
        services.TryAddScoped(sp => new MailService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IKernelSettings>(), sp.GetRequiredService<IMailTemplates>(),
            sp.GetRequiredService<PlatformSmtp>(), sp.GetServices<IMailTransport>(), sp.GetServices<IMailCheck>(), sp.GetRequiredService<ILogger<MailService>>()));
        services.TryAddScoped<IMail>(sp => sp.GetRequiredService<MailService>());
        services.TryAddScoped(sp => new MailSettingsService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<IAuditLog>(), sp.GetRequiredService<IMail>(), sp.GetRequiredService<PlatformSmtp>(), sp.GetRequiredService<MailService>(), sp.GetService<ICloudAccount>()));
        services.TryAddSingleton<MailSender>();
        services.AddHostedService(sp => sp.GetRequiredService<MailSender>());
    }
}
