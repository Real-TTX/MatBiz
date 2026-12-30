using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>
/// The price an item has for a customer, for a module that sells without a document yet (a service order, E-09): the same prices and the same choice as on the line of a sales document
/// (<see cref="IDocumentEditor.ResolveLineAsync"/>), without the right to write one.
/// </summary>
public interface ISalesPrices
{
    /// <summary>
    /// What one unit costs <paramref name="contactId"/> in the currency of the company on <paramref name="day"/>: the item's own price or that of a price source of a module that is on,
    /// chosen by <c>doc.priceRule</c>; null when the item is gone or nobody has a price.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>tax_rate_missing</c> from the item.</exception>
    Task<PriceOffer?> FindAsync(Guid? contactId, Guid itemId, decimal quantity, DateOnly day, PriceMode mode, CancellationToken ct = default);
}

/// <summary><see cref="ISalesPrices"/>, and the way the document editor finds its prices.</summary>
internal sealed class SalesPrices(IBizHost host, IContactReader contacts, IItemReader items, ITaxProfiles taxes, IKernelSettings settings, IModules modules, IServiceProvider services) : ISalesPrices
{
    public async Task<PriceOffer?> FindAsync(Guid? contactId, Guid itemId, decimal quantity, DateOnly day, PriceMode mode, CancellationToken ct = default)
    {
        var group = await GroupAsync(contactId, ct);
        return await items.LineAsync(new ItemLineRequest(itemId, quantity, group, day, mode), ct) is { } line
            ? await ChooseAsync(TaxDirection.Output, line, new PriceRequest(contactId, itemId, quantity, day, mode, (await taxes.ForCompanyAsync(ct)).Currency, group), ct)
            : null;
    }

    /// <summary>The price group of a contact: its price group, else its group (<c>contacts.group</c>); null without one.</summary>
    public async Task<string?> GroupAsync(Guid? contactId, CancellationToken ct)
    {
        if (contactId is not { } contact || !contacts.Available)
        {
            return null;
        }

        if (await contacts.SnapshotAsync(contact, null, ct) is { PriceGroup: { Length: > 0 } priceGroup })
        {
            return priceGroup;
        }

        return (await contacts.FindAsync(contact, ct))?.Group;
    }

    /// <summary>The offer that wins for <paramref name="line"/>: the item's own price (never for what is bought) and the offers of the price sources of the modules that are on.</summary>
    public async Task<PriceOffer?> ChooseAsync(TaxDirection direction, ItemLine line, PriceRequest request, CancellationToken ct)
    {
        var offers = new List<PriceOffer>();
        if (direction == TaxDirection.Output && line.UnitPrice is { } own)
        {
            // the label is the hint of the line: none for the sales price, "Sonderpreis" for a price of quantity, group or period
            offers.Add(new PriceOffer(own, DocumentEditor.ItemSource, line.FromTier ? Text.In(host.Actor.Language, "doc.Price.Tier") : string.Empty, PriceSpecificity.General));
        }

        foreach (var source in RecordParts.Of<PriceSourceDefinition>(modules, host.Actor.CompanyId, d => d.ModuleId))
        {
            var prices = RecordParts.Make<IPriceSource>(services, source.Implementation);
            if (prices.Direction == direction && await prices.ResolveAsync(request, ct) is { } offer)
            {
                offers.Add(offer);
            }
        }

        return DocumentEditor.Choose(offers, settings.Get(DocumentEditor.PriceRuleSetting));
    }
}
