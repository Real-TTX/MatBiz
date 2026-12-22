using System.Text.Json.Serialization;

namespace MatBiz.Domain.Tax;

/// <summary>Which side of a business a tax case belongs to: sales (output tax) or purchases (input tax). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxDirection>))]
public enum TaxDirection
{
    Output,
    Input,
}

/// <summary>How a tax case finds its rate. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxRateRule>))]
public enum TaxRateRule
{
    /// <summary>The rate of the position's rate class at the date of supply, in the country of the profile.</summary>
    ByClass,

    /// <summary>No rate: the document shows no tax (0 %).</summary>
    None,

    /// <summary>The rate of the position's rate class in the country of destination (OSS); the profile needs that country's rates.</summary>
    Destination,
}

/// <summary>The VAT category code of EN 16931 (UNTDID 5305) that a tax case writes into the e-invoice. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaxCategory>))]
public enum TaxCategory
{
    /// <summary>Standard rated (any rate above 0).</summary>
    S,

    /// <summary>Zero rated.</summary>
    Z,

    /// <summary>Exempt from tax.</summary>
    E,

    /// <summary>Reverse charge: the recipient owes the tax.</summary>
    AE,

    /// <summary>Intra-community supply (VAT exempt for EEA intra-community supply).</summary>
    K,

    /// <summary>Free export item, tax not charged.</summary>
    G,

    /// <summary>Services outside scope of tax.</summary>
    O,
}

/// <summary>Whether a supply is goods or a service; several tax cases depend on it. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SupplyKind>))]
public enum SupplyKind
{
    Goods,
    Service,
}

/// <summary>
/// What a tax case needs from the situation of a document (<see cref="TaxEngine.Check"/>). "Buyer" is the partner of the document; on the
/// input side it is the supplier. Stored and sent as text (comma separated names).
/// </summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<TaxRequirement>))]
public enum TaxRequirement
{
    None = 0,

    /// <summary>The company has a plausible VAT ID.</summary>
    SellerVatId = 1 << 0,

    /// <summary>The partner has a plausible VAT ID.</summary>
    BuyerVatId = 1 << 1,

    /// <summary>The partner is a business.</summary>
    BuyerBusiness = 1 << 2,

    /// <summary>The partner is in another member state of the EU (not in the country of the profile).</summary>
    BuyerInEu = 1 << 3,

    /// <summary>The partner is outside the EU.</summary>
    BuyerOutsideEu = 1 << 4,

    /// <summary>The partner is outside the country of the profile.</summary>
    BuyerAbroad = 1 << 5,

    /// <summary>The document names the reason of the exemption.</summary>
    ExemptionReason = 1 << 6,

    /// <summary>The company is a small business (§ 19 UStG).</summary>
    SmallBusiness = 1 << 7,

    /// <summary>The case is chosen per position only, never for a whole document (margin scheme); the document core enforces it.</summary>
    LineOnly = 1 << 8,

    /// <summary>
    /// The partner is not a business (the table of V-03 says "not BuyerBusiness" for <c>oss</c>; flags cannot say "not", so this is a
    /// flag of its own).
    /// </summary>
    BuyerConsumer = 1 << 9,
}
