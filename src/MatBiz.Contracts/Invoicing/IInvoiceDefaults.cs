using MatBiz.Contracts.Documents;

namespace MatBiz.Contracts.Invoicing;

/// <summary>
/// What a new invoice starts with in the company of the actor (E-09): the standard texts and the price mode of the settings of the module <c>invoicing</c>, the same the
/// editor of an invoice begins with. A module that makes a draft gives them to <c>IDocumentEditor.NewAsync</c>. While the module is off there are none.
/// </summary>
public interface IInvoiceDefaults
{
    /// <summary>Price mode and the texts before and after the lines.</summary>
    DocumentDefaults Invoice { get; }
}
