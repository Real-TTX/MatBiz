using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.ApiKeys;

/// <summary>The keys of other programs of the company (<c>/Company/ApiKeys</c>): name, beginning, rights, last use; "Revoke" asks first.</summary>
[RequireRight(KernelRights.ApiKeysManage)]
public sealed class IndexModel(IBizHost host, ApiKeyService keys) : AccessPageModel(host)
{
    public IReadOnlyList<ApiKeyDto> Keys { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        Keys = await keys.ListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostRevokeAsync(Guid id, CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        try
        {
            var key = await keys.RevokeAsync(id, ct);
            Flash(Text.T("rights.ApiKeys.Revoked", key.Name));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect("/Company/ApiKeys");
    }
}
