using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Payments;

/// <summary>Every booking (<c>/payments/Payments</c>): payments, refunds, offsets, write-offs and what was taken back, the newest first.</summary>
[RequireRight(PaymentsModule.Read)]
public sealed class IndexModel(PaymentService payments, SavedViewService views, IContactReader contacts, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<PaymentDto> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = payments.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await ContactNames.OfferAsync(definition, state, contacts, May(ContactNames.Read), payments.ListDefinition, ct);
        List = ListViews.Page(definition, state, await payments.ListAsync(state.Request, ct), PaymentsModule.PaymentPages);
        return Page();
    }

    /// <summary>The numbers of the documents a booking went to, at most two of them.</summary>
    public static string Documents(PaymentDto payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var numbers = payment.Allocations.Select(a => a.DocumentNumber).Where(n => n is not null).Distinct().ToList();
        return numbers.Count == 0 ? "\u2013" : string.Join(", ", numbers.Take(2)) + (numbers.Count > 2 ? " +" + (numbers.Count - 2) : string.Empty);
    }
}
