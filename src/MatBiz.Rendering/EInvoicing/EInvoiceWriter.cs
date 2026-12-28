using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using QuestPDF.Fluent;
using s2industries.ZUGFeRD;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// Writes e-invoices after EN 16931 in the syntax UN/CEFACT CII (V-08, taken over from MatBill's <c>EInvoice.Xml</c> and <c>EInvoice.Embed</c>):
/// ZUGFeRD 2.3 in the profile EN 16931 (inside a PDF/A-3) or XRechnung 3.0. It writes the values of <see cref="EInvoiceData"/> as they are:
/// nothing is computed and no tax decided here (<see cref="EInvoiceRules.Check"/> says beforehand whether the values are complete and add up).
/// </summary>
public static class EInvoiceWriter
{
    /// <summary>The name of the XML inside a ZUGFeRD PDF.</summary>
    public const string AttachmentName = "factur-x.xml";

    /// <summary>The type of the XML.</summary>
    public const string ContentType = "application/xml";

    /// <summary>The business process of an XRechnung (BT-23): billing after Peppol BIS 3.</summary>
    public const string BillingProcess = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";

    /// <summary>The unit of a position that is no known one: "one" (C62).</summary>
    public const string DefaultUnit = "C62";

    /// <summary>
    /// The XML of <paramref name="data"/> in <paramref name="profile"/> (UTF-8), its texts cleaned of what XML forbids (<see cref="EInvoiceText"/>).
    /// </summary>
    /// <exception cref="ArgumentException">A country or the currency is none the e-invoice can name (<see cref="EInvoiceRules"/> finds it first).</exception>
    public static byte[] Xml(EInvoiceData data, EInvoiceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(data);
        data = EInvoiceText.Cleaned(data);
        var currency = EInvoiceCurrencies.Of(data.Currency) ?? throw new ArgumentException($"The currency '{data.Currency}' is none an e-invoice can name.", nameof(data));
        var d = InvoiceDescriptor.CreateInvoice(data.Number, Day(data.IssueDate), currency);
        d.Type = data.Kind switch
        {
            EInvoiceKind.CreditNote => InvoiceType.CreditNote,
            EInvoiceKind.Correction => InvoiceType.Correction,
            _ => InvoiceType.Invoice,
        };
        d.ReferenceOrderNo = Clean(data.BuyerReference);
        if (profile == EInvoiceProfile.XRechnung)
        {
            // BT-23, which XRechnung 3.0 asks for (PEPPOL-EN16931-R001)
            d.BusinessProcess = BillingProcess;
        }

        if (Clean(data.OrderReference) is { } order)
        {
            d.SetBuyerOrderReferenceDocument(order, null);
        }

        if (Clean(data.SalesOrderReference) is { } salesOrder)
        {
            d.SellerOrderReferencedDocument = new SellerOrderReferencedDocument { ID = salesOrder };
        }

        if (Clean(data.CorrectedInvoiceNumber) is { } corrected)
        {
            d.AddInvoiceReferencedDocument(corrected, data.CorrectedInvoiceDate is { } date ? Day(date) : null);
        }

        foreach (var note in data.Notes)
        {
            d.AddNote(note);
        }

        // "not subject to VAT" names no VAT id of either side (BR-O-02)
        var outsideScope = data.Taxes.Any(t => t.Category == EInvoiceCategory.O) || data.Lines.Any(l => l.Category == EInvoiceCategory.O);
        Seller(d, data.Seller, outsideScope);
        Buyer(d, data.Buyer, outsideScope);
        DeliverTo(d, data);

        if (data.SupplyDate is { } supply)
        {
            d.ActualDeliveryDate = Day(supply);
        }

        if (data.PeriodStart is { } start && data.PeriodEnd is { } end)
        {
            d.BillingPeriodStart = Day(start);
            d.BillingPeriodEnd = Day(end);
        }

        var texts = EInvoiceTexts.For(data.Language);
        foreach (var line in data.Lines)
        {
            Line(d, line, currency, texts);
        }

        foreach (var allowance in data.Allowances)
        {
            d.AddTradeAllowance(
                basisAmount: allowance.DiscountPercent is null ? null : allowance.BaseAmount,
                currency: currency,
                actualAmount: allowance.Amount,
                chargePercentage: allowance.BaseAmount is null ? null : allowance.DiscountPercent,
                reason: Clean(allowance.Reason) ?? texts.Get("Discount"),
                taxTypeCode: TaxTypes.VAT,
                taxCategoryCode: Category(allowance.Category),
                taxPercent: Rate(allowance.Category, allowance.Percent),
                reasonCode: AllowanceReasonCodes.Discount);
        }

        foreach (var tax in data.Taxes)
        {
            var exempt = tax.Category is not (EInvoiceCategory.S or EInvoiceCategory.Z);
            d.AddApplicableTradeTax(
                basisAmount: tax.Basis,
                percent: Rate(tax.Category, tax.Percent),
                taxAmount: tax.Tax,
                typeCode: TaxTypes.VAT,
                categoryCode: Category(tax.Category),
                exemptionReasonCode: exempt ? ExemptionCode(tax.ExemptionCode) : null,
                exemptionReason: exempt ? Clean(tax.ExemptionReason) : null);
        }

        var t = data.Totals;
        d.SetTotals(
            lineTotalAmount: t.LineTotal,
            chargeTotalAmount: 0m,
            allowanceTotalAmount: t.AllowanceTotal,
            taxBasisAmount: t.TaxBasis,
            taxTotalAmount: t.TaxTotal,
            grandTotalAmount: t.GrandTotal,
            totalPrepaidAmount: 0m,
            duePayableAmount: t.DuePayable,
            roundingAmount: t.Rounding == 0m ? null : t.Rounding);

        Payment(d, data, texts);

        using var stream = new MemoryStream();
        d.Save(stream, ZUGFeRDVersion.Version23, profile == EInvoiceProfile.XRechnung ? Profile.XRechnung : Profile.Comfort, ZUGFeRDFormats.CII);
        return data.Allowances.Any(a => a.Category == EInvoiceCategory.O) ? WithoutRateOfOutsideScope(stream.ToArray()) : stream.ToArray();
    }

    /// <summary>
    /// A discount of "not subject to VAT" names no rate (BR-O-06), but the library writes one for every discount of the document: the rate goes
    /// out of the tax of such a discount, the category code (BR-32) stays.
    /// </summary>
    private static byte[] WithoutRateOfOutsideScope(byte[] xml)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var document = XDocument.Load(new MemoryStream(xml), LoadOptions.PreserveWhitespace);
        var rates = document.Descendants(ram + "SpecifiedTradeAllowanceCharge")
            .Where(a => a.Parent?.Name == ram + "ApplicableHeaderTradeSettlement")
            .Select(a => a.Element(ram + "CategoryTradeTax"))
            .Where(t => t?.Element(ram + "CategoryCode")?.Value == "O")
            .Select(t => t!.Element(ram + "RateApplicablePercent"))
            .OfType<XElement>()
            .ToList();
        foreach (var rate in rates)
        {
            if (rate.PreviousNode is XText space && string.IsNullOrWhiteSpace(space.Value))
            {
                space.Remove();
            }

            rate.Remove();
        }

        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
        {
            document.Save(writer);
        }

        return output.ToArray();
    }

    /// <summary>
    /// Puts <paramref name="xml"/> into <paramref name="pdfA3"/> (a PDF/A-3b, drawn with <c>pdfA</c> on) as the Factur-X attachment
    /// <see cref="AttachmentName"/> with the relationship <c>Alternative</c> and the XMP metadata the standard asks for. It works in a folder under
    /// the temporary path and removes it afterwards.
    /// </summary>
    public static byte[] Embed(byte[] pdfA3, byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(pdfA3);
        ArgumentNullException.ThrowIfNull(xml);
        RenderingSetup.Configure();
        var folder = Path.Combine(Path.GetTempPath(), "matbiz-zugferd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var source = Path.Combine(folder, "invoice.pdf");
            var xmlPath = Path.Combine(folder, AttachmentName);
            var target = Path.Combine(folder, "zugferd.pdf");
            File.WriteAllBytes(source, pdfA3);
            File.WriteAllBytes(xmlPath, xml);
            DocumentOperation.LoadFile(source)
                .AddAttachment(new DocumentOperation.DocumentAttachment
                {
                    Key = AttachmentName,
                    FilePath = xmlPath,
                    AttachmentName = AttachmentName,
                    MimeType = "text/xml",
                    Description = "Factur-X Invoice",
                    Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative,
                    CreationDate = DateTime.UtcNow,
                    ModificationDate = DateTime.UtcNow,
                })
                .ExtendMetadata(XmpMetadata)
                .Save(target);
            return File.ReadAllBytes(target);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // a temporary folder that stays is no harm
            }
            catch (UnauthorizedAccessException)
            {
                // nor is one the system holds a moment longer
            }
        }
    }

    /// <summary>
    /// The unit of a position as the code of UN/ECE Recommendation 20: a code itself (<c>HUR</c>), a German or English word (<c>Std</c>,
    /// <c>Stunde</c>, <c>hour</c> → <c>HUR</c>), anything else <see cref="DefaultUnit"/> (C62, "one").
    /// </summary>
    public static string Unit(string? unit)
    {
        var text = (unit ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return DefaultUnit;
        }

        if (Units.TryGetValue(text.TrimEnd('.').ToLowerInvariant(), out var code))
        {
            return code;
        }

        // a code given as such (upper case letters and digits, as the list of Recommendation 20 has them), only when the library has it by name:
        // a number alone ("10", "500") is no code
        return UnitOf(text) is not null ? text : DefaultUnit;
    }

    /// <summary>The member of the library for a code (<c>HUR</c>; a code that starts with a digit by its name with an underscore); null for none.</summary>
    private static QuantityCodes? UnitOf(string code)
    {
        if (code.Length is < 2 or > 3 || !code.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)) || !code.Any(char.IsAsciiLetterUpper))
        {
            return null;
        }

        var name = char.IsAsciiDigit(code[0]) ? "_" + code : code;
        return Enum.GetNames<QuantityCodes>().Contains(name, StringComparer.Ordinal) ? Enum.Parse<QuantityCodes>(name) : null;
    }

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["stk"] = "H87", ["st"] = "H87", ["st\u00fcck"] = "H87", ["stueck"] = "H87", ["pcs"] = "H87", ["pc"] = "H87", ["piece"] = "H87", ["pieces"] = "H87",
        ["std"] = "HUR", ["h"] = "HUR", ["stunde"] = "HUR", ["stunden"] = "HUR", ["hour"] = "HUR", ["hours"] = "HUR", ["hrs"] = "HUR",
        ["min"] = "MIN", ["minute"] = "MIN", ["minuten"] = "MIN", ["minutes"] = "MIN",
        ["tag"] = "DAY", ["tage"] = "DAY", ["day"] = "DAY", ["days"] = "DAY",
        ["woche"] = "WEE", ["wochen"] = "WEE", ["week"] = "WEE", ["weeks"] = "WEE",
        ["monat"] = "MON", ["monate"] = "MON", ["month"] = "MON", ["months"] = "MON",
        ["jahr"] = "ANN", ["jahre"] = "ANN", ["year"] = "ANN", ["years"] = "ANN",
        ["pauschal"] = "LS", ["pauschale"] = "LS", ["psch"] = "LS", ["pausch"] = "LS", ["lump sum"] = "LS", ["flat"] = "LS",
        ["kg"] = "KGM", ["g"] = "GRM", ["t"] = "TNE", ["tonne"] = "TNE",
        ["m"] = "MTR", ["meter"] = "MTR", ["lfm"] = "MTR", ["running metre"] = "MTR", ["km"] = "KMT", ["cm"] = "CMT", ["mm"] = "MMT",
        ["m2"] = "MTK", ["m\u00b2"] = "MTK", ["qm"] = "MTK", ["m3"] = "MTQ", ["m\u00b3"] = "MTQ", ["cbm"] = "MTQ",
        ["l"] = "LTR", ["liter"] = "LTR", ["litre"] = "LTR",
        ["kwh"] = "KWH", ["paar"] = "PR", ["pair"] = "PR", ["set"] = "SET", ["satz"] = "SET",
    };

    private static void Seller(InvoiceDescriptor d, EInvoiceParty seller, bool outsideScope)
    {
        var a = seller.Address;
        // without a VAT id (none at all, or none allowed: BR-O-02) the tax number names the seller (BT-29, BR-CO-26)
        var withVatId = !outsideScope && Compact(seller.VatId) is not null;
        var (street, street2) = Lines(a);
        d.SetSeller(seller.Name, a.PostalCode ?? string.Empty, a.City ?? string.Empty, street, Country(a.Country), withVatId ? null : Clean(seller.TaxNumber), null, null);
        d.Seller.Street2 = street2;
        if (!outsideScope && Compact(seller.VatId) is { } vat)
        {
            d.AddSellerTaxRegistration(vat, TaxRegistrationSchemeID.VA);
        }

        if (Clean(seller.TaxNumber) is { } taxNumber)
        {
            d.AddSellerTaxRegistration(taxNumber, TaxRegistrationSchemeID.FC);
        }

        if (Clean(seller.ContactName) is not null || Clean(seller.Phone) is not null || Clean(seller.Email) is not null)
        {
            d.SetSellerContact(name: Clean(seller.ContactName) ?? string.Empty, orgunit: string.Empty, emailAddress: Clean(seller.Email) ?? string.Empty, phoneno: Clean(seller.Phone) ?? string.Empty, faxno: string.Empty);
        }

        if (Clean(seller.ElectronicAddress) is { } address)
        {
            d.SetSellerElectronicAddress(address, ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
        }
    }

    private static void Buyer(InvoiceDescriptor d, EInvoiceParty buyer, bool outsideScope)
    {
        var a = buyer.Address;
        var (street, street2) = Lines(a);
        d.SetBuyer(buyer.Name, a.PostalCode ?? string.Empty, a.City ?? string.Empty, street, Country(a.Country), Clean(buyer.Id), null, null, null);
        d.Buyer.Street2 = street2;
        if (!outsideScope && Compact(buyer.VatId) is { } vat)
        {
            d.AddBuyerTaxRegistration(vat, TaxRegistrationSchemeID.VA);
        }

        if (Clean(buyer.ContactName) is not null || Clean(buyer.Phone) is not null || Clean(buyer.Email) is not null)
        {
            d.SetBuyerContact(name: Clean(buyer.ContactName) ?? string.Empty, orgunit: string.Empty, emailAddress: Clean(buyer.Email) ?? string.Empty, phoneno: Clean(buyer.Phone) ?? string.Empty, faxno: string.Empty);
        }

        if (Clean(buyer.ElectronicAddress) is { } address)
        {
            d.SetBuyerElectronicAddress(address, ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
        }
    }

    /// <summary>The place of delivery; an intra-community supply always names one (BR-IC-12: its country), the buyer's address when none is given.</summary>
    private static void DeliverTo(InvoiceDescriptor d, EInvoiceData data)
    {
        var place = data.DeliverTo;
        if (place is null && data.Taxes.Any(t => t.Category == EInvoiceCategory.K))
        {
            place = data.Buyer.Address with { Name = data.Buyer.Name };
        }

        if (place is null)
        {
            return;
        }

        d.ShipTo = new Party
        {
            Name = Clean(place.Name) ?? data.Buyer.Name,
            Street = Lines(place).Street,
            Street2 = Lines(place).Street2,
            Postcode = Clean(place.PostalCode) ?? string.Empty,
            City = Clean(place.City) ?? string.Empty,
            Country = Country(place.Country),
        };
    }

    private static void Line(InvoiceDescriptor d, EInvoiceLine line, CurrencyCodes currency, EInvoiceTexts texts)
    {
        // a negative price becomes a negative quantity (BR-27: the price is never negative); the amount stays as it is
        var (quantity, price) = line.NetUnitPrice < 0m ? (-line.Quantity, -line.NetUnitPrice) : (line.Quantity, line.NetUnitPrice);
        var item = d.AddTradeLineItem(
            lineID: line.Id,
            name: line.Name,
            netUnitPrice: price,
            description: Clean(line.Description),
            unitCode: UnitOf(Unit(line.Unit)) ?? QuantityCodes.C62,
            unitQuantity: null,
            grossUnitPrice: null,
            billedQuantity: quantity,
            lineTotalAmount: line.Net,
            taxType: TaxTypes.VAT,
            categoryCode: Category(line.Category),
            taxPercent: Rate(line.Category, line.Percent),
            sellerAssignedID: Clean(line.ItemNumber));
        if (line.DiscountAmount != 0m)
        {
            // basis and percent only together (PEPPOL-EN16931-R041/R042), and only when they give the amount (R040, EInvoiceRules)
            var percent = line.DiscountPercent == 0m ? (decimal?)null : line.DiscountPercent;
            item.AddSpecifiedTradeAllowance(
                currency,
                percent is null ? null : line.Net + line.DiscountAmount,
                line.DiscountAmount,
                percent,
                texts.Get("Discount"),
                AllowanceReasonCodes.Discount);
        }
    }

    /// <summary>
    /// The terms with the due date, the cash discount as the line the XRechnung asks for (BR-DE-18: <c>#SKONTO#TAGE=14#PROZENT=2.00#</c>, which
    /// ZUGFeRD in the profile EN 16931 reads too), and the accounts to pay to by SEPA credit transfer.
    /// </summary>
    private static void Payment(InvoiceDescriptor d, EInvoiceData data, EInvoiceTexts texts)
    {
        var terms = data.PaymentTerms;
        var text = new StringBuilder();
        if (Clean(terms?.Text) is { } given)
        {
            text.Append(given);
        }

        if (terms is { CashDiscountPercent: > 0m })
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(CultureInfo.InvariantCulture, $"#SKONTO#TAGE={terms.CashDiscountDays}#PROZENT={terms.CashDiscountPercent:0.00}#\n");
        }

        // the library always writes a description, and an empty one is refused (PEPPOL-EN16931-R008): a due date without terms gets the words
        // "Zahlbar bis …" when something is to be paid (BR-CO-25), and is left out when nothing is (a cancellation)
        if (text.Length == 0 && data.DueDate is { } until && data.Totals.DuePayable > 0m)
        {
            text.Append(texts.Get("PayUntil", DocFmt.For(texts.Language).Date(until)));
        }

        if (text.Length > 0)
        {
            d.AddTradePaymentTerms(text.ToString(), data.DueDate is { } due ? Day(due) : null);
        }

        var accounts = data.BankAccounts.Where(b => Compact(b.Iban) is not null).ToList();
        if (accounts.Count == 0)
        {
            return;
        }

        // SEPA (58) is for EUR only; a transfer in another currency (CHF, X-04) is a credit transfer outside SEPA (30)
        var sepa = string.Equals(data.Currency, "EUR", StringComparison.OrdinalIgnoreCase);
        d.SetPaymentMeans(sepa ? PaymentMeansTypeCodes.SEPACreditTransfer : PaymentMeansTypeCodes.CreditTransferNonSEPA, texts.Get("CreditTransfer"));
        if (Clean(data.PaymentReference) is { } reference)
        {
            d.PaymentReference = reference;
        }

        foreach (var account in accounts)
        {
            d.AddCreditorFinancialAccount(Compact(account.Iban)!, Compact(account.Bic), bankName: Clean(account.BankName), name: Clean(account.AccountHolder) ?? data.Seller.Name);
        }
    }

    /// <summary>
    /// Street and addition as the library wants them: it writes its <c>Street2</c> as the first line (BT-35/BT-50, LineOne) and its <c>Street</c> as
    /// the second (BT-36/BT-51, LineTwo) as soon as both are given (InvoiceDescriptor23CIIWriter in 18.0.1). So the street goes into <c>Street2</c>
    /// and the addition into <c>Street</c> when there is an addition; without one the street is the first line.
    /// </summary>
    private static (string Street, string? Street2) Lines(EInvoiceAddress address) =>
        Clean(address.Street2) is { } addition && Clean(address.Street) is { } street ? (addition, street) : (Clean(address.Street) ?? Clean(address.Street2) ?? string.Empty, null);

    private static TaxCategoryCodes Category(EInvoiceCategory category) => category switch
    {
        EInvoiceCategory.S => TaxCategoryCodes.S,
        EInvoiceCategory.Z => TaxCategoryCodes.Z,
        EInvoiceCategory.E => TaxCategoryCodes.E,
        EInvoiceCategory.AE => TaxCategoryCodes.AE,
        EInvoiceCategory.K => TaxCategoryCodes.K,
        EInvoiceCategory.G => TaxCategoryCodes.G,
        EInvoiceCategory.O => TaxCategoryCodes.O,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
    };

    /// <summary>The rate as written: only the standard rate has one above 0 (a reverse charge shows 0 %, the buyer works out the tax).</summary>
    private static decimal Rate(EInvoiceCategory category, decimal percent) => category == EInvoiceCategory.S ? percent : 0m;

    /// <summary>A VATEX code (<c>VATEX-EU-AE</c>) as the library knows it; null when it knows none.</summary>
    private static TaxExemptionReasonCodes? ExemptionCode(string? code) =>
        Clean(code) is { } c && Enum.TryParse<TaxExemptionReasonCodes>(c.Replace('-', '_'), ignoreCase: true, out var parsed) ? parsed : null;

    /// <summary>The country of the library; never a fallback: a code it cannot express is refused (<see cref="EInvoiceRules"/> names it before).</summary>
    private static CountryCodes Country(string? iso) =>
        EInvoiceCountries.Of(iso) ?? throw new ArgumentException($"The country '{iso}' is none an e-invoice can name.", nameof(iso));

    private static DateTime Day(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Compact(string? text) => Clean(text)?.Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>The XMP extension of Factur-X / ZUGFeRD 2 (profile EN 16931), as the PDF/A validators want it.</summary>
    private const string XmpMetadata = """
        <rdf:Description xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#" rdf:about="">
            <fx:ConformanceLevel>EN 16931</fx:ConformanceLevel>
            <fx:DocumentType>INVOICE</fx:DocumentType>
            <fx:DocumentFileName>factur-x.xml</fx:DocumentFileName>
            <fx:Version>1.0</fx:Version>
        </rdf:Description>
        <rdf:Description xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" rdf:about="">
        <pdfaExtension:schemas>
            <rdf:Bag>
                <rdf:li rdf:parseType="Resource">
                    <pdfaSchema:schema>ZUGFeRD PDFA Extension Schema</pdfaSchema:schema>
                    <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
                    <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                    <pdfaSchema:property>
                        <rdf:Seq>
                            <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentFileName</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>name of the embedded XML invoice file</pdfaProperty:description></rdf:li>
                            <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentType</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>INVOICE</pdfaProperty:description></rdf:li>
                            <rdf:li rdf:parseType="Resource"><pdfaProperty:name>Version</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The actual version of the ZUGFeRD XML schema</pdfaProperty:description></rdf:li>
                            <rdf:li rdf:parseType="Resource"><pdfaProperty:name>ConformanceLevel</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The selected ZUGFeRD profile completeness</pdfaProperty:description></rdf:li>
                        </rdf:Seq>
                    </pdfaSchema:property>
                </rdf:li>
            </rdf:Bag>
        </pdfaExtension:schemas>
        </rdf:Description>
        """;
}
