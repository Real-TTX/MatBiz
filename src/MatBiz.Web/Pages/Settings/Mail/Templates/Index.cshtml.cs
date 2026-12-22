using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Mail.Templates;

/// <summary>The mail templates of the company (<c>/Settings/Mail/Templates</c>), each marked "angepasst" in the languages it was changed in. Without a company 404, without <c>kernel.mail.manage</c> 403.</summary>
[RequireRight(KernelRights.MailManage)]
public sealed class IndexModel(IBizHost host, IMailTemplates templates) : UiPageModel
{
    public IReadOnlyList<MailTemplateDto> Templates { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (MailPages.Refuse(this, host, KernelRights.MailManage) is { } refused)
        {
            return refused;
        }

        Templates = await templates.ListAsync(ct);
        return Page();
    }
}

