using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>The page of one line of a subscription (<c>/subscriptions/Line?id=&amp;line=</c>): that of an invoice, over the template.</summary>
[RequireRight(SubscriptionsModule.Write)]
public sealed class LineModel(SubscriptionService subscriptions, IServiceProvider services) : DocumentLinePage(services)
{
    /// <summary>The name of the subscription.</summary>
    public string Name { get; private set; } = string.Empty;

    protected override string TypeId => InvoicingDocuments.Invoice;

    protected override bool HasExtensions => false;

    // the template has the id of the subscription and is no invoice
    protected override string TargetType => SubscriptionsNames.SubscriptionRecord;

    protected override async Task<DocumentDto?> LoadAsync(CancellationToken ct)
    {
        if (await subscriptions.GetAsync(Id, ct) is not { } subscription || await subscriptions.TemplateAsync(Id, ct) is not { } template)
        {
            return null;
        }

        Name = subscription.Name;

        // what is over is not changed any more, as an issued document is not
        return subscription.Status == SubscriptionStatus.Ended ? template with { Phase = DocumentPhase.Issued } : template;
    }

    protected override async Task<DocumentDto> StoreAsync(Guid id, long revision, LineChange change, CancellationToken ct)
    {
        await subscriptions.ChangeLineAsync(id, revision, change, ct);
        return await LoadAsync(ct) ?? throw new BizException("not_found", "subscriptions.Error.NotFound");
    }

    protected override string? UnitPriceLabel(DocumentDto document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return SubscriptionView.UnitPrice(document.PriceMode);
    }

    protected override string DocumentHref(DocumentTypeDto type, Guid document, Guid? line) =>
        SubscriptionView.Edit(document) + (line is { } l ? "&focus=" + l + "#line-" + l : string.Empty);

    protected override string DetailsHref(DocumentTypeDto type, Guid document) => SubscriptionView.Details(document);
}
