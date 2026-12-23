using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;

namespace MatBiz.Sales.Business;

/// <summary>The rules of quotes, orders and delivery notes beyond those of the core (generation 2's <c>Validate</c>).</summary>
public sealed class SalesValidator : IDocumentValidator
{
    /// <summary>The most characters of the customer's reference.</summary>
    public const int ReferenceLength = 100;

    /// <summary>A quote ends before it begins.</summary>
    public const string ValidUntilBeforeDate = "valid_until_before_date";

    /// <summary>The reference is longer than <see cref="ReferenceLength"/>.</summary>
    public const string ReferenceTooLong = "reference_too_long";

    /// <summary>The quote an order was made from is not accepted.</summary>
    public const string QuoteNotAccepted = "quote_not_accepted";

    /// <summary>Quotes, orders and delivery notes have no counter documents.</summary>
    public const string CounterNotSupported = "counter_not_supported";

    /// <summary>A delivery note is made from more than one order.</summary>
    public const string OneOrder = "delivery_one_order";

    /// <summary>No line of the delivery note has a quantity.</summary>
    public const string NothingDelivered = "delivery_empty";

    /// <summary>The number of packages is no whole number from 1.</summary>
    public const string PackagesInvalid = "packages_invalid";

    /// <summary>The weight is not above 0.</summary>
    public const string WeightInvalid = "weight_invalid";

    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id is not (SalesDocuments.Quote or SalesDocuments.Order or SalesDocuments.Delivery))
        {
            return;
        }

        var document = context.Document;
        if (document.Kind != DocumentKind.Regular)
        {
            // a quote is rejected and an order cancelled; there is nothing to credit. Thrown, not added: not even a draft of one is kept
            throw new BizException(CounterNotSupported, context.Type.Id == SalesDocuments.Delivery ? "sales.Error.DeliveryCounter" : "sales.Error.CounterNotSupported");
        }

        if (document.Reference is { Length: > ReferenceLength })
        {
            context.Add(ReferenceTooLong, "sales.Problem.ReferenceTooLong", nameof(DocumentInput.Reference), args: ReferenceLength);
        }

        if (context.Type.Id == SalesDocuments.Delivery)
        {
            if ((await context.SourcesAsync(ct)).Count > 1)
            {
                context.Add(OneOrder, "sales.Problem.OneOrder");
            }

            var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
            if (items.Count > 0 && items.All(l => l.Quantity == 0m))
            {
                context.Add(NothingDelivered, "sales.Problem.NothingDelivered", nameof(DocumentInput.Lines));
            }

            if (DeliveryService.NumberOf(document, SalesDocuments.Packages) is { } packages && (packages < 1m || packages != decimal.Truncate(packages)))
            {
                context.Add(PackagesInvalid, "sales.Problem.Packages", "Fields." + SalesDocuments.Packages);
            }

            if (DeliveryService.NumberOf(document, SalesDocuments.Weight) is <= 0m)
            {
                context.Add(WeightInvalid, "sales.Problem.Weight", "Fields." + SalesDocuments.Weight);
            }
        }

        if (context.Type.Id == SalesDocuments.Quote && document.ValidUntil is { } until && until < document.DocumentDate)
        {
            context.Add(ValidUntilBeforeDate, "sales.Problem.ValidUntilBeforeDate", nameof(DocumentInput.ValidUntil));
        }

        // an order may also be made through POST orders/from while its quote is only sent: it stays open until the customer has said yes
        if (context.Type.Id == SalesDocuments.Order
            && (await context.SourcesAsync(ct)).Any(s => s.TypeId == SalesDocuments.Quote && s.State != QuoteStates.Accepted))
        {
            context.Add(QuoteNotAccepted, "sales.Problem.QuoteNotAccepted");
        }
    }
}
