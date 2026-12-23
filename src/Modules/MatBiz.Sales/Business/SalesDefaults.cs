using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Kernel.Settings;

namespace MatBiz.Sales.Business;

/// <summary>What a new quote or order starts with, from the settings of the module in the company of the one who acts.</summary>
public sealed class SalesDefaults(IModuleSettings<SalesModule> settings)
{
    /// <summary>The defaults of <paramref name="typeId"/>: price mode and texts; a quote also holds for the days of <see cref="SalesModule.QuoteValidDays"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="typeId"/> is no type of this module.</exception>
    public DocumentDefaults For(string typeId)
    {
        var mode = Enum.TryParse<PriceMode>(settings.Get(SalesModule.PriceModeKey), out var chosen) ? chosen : PriceMode.Net;
        return typeId switch
        {
            SalesDocuments.Quote => new DocumentDefaults(
                mode,
                settings.GetInt(SalesModule.QuoteValidDays, SalesModule.DefaultValidDays),
                settings.Get(SalesModule.QuoteIntro),
                settings.Get(SalesModule.QuoteClosing)),
            SalesDocuments.Order => new DocumentDefaults(mode, null, settings.Get(SalesModule.OrderIntro), settings.Get(SalesModule.OrderClosing)),
            _ => throw new ArgumentException($"'{typeId}' is no document type of the module sales.", nameof(typeId)),
        };
    }
}
