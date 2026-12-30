using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Domain.Pricing;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// The price lists of a customer for the editor of a sales document (V-05). It gets the price whoever writes the document, for everybody sells at the agreed price; the
/// name of the list only shows to whoever may read price lists. What the company buys never asks it (<see cref="IPriceSource.Direction"/>).
/// </summary>
internal sealed class PricelistPriceSource(PricelistsScope scope) : IPriceSource
{
    /// <summary>What <see cref="FindAsync"/> found.</summary>
    /// <param name="Price">The price in the mode asked for.</param>
    /// <param name="ListName">The name of the list.</param>
    internal sealed record Found(PriceListPrice Price, string ListName);

    public async Task<PriceOffer?> ResolveAsync(PriceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await FindAsync(scope, request, ct) is { } found ? OfferOf(scope, found) : null;
    }

    internal static PriceOffer OfferOf(PricelistsScope scope, Found found) => new(
        found.Price.Price,
        PricelistNames.PriceSource,
        scope.Actor.Has(PricelistRights.Read) ? Text.In(scope.Actor.Language, "pricelists.Price.List", found.ListName) : Text.In(scope.Actor.Language, "pricelists.Price.AnyList"),
        found.Price.List.IsForContact ? PriceSpecificity.Contact : PriceSpecificity.Group);

    /// <summary>The price of the lists of the contact and its group in the currency of the document; null for none.</summary>
    internal static async Task<Found?> FindAsync(PricelistsScope scope, PriceRequest request, CancellationToken ct)
    {
        var (contact, group) = (request.ContactId, string.IsNullOrEmpty(request.PriceGroup) ? null : request.PriceGroup);
        if (contact is null && group is null)
        {
            return null;
        }

        var (item, day) = (request.ItemId, request.Day);
        var assigned = await scope.Db.PriceListAssignment.AsNoTracking()
            .Where(a => (contact != null && a.ContactId == contact) || (group != null && a.PriceGroup == group))
            .Select(a => new { a.Rank, IsForContact = a.ContactId != null, List = a.PriceList! })
            .Where(a => a.List.IsActive && a.List.Currency == request.Currency && (a.List.ValidFrom == null || a.List.ValidFrom <= day) && (a.List.ValidTo == null || a.List.ValidTo >= day))
            .ToListAsync(ct);
        if (assigned.Count == 0)
        {
            return null;
        }

        var ids = assigned.Select(a => a.List.Id).Distinct().ToList();
        var steps = (await scope.Db.PriceListLine.AsNoTracking().Where(l => ids.Contains(l.PriceListId) && l.ItemId == item).Select(l => new { l.PriceListId, l.MinQuantity, l.Price }).ToListAsync(ct))
            .ToLookup(l => l.PriceListId, l => new PriceStep(l.MinQuantity, l.Price));
        if (steps.Count == 0 && assigned.All(a => a.List.DiscountPercent is null))
        {
            return null;
        }

        // the item's own price for quantity (of goods taken back that of the same quantity sold), group and day: a list takes its discount off this one, in the currency of the company only. The rate class says how a list in the other mode is turned.
        ItemLine? own;
        try
        {
            own = await scope.Items.LineAsync(new ItemLineRequest(item, Math.Abs(request.Quantity), group, day, request.PriceMode) { SupplyDay = request.SupplyDay }, ct);
        }
        catch (BizException ex) when (ex.Code == "tax_rate_missing")
        {
            own = null;
        }

        var rateClass = own?.RateClass ?? (await scope.Items.FindAsync(item, ct))?.RateClass;
        var percent = (await scope.Taxes.PriceRatesAsync(request.SupplyDay ?? day, ct)).Of(rateClass);
        var price = PriceListRules.Resolve(
            assigned.Select(a => new AssignedPriceList(a.List.AppId, a.List.Code, a.IsForContact, a.Rank, a.List.PriceMode, [.. steps[a.List.Id]])
            {
                IsActive = a.List.IsActive, ValidFrom = a.List.ValidFrom, ValidTo = a.List.ValidTo, DiscountPercent = a.List.DiscountPercent,
            }),
            request.Currency == await scope.CurrencyAsync(ct) ? own?.UnitPrice : null,
            request.Quantity,
            day,
            request.PriceMode,
            percent);
        return price is null ? null : new Found(price, assigned.First(a => a.List.AppId == price.List.Id).List.Name);
    }
}

/// <summary>What a customer pays for an item, asked without a document (<c>GET quote</c>, the tab at the contact).</summary>
public sealed class PriceQuoteService
{
    /// <summary>The source of the item's own price.</summary>
    public const string ItemSource = "items.item";

    // the setting of the document core that chooses between the prices of the sources (V-05)
    private const string PriceRule = "doc.priceRule";

    private const string Lowest = "lowest";

    private readonly PricelistsScope _scope;

    private readonly IKernelSettings _settings;

    internal PriceQuoteService(PricelistsScope scope, IKernelSettings settings)
    {
        _scope = scope;
        _settings = settings;
    }

    /// <summary>
    /// The price a new line of a sales document in the currency of the company would have: the price list or the item's own price, whichever the setting
    /// <c>doc.priceRule</c> takes. Prices of other modules are not in it.
    /// </summary>
    /// <param name="contactId">The customer.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="quantity">The quantity, above 0.</param>
    /// <param name="day">The day of the document; null for today.</param>
    /// <param name="mode">Net or gross.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>invalid_quantity</c>, <c>tax_rate_missing</c>.</exception>
    public async Task<PriceQuoteDto> QuoteAsync(Guid contactId, Guid itemId, decimal quantity, DateOnly? day = null, PriceMode mode = PriceMode.Net, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        if (quantity is <= 0m or > PriceListService.MaxQuantity)
        {
            throw PricelistError.Of("invalid_quantity", "pricelists.Error.Quantity", nameof(PriceQuoteDto.Quantity));
        }

        if (await _scope.Contacts.FindAsync(contactId, ct) is null)
        {
            throw PricelistError.ContactNotFound();
        }

        var on = day ?? await _scope.TodayAsync(ct);
        var (group, currency) = (await _scope.PriceGroupAsync(contactId, ct), await _scope.CurrencyAsync(ct));
        var own = (await _scope.Items.LineAsync(new ItemLineRequest(itemId, quantity, group, on, mode), ct) ?? throw PricelistError.ItemNotFound()).UnitPrice;
        var found = await PricelistPriceSource.FindAsync(_scope, new PriceRequest(contactId, itemId, quantity, on, mode, currency, group), ct);
        var listWins = found is not null && (own is null || _settings.Get(PriceRule) != Lowest || found.Price.Price <= own);
        return new PriceQuoteDto
        {
            ContactId = contactId,
            ItemId = itemId,
            Quantity = quantity,
            Day = on,
            Currency = currency,
            PriceMode = mode,
            Price = listWins ? found!.Price.Price : own,
            Source = listWins ? PricelistNames.PriceSource : own is null ? null : ItemSource,
            Label = listWins ? PricelistPriceSource.OfferOf(_scope, found!).Label : null,
            PriceListId = listWins ? found!.Price.List.Id : null,
            ItemPrice = own,
        };
    }
}
