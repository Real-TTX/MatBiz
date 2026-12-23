using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The prices of the suppliers for the editor of an order (V-05): a new line takes price, least quantity and the supplier's number from the condition. A
/// condition is net and in its own currency; an order in another one gets no price from it.
/// </summary>
internal sealed class ConditionPrices(PurchasingContext context) : IPriceSource
{
    public TaxDirection Direction => TaxDirection.Input;

    public async Task<PriceOffer?> ResolveAsync(PriceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ContactId is not { } supplier || request.PriceMode != PriceMode.Net || !context.Actor.Has(PurchasingRights.Read))
        {
            return null;
        }

        var found = await context.Db.SupplierCondition.AsNoTracking()
            .Where(c => c.SupplierId == supplier && c.ItemId == request.ItemId && c.Currency == request.Currency)
            .Select(c => new { c.Price, c.MinQuantity, c.SupplierSku })
            .FirstOrDefaultAsync(ct);
        return found is null
            ? null
            : new PriceOffer(found.Price, PurchasingModule.ConditionType, Text.In(context.Actor.Language, "purchasing.Price.Condition"), PriceSpecificity.Contact)
            {
                MinQuantity = found.MinQuantity,
                Fields = found.SupplierSku is { } sku ? new Dictionary<string, string>(StringComparer.Ordinal) { [PurchasingDocuments.SupplierSku] = sku } : null,
            };
    }
}

/// <summary>What a new order starts with, from the settings of the module in the company of the one who acts.</summary>
public sealed class PurchasingDefaults(IModuleSettings<PurchasingModule> settings)
{
    /// <summary>Net prices, the texts, and where the goods go.</summary>
    public DocumentDefaults Order => new(PriceMode.Net, null, settings.Get(PurchasingModule.OrderIntro), settings.Get(PurchasingModule.OrderClosing))
    {
        Fields = settings.Get(PurchasingModule.DeliveryAddressKey) is { Length: > 0 } address
            ? new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal) { [PurchasingDocuments.DeliveryAddress] = System.Text.Json.JsonSerializer.SerializeToElement(OneLine(address)) }
            : null,
    };

    /// <summary>The address in one line: the field of the order has one.</summary>
    private static string OneLine(string address) => string.Join(", ", address.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>The paper of an order: the supplier's own number at every line, and where the goods go below the sums.</summary>
internal sealed class OrderPaper : IPrintCustomizer
{
    public string TypeId => PurchasingDocuments.Order;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        var language = BizLanguages.Normalize(document.Language);

        // the lines of the paper are those of the document, in their order
        var lines = document.Lines.OrderBy(l => l.Position).ToList();
        var address = PurchaseReader.TextOf(document.Fields, PurchasingDocuments.DeliveryAddress);
        return print with
        {
            LinesTitle = Text.In(language, "purchasing.Paper.Item"),
            Lines = [.. print.Lines.Select((l, i) => PurchaseReader.TextOf(lines[i].Fields, PurchasingDocuments.SupplierSku) is { } sku
                ? l with { Notes = [Text.In(language, "purchasing.Paper.SupplierSku", sku), .. l.Notes] }
                : l)],
            TermsTitle = address is null ? print.TermsTitle : Text.In(language, "purchasing.Paper.DeliveryAddress"),
            Terms = address ?? print.Terms,
        };
    }
}

/// <summary>The paper of a goods receipt: the numbers of the items, and who checked the goods signs. No price is on it.</summary>
internal sealed class ReceiptPaper : IPrintCustomizer
{
    public string TypeId => PurchasingDocuments.Receipt;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        var language = BizLanguages.Normalize(document.Language);
        return print with
        {
            LinesTitle = Text.In(language, "purchasing.Paper.Item"),
            ShowItemNumbers = true,
            SignatureTitle = Text.In(language, "purchasing.Paper.Checked"),
            SignatureFields = [Text.In(language, "purchasing.Paper.Date"), Text.In(language, "purchasing.Paper.Signature")],
        };
    }
}
