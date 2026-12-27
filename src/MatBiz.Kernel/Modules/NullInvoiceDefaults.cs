using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IInvoiceDefaults"/> while the module <c>invoicing</c> is off in the company (or not installed): net prices, no texts.</summary>
public sealed class NullInvoiceDefaults : IInvoiceDefaults
{
    public DocumentDefaults Invoice => DocumentDefaults.None;
}
