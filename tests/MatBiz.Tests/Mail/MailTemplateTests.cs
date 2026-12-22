using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Mail;

/// <summary>The templates (K-20): defaults from the catalogue, the company's own text per language, back to the default, modules that are off.</summary>
[Collection(MailCollection.Name)]
public sealed class MailTemplateTests(MailFactory app)
{
    private static readonly Dictionary<string, string> Values = new() { ["Company"] = "Klangwerk HiFi GmbH" };

    [DatabaseFact]
    public async Task The_default_text_comes_from_the_catalogue_in_the_language_asked_for()
    {
        var company = await app.CompanyAsync("Vorlagen");
        var actor = TestActors.Person(company.Id, KernelRights.MailManage);

        var german = await app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().GetAsync(MailService.TestTemplate, "de"));
        var english = await app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().GetAsync(MailService.TestTemplate, "en"));
        Assert.Equal(Text.In("de", "mail.Template.Test.Subject"), german!.Subject);
        Assert.Equal(Text.In("en", "mail.Template.Test.Subject"), english!.Subject);
        Assert.NotEqual(german.Subject, english.Subject);
        Assert.False(german.Customized);
        Assert.Equal(0, german.Revision);
        Assert.Empty(german.Unknown);

        var rendered = await app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().RenderAsync(MailService.TestTemplate, "en", Values));
        Assert.Equal("Test mail from Klangwerk HiFi GmbH", rendered.Subject);
        Assert.Contains("for Klangwerk HiFi GmbH.", rendered.Body, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_company_overrides_a_template_per_language_and_resets_it()
    {
        var company = await app.CompanyAsync("Eigene Vorlage");
        var other = await app.CompanyAsync("Andere Vorlage");
        var actor = TestActors.Person(company.Id, KernelRights.MailManage);
        var templates = (IServiceProvider sp) => sp.GetRequiredService<IMailTemplates>();

        var saved = await app.AsAsync(actor, sp => templates(sp).SaveAsync(MailService.TestTemplate, "de", "Probe von {company}", "Hallo {Company}, {Kunde}", 0));
        Assert.True(saved.Customized);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(["Kunde"], saved.Unknown);

        var rendered = await app.AsAsync(actor, sp => templates(sp).RenderAsync(MailService.TestTemplate, "de", Values));
        Assert.Equal(("Probe von Klangwerk HiFi GmbH", "Hallo Klangwerk HiFi GmbH, {Kunde}"), (rendered.Subject, rendered.Body));

        // the other language and the other company keep the default
        var english = await app.AsAsync(actor, sp => templates(sp).RenderAsync(MailService.TestTemplate, "en", Values));
        Assert.Equal("Test mail from Klangwerk HiFi GmbH", english.Subject);
        var elsewhere = await app.AsAsync(TestActors.Person(other.Id, KernelRights.MailManage), sp => templates(sp).GetAsync(MailService.TestTemplate, "de"));
        Assert.False(elsewhere!.Customized);
        var list = await app.AsAsync(actor, sp => templates(sp).ListAsync());
        Assert.Equal(["de"], list.Single(t => t.Key == MailService.TestTemplate).CustomizedLanguages);

        // an old revision is a conflict, an empty subject a mistake at its field
        await Assert.ThrowsAsync<BizConflictException>(() => app.AsAsync(actor, sp => templates(sp).SaveAsync(MailService.TestTemplate, "de", "Neu", "Neu", 0)));
        var empty = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp => templates(sp).SaveAsync(MailService.TestTemplate, "de", " ", "Neu", 1)));
        Assert.Equal(("required", "Subject"), (empty.Code, empty.Field));

        var reset = await app.AsAsync(actor, sp => templates(sp).ResetAsync(MailService.TestTemplate, "de"));
        Assert.False(reset.Customized);
        Assert.Equal(Text.In("de", "mail.Template.Test.Subject"), reset.Subject);

        // and a new text after the reset
        var again = await app.AsAsync(actor, sp => templates(sp).SaveAsync(MailService.TestTemplate, "de", "Wieder", "Wieder da", 0));
        Assert.Equal("Wieder", again.Subject);
    }

    [DatabaseFact]
    public async Task The_template_of_a_module_that_is_off_is_missing_from_the_list()
    {
        var company = await app.CompanyAsync("Module");
        var actor = TestActors.Person(company.Id, KernelRights.MailManage);
        var keys = async () => (await app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().ListAsync())).Select(t => t.Key).ToList();

        Assert.Contains(MailService.TestTemplate, await keys());
        Assert.DoesNotContain(MailTemplateModule.Notice, await keys());
        var missing = await Assert.ThrowsAsync<BizException>(() =>
            app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().RenderAsync(MailTemplateModule.Notice, "de", Values)));
        Assert.Equal("not_found", missing.Code);

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync("mailtest", withRequirements: true));
        Assert.Contains(MailTemplateModule.Notice, await keys());
        var notice = (await app.AsAsync(actor, sp => sp.GetRequiredService<IMailTemplates>().ListAsync())).Single(t => t.Key == MailTemplateModule.Notice);
        Assert.Equal("mailtest", notice.Module);
        Assert.Equal(["Number", "Customer"], notice.Placeholders.Select(p => p.Name));

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync("mailtest"));
        Assert.DoesNotContain(MailTemplateModule.Notice, await keys());
    }

    [DatabaseFact]
    public async Task Changing_templates_needs_the_right()
    {
        var company = await app.CompanyAsync("Ohne Recht");
        var refused = await Assert.ThrowsAsync<BizException>(() =>
            app.AsAsync(TestActors.Person(company.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMailTemplates>().ListAsync()));
        Assert.Equal("forbidden", refused.Code);

        // rendering is for the modules that send: no right needed
        var rendered = await app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IMailTemplates>().RenderAsync(MailService.TestTemplate, null, Values));
        Assert.Contains("Klangwerk HiFi GmbH", rendered.Subject, StringComparison.Ordinal);
    }
}
