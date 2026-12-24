namespace MatBiz.Web.Areas.Purchasing;

/// <summary>The keys of the tabs the module adds to records.</summary>
public static class PurchasingTabs
{
    /// <summary>"Einkauf" at an item.</summary>
    public const string Item = "purchasing.item";

    /// <summary>"Einkauf" at a supplier.</summary>
    public const string Supplier = "purchasing.supplier";

    /// <summary>"Wareneingang" at an order.</summary>
    public const string Receipts = "purchasing.receipts";

    /// <summary>"Rechnungen" at an order.</summary>
    public const string OrderInvoices = "purchasing.orderInvoices";

    /// <summary>"Eingangsrechnungen" at a supplier.</summary>
    public const string SupplierInvoices = "purchasing.supplierInvoices";
}
