using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages;

/// <summary>The dunning block of an invoice (<c>/payments/Block?item=</c>) or of a contact (<c>?contact=</c>): why and until when; "Sperre aufheben" lifts it.</summary>
[RequireRight(PaymentsModule.Manage)]
public sealed class BlockModel(OpenItemService items, IContactReader contacts, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Item { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Contact { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public DateOnly? Until { get; set; }

    /// <summary>Whether a block of its own is there to lift.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>What is blocked: the number of the invoice or the name of the contact.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Where the form leads back.</summary>
    public string BackHref { get; private set; } = string.Empty;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(true, ct), () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => StoreAsync(new DunningBlockInput(true, Until, Reason), "payments.Flash.Blocked", ct);

    /// <summary>Lifts the block.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => StoreAsync(new DunningBlockInput(false), "payments.Flash.Unblocked", ct);

    private Task<IActionResult> StoreAsync(DunningBlockInput input, string flash, CancellationToken ct) => BookAsync(
        async () =>
        {
            string back;
            if (Item is { } item)
            {
                back = PaymentView.Item((await items.SetBlockAsync(item, input, ct)).Item.DocumentAppId);
            }
            else if (Contact is { } contact)
            {
                await items.SetContactBlockAsync(contact, input, ct);
                back = PaymentsModule.ContactPage + "?id=" + contact;
            }
            else
            {
                return NotFound();
            }

            Flash(Text.T(flash));
            return Redirect(back);
        },
        () => ShowAsync(false, ct));

    private async Task<IActionResult> ShowAsync(bool fill, CancellationToken ct)
    {
        if (!items.MayRead)
        {
            return Forbidden();
        }

        DunningBlockDto? block;
        if (Item is { } itemId)
        {
            if ((await items.GetAsync(itemId, ct))?.Item is not { } item)
            {
                return NotFound();
            }

            block = item.Block is { OfContact: false } own ? own : null;
            (Name, BackHref) = (item.DocumentNumber ?? string.Empty, PaymentView.Item(item.DocumentAppId));
        }
        else if (Contact is { } contactId)
        {
            if (!May(ContactNames.Read))
            {
                return Forbidden();
            }

            if (await contacts.FindAsync(contactId, ct) is not { } contact)
            {
                return NotFound();
            }

            block = await items.ContactBlockAsync(contactId, ct);
            (Name, BackHref) = (contact.Name, PaymentsModule.ContactPage + "?id=" + contactId);
        }
        else
        {
            return NotFound();
        }

        IsBlocked = block is not null;
        if (fill)
        {
            (Reason, Until) = (block?.Reason, block?.Until);
        }

        return Page();
    }
}
