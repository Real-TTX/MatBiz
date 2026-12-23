using MatBiz.Rendering.EInvoicing;
using static MatBiz.Rendering.Tests.EInvoiceSamples;

namespace MatBiz.Rendering.Tests;

/// <summary>The checks before an e-invoice is written (V-08).</summary>
public sealed class EInvoiceRulesTests
{
    [Fact]
    public void A_complete_invoice_has_no_findings_in_either_profile()
    {
        Assert.Empty(EInvoiceRules.Check(Standard(), EInvoiceProfile.XRechnung));
        Assert.Empty(EInvoiceRules.Check(Standard(), EInvoiceProfile.ZugferdEn16931));
    }

    [Fact]
    public void An_XRechnung_without_buyer_reference_is_refused()
    {
        var data = Standard() with { BuyerReference = null };
        var finding = Assert.Single(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));
        Assert.Equal(EInvoiceFindings.BuyerReferenceMissing, finding.Code);
        Assert.Equal("BuyerReference", finding.Field);
        Assert.Contains("Leitweg-ID", finding.Text("de"), StringComparison.Ordinal);
        Assert.Contains("buyer reference", finding.Text("en"), StringComparison.Ordinal);

        // ZUGFeRD needs none
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931));
    }

    [Fact]
    public void An_XRechnung_needs_the_contact_the_addresses_and_an_account()
    {
        var data = Standard() with
        {
            Seller = Seller() with { ContactName = null, Phone = " ", Email = null, ElectronicAddress = null },
            Buyer = Buyer() with { ElectronicAddress = null },
            BankAccounts = [],
        };
        Assert.Equal(
            [
                EInvoiceFindings.SellerContactMissing, EInvoiceFindings.SellerPhoneMissing, EInvoiceFindings.SellerEmailMissing,
                EInvoiceFindings.SellerElectronicAddressMissing, EInvoiceFindings.BuyerElectronicAddressMissing, EInvoiceFindings.BankAccountMissing,
            ],
            EInvoiceRules.Check(data, EInvoiceProfile.XRechnung).Select(f => f.Code));
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931));

        // the address of the buyer travels in the document (its snapshot of the contact), so the text sends there
        var buyerAddress = EInvoiceRules.Check(data, EInvoiceProfile.XRechnung).Single(f => f.Code == EInvoiceFindings.BuyerElectronicAddressMissing);
        Assert.Contains("im Beleg", buyerAddress.Text("de"), StringComparison.Ordinal);
        Assert.Contains("in the document", buyerAddress.Text("en"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_mandatory_values_of_both_sides_are_found()
    {
        var data = Standard() with
        {
            Number = " ",
            Seller = Seller() with { VatId = null, TaxNumber = null, Address = new EInvoiceAddress("Weg 1", null, null, "Mannheim", "DE") },
            Buyer = Buyer() with { Name = "", Address = new EInvoiceAddress("Rathausplatz 1", null, null, "Musterhausen", "DE") },
        };
        Assert.Equal(
            [
                EInvoiceFindings.NumberMissing, EInvoiceFindings.SellerAddressMissing, EInvoiceFindings.SellerTaxIdMissing,
                EInvoiceFindings.BuyerNameMissing, EInvoiceFindings.BuyerAddressMissing,
            ],
            EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931).Select(f => f.Code));
    }

    /// <summary>BR-CO-25: whoever is to pay something is told by when, or how.</summary>
    [Fact]
    public void An_amount_to_pay_needs_a_day_or_terms()
    {
        var data = Standard() with { DueDate = null, PaymentTerms = null };
        foreach (var profile in new[] { EInvoiceProfile.ZugferdEn16931, EInvoiceProfile.XRechnung })
        {
            var finding = Assert.Single(EInvoiceRules.Check(data, profile));
            Assert.Equal(("einvoice_payment_terms_missing", "PaymentTerms"), (finding.Code, finding.Field));
            Assert.NotEqual(finding.TextKey, finding.Text("de"));
            Assert.Single(EInvoiceRules.Check(data with { PaymentTerms = new EInvoicePaymentTerms(" ") }, profile));
            Assert.Empty(EInvoiceRules.Check(data with { PaymentTerms = new EInvoicePaymentTerms("Wird verrechnet.") }, profile));
            Assert.Empty(EInvoiceRules.Check(data with { DueDate = new DateOnly(2027, 1, 5) }, profile));
        }
    }

    [Fact]
    public void Intra_community_supply_needs_both_vat_ids()
    {
        var data = Standard() with
        {
            Buyer = Buyer() with { Address = new EInvoiceAddress("Ring 2", null, "1010", "Wien", "AT"), VatId = null },
            Lines = [Line(1, "Verst\u00e4rker", 2, 500m, 1000m, EInvoiceCategory.K, 0m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.K, 0m, 1000m, 0m, "Steuerfreie innergemeinschaftliche Lieferung", "VATEX-EU-IC")],
            Totals = new EInvoiceTotals(1000m, 0m, 1000m, 0m, 1000m, 1000m),
        };
        var finding = Assert.Single(EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal(EInvoiceFindings.IntraCommunityVatIdsMissing, finding.Code);
        Assert.Equal("Buyer.VatId", finding.Field);

        var noSellerId = data with { Seller = Seller() with { VatId = null }, Buyer = data.Buyer with { VatId = "ATU12345678" } };
        Assert.Equal("Seller.VatId", Assert.Single(EInvoiceRules.Check(noSellerId, EInvoiceProfile.ZugferdEn16931)).Field);

        Assert.Empty(EInvoiceRules.Check(data with { Buyer = data.Buyer with { VatId = "ATU12345678" } }, EInvoiceProfile.ZugferdEn16931));
    }

    [Fact]
    public void Totals_that_do_not_add_up_are_found()
    {
        var data = Standard() with
        {
            Lines = [Line(1, "Verst\u00e4rker", 2, 500m, 1000m), Line(2, "Einmessen", 3, 100m, 299m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 1300m, 250m), new EInvoiceTax(EInvoiceCategory.Z, 0m, 0m, 0m)],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 247m, 1548m, 1547m),
        };
        var findings = EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931);
        Assert.Equal(
            [
                (EInvoiceFindings.LineTotalMismatch, "Totals.LineTotal"),
                (EInvoiceFindings.TaxBasisMismatch, "Taxes.Basis"),
                (EInvoiceFindings.TaxAmountMismatch, "Taxes.Tax"),
                (EInvoiceFindings.TotalsMismatch, "Totals.TaxTotal"),
                (EInvoiceFindings.TotalsMismatch, "Totals.GrandTotal"),
                (EInvoiceFindings.TotalsMismatch, "Totals.DuePayable"),
            ],
            findings.Select(f => (f.Code, f.Field!)));
        Assert.Contains("1299.00", findings[0].Text("en"), StringComparison.Ordinal);

        // a category without its line of tax
        var missing = Standard() with { Lines = [.. Standard().Lines, Line(3, "Buch", 1, 0m, 0m, percent: 7m)] };
        Assert.Equal(EInvoiceFindings.TaxMissing, Assert.Single(EInvoiceRules.Check(missing, EInvoiceProfile.ZugferdEn16931)).Code);
    }

    [Fact]
    public void An_exempt_category_needs_its_reason_and_outside_scope_stands_alone()
    {
        var exempt = Standard() with
        {
            Lines = [Line(1, "Kurs", 1, 1300m, 1300m, EInvoiceCategory.E, 0m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.E, 0m, 1300m, 0m)],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 0m, 1300m, 1300m),
        };
        Assert.Equal(EInvoiceFindings.ExemptionReasonMissing, Assert.Single(EInvoiceRules.Check(exempt, EInvoiceProfile.ZugferdEn16931)).Code);

        var mixed = Standard() with
        {
            Lines = [Line(1, "Ger\u00e4t", 1, 1000m, 1000m), Line(2, "Montage im Ausland", 1, 300m, 300m, EInvoiceCategory.O, 0m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 1000m, 190m), new EInvoiceTax(EInvoiceCategory.O, 0m, 300m, 0m, "Nicht steuerbar")],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 190m, 1490m, 1490m),
        };
        Assert.Equal(EInvoiceFindings.OutsideScopeMixed, Assert.Single(EInvoiceRules.Check(mixed, EInvoiceProfile.ZugferdEn16931)).Code);
    }
}
