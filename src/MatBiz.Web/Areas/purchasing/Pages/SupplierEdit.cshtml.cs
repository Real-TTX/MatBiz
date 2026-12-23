using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>What is known of a supplier beyond its contact (<c>/purchasing/SupplierEdit?id=</c>): our number there, the days to pay, a block with its reason.</summary>
[RequireRight(PurchasingModule.Conditions)]
public sealed class SupplierEditModel(ConditionService conditions, IContactReader contacts, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? CustomerAccount { get; set; }

    [BindProperty]
    public string? PaymentTermDays { get; set; }

    [BindProperty]
    public bool IsBlocked { get; set; }

    [BindProperty]
    public string? BlockReason { get; set; }

    public ContactRef Contact { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var profile = await conditions.ProfileAsync(Id, ct);
        (Revision, CustomerAccount, IsBlocked, BlockReason) = (profile.Revision, profile.CustomerAccount, profile.IsBlocked, profile.BlockReason);
        PaymentTermDays = profile.PaymentTermDays is { } days ? DocumentFormat.Whole(days) : null;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var input = new SupplierProfileInput
        {
            CustomerAccount = CustomerAccount,
            PaymentTermDays = ReadWhole(PaymentTermDays, nameof(PaymentTermDays)),
            IsBlocked = IsBlocked,
            BlockReason = BlockReason,
            Revision = Revision,
        };
        if (!await TryAsync(() => conditions.SaveProfileAsync(Id, input, ct)))
        {
            return Page();
        }

        Flash(Text.T("purchasing.Supplier.Saved"));
        return Redirect(PurchasingView.SupplierHref(Id));
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await contacts.FindAsync(Id, ct) is not { IsSupplier: true } contact)
        {
            return false;
        }

        Contact = contact;
        return true;
    }
}
