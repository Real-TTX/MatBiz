using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain;
using MatBiz.Kernel.Settings;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// What a new invoice starts with, from the settings of the module in the company of the one who acts. The days to pay come from the payment terms of
/// the company and the contact (the document core), not from here.
/// </summary>
public sealed class InvoicingDefaults(IModuleSettings<InvoicingModule> settings) : IInvoiceDefaults
{
    /// <summary>Price mode and the texts before and after the lines.</summary>
    public DocumentDefaults Invoice => new(
        Enum.TryParse<PriceMode>(settings.Get(InvoicingModule.PriceModeKey), out var mode) ? mode : PriceMode.Net,
        null,
        settings.Get(InvoicingModule.Introduction),
        settings.Get(InvoicingModule.Terms));
}
