using System.Text;
using System.Xml.Linq;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using s2industries.ZUGFeRD;
using UglyToad.PdfPig;

namespace MatBiz.Tests.Documents;

/// <summary>The e-invoice at the issue (V-08), at <c>test.bill</c> (a type with <c>SupportsEInvoice</c>): checked, written, stored, never changed.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class EInvoiceIssueTests(DocumentsFactory app)
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    [DatabaseFact]
    public async Task An_issued_document_is_a_zugferd_e_invoice_and_its_xml_reads_back()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var issued = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.Zugferd, (1m, 100m)));

        var pdf = await OutputAsync(company, o => o.PdfAsync(issued.Id));
        var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        using (var document = PdfDocument.Open(pdf.Content))
        {
            Assert.True(document.Advanced.TryGetEmbeddedFiles(out var files));
            var attached = Assert.Single(files, f => f.Name == "factur-x.xml");
            Assert.Contains("CrossIndustryInvoice", Encoding.UTF8.GetString([.. attached.Bytes]), StringComparison.Ordinal);
            Assert.Equal(xml.Content, attached.Bytes.ToArray());
        }

        Assert.Contains("urn:cen.eu:en16931:2017", Encoding.UTF8.GetString(xml.Content), StringComparison.Ordinal);
        Keep("kernel-zugferd", xml.Content);
        KeepPdf("kernel-zugferd", pdf.Content);
        Assert.Equal("application/xml", xml.ContentType);
        Assert.EndsWith(issued.Number + ".xml", xml.FileName, StringComparison.Ordinal);
        using (var stream = new MemoryStream(xml.Content))
        {
            var read = InvoiceDescriptor.Load(stream);
            Assert.Equal(issued.Number, read.InvoiceNo);
            Assert.Equal(119m, read.GrandTotalAmount);
            Assert.StartsWith("E-Rechnung", read.Seller.Name, StringComparison.Ordinal);
            Assert.Equal("Hafenkneipe", read.Buyer.Name);
        }

        var files2 = await OutputAsync(company, o => o.ArtifactsAsync(issued.Id));
        Assert.Equal(
            [(DocumentArtifactKind.Pdf, ""), (DocumentArtifactKind.PrintModel, ""), (DocumentArtifactKind.Xml, EInvoiceFormats.ZugferdProfile)],
            files2.Select(f => (f.Kind, f.Profile)).OrderBy(f => f.Kind));
        Assert.Equal(xml.Sha256, files2.Single(f => f.Kind == DocumentArtifactKind.Xml).Sha256);

        // the XRechnung: the Leitweg-ID of the contact, the XML on its own, the PDF a copy to read
        var xrechnung = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.XRechnung, (2m, 50m)));
        Assert.Equal("04011000-12345-03", xrechnung.BuyerReference);
        var plain = await OutputAsync(company, o => o.XmlAsync(xrechnung.Id));
        Assert.Contains("xrechnung", Encoding.UTF8.GetString(plain.Content), StringComparison.OrdinalIgnoreCase);
        Keep("kernel-standard", plain.Content);
        using var copy = PdfDocument.Open((await OutputAsync(company, o => o.PdfAsync(xrechnung.Id))).Content);
        Assert.False(copy.Advanced.TryGetEmbeddedFiles(out var none) && none.Count > 0);
    }

    [DatabaseFact]
    public async Task Issuing_stores_the_xml_with_the_number_or_nothing_at_all()
    {
        // no contact person, phone or bank in the master data: an XRechnung cannot be written
        var company = await app.CompanyAsync("E-Rechnung");
        var draft = await DraftAsync(company, EInvoiceFormat.XRechnung, (1m, 100m));

        var refused = await Assert.ThrowsAsync<EInvoiceIncompleteException>(() => app.IssueAsync(company, draft));
        Assert.Equal("einvoice_incomplete", refused.Code);
        Assert.Contains("einvoice_seller_contact_missing", refused.Field, StringComparison.Ordinal);
        Assert.Contains(refused.Findings, f => f.Code == "einvoice_bank_account_missing" && f.Text.Length > 0);

        var still = await app.DocsAsync(company, d => d.GetAsync(draft.Id));
        Assert.Equal((DocumentPhase.Draft, (string?)null), (still!.Phase, still.Number));
        Assert.Equal(0, await ArtifactCountAsync(company, draft.Id));
        var noXml = await Assert.ThrowsAsync<BizException>(() => OutputAsync(company, o => o.XmlAsync(draft.Id)));
        Assert.Equal("no_einvoice", noXml.Code);

        // with the master data complete: the first number, and the XML beside the PDF
        await MasterDataAsync(company);
        var issued = await app.IssueAsync(company, still);
        Assert.Equal("TB-0001", issued.Number);
        Assert.Equal(3, await ArtifactCountAsync(company, draft.Id));
        Assert.Contains("TB-0001", Encoding.UTF8.GetString((await OutputAsync(company, o => o.XmlAsync(issued.Id))).Content), StringComparison.Ordinal);

        // a document issued without e-invoice has none
        var pdfOnly = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.None, (1m, 10m)));
        Assert.Equal("no_einvoice", (await Assert.ThrowsAsync<BizException>(() => OutputAsync(company, o => o.XmlAsync(pdfOnly.Id)))).Code);
        Assert.Equal(2, await ArtifactCountAsync(company, pdfOnly.Id));
    }

    [DatabaseFact]
    public async Task The_stored_xml_never_changes()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var issued = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.XRechnung, (3m, 20m)));

        var first = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        var second = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Assert.Equal(first.Content, second.Content);
        Assert.Equal(first.Sha256, second.Sha256);

        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await companies.SaveAsync(master.Id, master.ToInput() with { Name = master.Name + " neu", ContactName = "Jemand anders", Street = "Neuer Weg 2" }, master.Revision);
        });

        var later = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Assert.Equal(first.Content, later.Content);
        Assert.Equal(first.Sha256, later.Sha256);
        Assert.DoesNotContain("Jemand anders", Encoding.UTF8.GetString(later.Content), StringComparison.Ordinal);

        // the stored row refuses every change
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var xml = await db.Set<DocumentArtifact>().FirstAsync(a => a.DocumentAppId == issued.Id && a.Kind == DocumentArtifactKind.Xml);
            xml.Content = [1, 2, 3];
            await db.SaveChangesAsync();
        }));
    }

    [DatabaseFact]
    public async Task A_gross_document_with_a_discount_and_its_cancellation_are_written_net_and_add_up()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var input = Input(EInvoiceFormat.XRechnung, (2m, 119m), (3m, 10.70m)) with { PriceMode = PriceMode.Gross, DiscountPercent = 10m };
        input = input with { Lines = [input.Lines[0] with { DiscountPercent = 5m }, input.Lines[1] with { RateClass = "reduced" }] };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));

        var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Keep("kernel-gross-discount-two-rates", xml.Content);
        var doc = XDocument.Parse(Encoding.UTF8.GetString(xml.Content));
        var sums = doc.Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single();
        Assert.Equal(issued.Totals.Net, Amount(sums, "TaxBasisTotalAmount"));
        Assert.Equal(issued.Totals.Tax, Amount(sums, "TaxTotalAmount"));
        Assert.Equal(issued.Totals.Gross, Amount(sums, "GrandTotalAmount"));
        Assert.Equal(Amount(sums, "LineTotalAmount") - Amount(sums, "AllowanceTotalAmount"), Amount(sums, "TaxBasisTotalAmount"));
        Assert.Equal(2, doc.Descendants(Ram + "SpecifiedTradeAllowanceCharge").Count(a => a.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement"));

        // the cancellation names the invoice it corrects
        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(issued.Id, new CounterInput()));
        var cancellation = await app.IssueAsync(company, counter);
        var stornoXml = await OutputAsync(company, o => o.XmlAsync(cancellation.Id));
        Keep("kernel-cancellation", stornoXml.Content);
        var storno = XDocument.Parse(Encoding.UTF8.GetString(stornoXml.Content));
        Assert.Equal("384", storno.Descendants(Ram + "TypeCode").First().Value);
        Assert.Equal(issued.Number, storno.Descendants(Ram + "InvoiceReferencedDocument").Single().Element(Ram + "IssuerAssignedID")?.Value);
        Assert.Equal(-issued.Totals.Gross, Amount(storno.Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single(), "GrandTotalAmount"));
    }

    [DatabaseFact]
    public async Task An_amount_discount_goes_back_in_parts_and_every_part_is_an_e_invoice_of_its_own()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        foreach (var mode in new[] { PriceMode.Net, PriceMode.Gross })
        {
            // two rates, a discount as an amount, a Leitweg-ID typed by hand instead of the contact's
            var input = Input(EInvoiceFormat.XRechnung, (3m, 33.33m), (1m, 50m)) with { PriceMode = mode, DiscountAmount = 10m, BuyerReference = "04011000-99999-07" };
            input = input with { Lines = [input.Lines[0], input.Lines[1] with { RateClass = "reduced" }] };
            var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));

            // a correction of one piece, saved once more by a client that says nothing of the Leitweg-ID
            var draft = await app.DocsAsync(company, d => d.CreateCounterAsync(issued.Id, new CounterInput([new CounterLineInput(issued.Lines[0].Id, 1m)])));
            draft = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, Input(EInvoiceFormat.XRechnung) with
            {
                BillingAddress = new DocumentAddressDto { Name = "Jemand anders GmbH", City = "Bremen" },
                Lines = [new DocumentLineInput { Id = draft.Lines[0].Id, Name = "Position 1", Quantity = -1m, Unit = "Stk" }],
            }, draft.Revision));
            Assert.Equal("04011000-99999-07", draft.BuyerReference);
            var part = await app.IssueAsync(company, draft);
            var rest = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(issued.Id, new CounterInput())));
            Assert.Equal(-10m, part.DiscountAmount + rest.DiscountAmount);
            Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(issued.Id)))!.Phase);

            foreach (var (name, document) in new[] { ("invoice", issued), ("correction", part), ("cancellation", rest) })
            {
                var xml = await OutputAsync(company, o => o.XmlAsync(document.Id));
                Keep($"kernel-amount-discount-{mode}-{name}", xml.Content);
                Assert.DoesNotContain("Jemand anders", Encoding.UTF8.GetString(xml.Content), StringComparison.Ordinal);
                var doc = XDocument.Parse(Encoding.UTF8.GetString(xml.Content));
                var sums = doc.Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single();
                Assert.Equal(
                    (document.Totals.Net, document.Totals.Tax, document.Totals.Gross),
                    (Amount(sums, "TaxBasisTotalAmount"), Amount(sums, "TaxTotalAmount"), Amount(sums, "GrandTotalAmount")));
                Assert.Equal("04011000-99999-07", doc.Descendants(Ram + "BuyerReference").Single().Value);

                // an amount names no percent and no basis, and takes off what the document does
                var allowances = doc.Descendants(Ram + "ApplicableHeaderTradeSettlement").Single().Elements(Ram + "SpecifiedTradeAllowanceCharge").ToList();
                Assert.NotEmpty(allowances);
                Assert.All(allowances, a => Assert.Null(a.Element(Ram + "CalculationPercent")));
                Assert.Equal(Amount(sums, "AllowanceTotalAmount"), allowances.Sum(a => Amount(a, "ActualAmount")));
                if (mode == PriceMode.Net)
                {
                    Assert.Equal(document.DiscountAmount, Amount(sums, "AllowanceTotalAmount"));
                }
            }
        }
    }

    [DatabaseFact]
    public async Task An_e_invoice_with_a_hash_of_the_first_version_still_verifies()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var issued = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.XRechnung, (1m, 10m)));

        // the hash it had got before the moment and the person of the issue belonged to it
        var first = await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var documents = sp.GetRequiredService<KernelDbContext>().Set<Kernel.Documents.Document>();
            var stored = await documents.AsNoTracking().Include(d => d.Lines).SingleAsync(d => d.AppId == issued.Id);
            var form = DocumentHash.TextForm(await ((Kernel.Documents.DocumentService)sp.GetRequiredService<Kernel.Documents.IDocuments>()).HashContentAsync(stored, default));
            var lines = form.Replace(DocumentHash.Version, DocumentHash.FirstVersion, StringComparison.Ordinal).Split('\n')
                .Where(l => !l.StartsWith("issuedAt=", StringComparison.Ordinal) && !l.StartsWith("issuedBy=", StringComparison.Ordinal));
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
            await documents.Where(d => d.AppId == issued.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.ContentHash, hash));
            return hash;
        });

        Assert.NotEqual(issued.ContentHash, first);
        var verified = await app.DocsAsync(company, d => d.VerifyAsync(issued.Id));
        Assert.Equal((true, first, first), (verified.IsValid, verified.StoredHash, verified.ComputedHash));
        await ChangeBehindTheCoreAsync(company, issued.Id, reference: "04011000-99999-99");
        Assert.False((await app.DocsAsync(company, d => d.VerifyAsync(issued.Id))).IsValid);
    }

    [DatabaseFact]
    public async Task The_hash_keeps_old_documents_and_protects_format_and_buyer_reference()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);

        // issued without e-invoice and without buyer reference, as every document before V-08 (both columns empty): it still verifies
        var plain = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 10m)));
        Assert.Equal((EInvoiceFormat.None, (string?)null), (plain.EInvoiceFormat, plain.BuyerReference));
        var verified = await app.DocsAsync(company, d => d.VerifyAsync(plain.Id));
        Assert.True(verified.IsValid);
        Assert.Equal(plain.ContentHash, verified.ComputedHash);

        // an e-invoice: changing the format or the Leitweg-ID behind the core's back breaks the hash
        var einvoice = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.XRechnung, (1m, 10m)));
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(einvoice.Id))).IsValid);
        await ChangeBehindTheCoreAsync(company, einvoice.Id, reference: "04011000-99999-99");
        Assert.False((await app.DocsAsync(company, d => d.VerifyAsync(einvoice.Id))).IsValid);
        await ChangeBehindTheCoreAsync(company, einvoice.Id, reference: "04011000-12345-03");
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(einvoice.Id))).IsValid);
        await ChangeBehindTheCoreAsync(company, einvoice.Id, format: EInvoiceFormat.Zugferd);
        Assert.False((await app.DocsAsync(company, d => d.VerifyAsync(einvoice.Id))).IsValid);
    }

    [DatabaseFact]
    public async Task Only_a_type_that_supports_it_takes_an_e_invoice_and_the_buyer_reference_can_be_changed()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        var refused = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, Input(EInvoiceFormat.Zugferd, (1m, 1m)))));
        Assert.Equal(nameof(DocumentInput.EInvoiceFormat), refused.Field);

        var own = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, Input(EInvoiceFormat.XRechnung, (1m, 1m)) with { BuyerReference = " 991-12345-67 " }));
        Assert.Equal(("991-12345-67", EInvoiceFormat.XRechnung), (own.BuyerReference, own.EInvoiceFormat));
        var types = await app.DocsAsync(company, d => d.TypesAsync());
        Assert.True(types.Single(t => t.Id == TestDocumentsModule.Bill).SupportsEInvoice);
        Assert.False(types.Single(t => t.Id == TestDocumentsModule.Note).SupportsEInvoice);
    }

    [DatabaseFact]
    public async Task A_gross_line_discount_names_basis_and_percent_only_when_they_give_its_amount()
    {
        // nine positions of 10.00 gross with 10 %, and 1000 x 0.99 with 10 %: the rounding rest makes basis x percent miss the amount by 0.03
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var nine = Input(EInvoiceFormat.XRechnung, [.. Enumerable.Repeat((1m, 10m), 9)]) with { PriceMode = PriceMode.Gross, CashDiscountPercent = 0m };
        nine = nine with { Lines = [.. nine.Lines.Select(l => l with { DiscountPercent = 10m })] };
        var many = Input(EInvoiceFormat.XRechnung, (1000m, 0.99m)) with { PriceMode = PriceMode.Gross, CashDiscountPercent = 0m };
        many = many with { Lines = [many.Lines[0] with { DiscountPercent = 10m }] };

        // R040 compares unrounded: 4 x 11.50 with 5 % (5 % of 9.66 is 0.483 against 0.46) and 250 x 1.94 with 5 % (20.379 against 20.40)
        var four = Input(EInvoiceFormat.XRechnung, [.. Enumerable.Repeat((1m, 11.50m), 4)]) with { PriceMode = PriceMode.Gross, CashDiscountPercent = 0m };
        four = four with { Lines = [.. four.Lines.Select(l => l with { DiscountPercent = 5m })] };
        var bulk = Input(EInvoiceFormat.XRechnung, (250m, 1.94m)) with { PriceMode = PriceMode.Gross, CashDiscountPercent = 0m };
        bulk = bulk with { Lines = [bulk.Lines[0] with { DiscountPercent = 5m }] };

        foreach (var (name, input) in new[]
        {
            ("kernel-gross-nine-lines-10-percent", nine), ("kernel-gross-1000-at-0.99", many), ("kernel-gross-four-lines-5-percent", four), ("kernel-gross-250-at-1.94", bulk),
        })
        {
            var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
            var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
            Keep(name, xml.Content);
            var doc = XDocument.Parse(Encoding.UTF8.GetString(xml.Content));
            foreach (var discount in doc.Descendants(Ram + "SpecifiedLineTradeSettlement").Select(s => s.Element(Ram + "SpecifiedTradeAllowanceCharge")).OfType<XElement>())
            {
                var percent = discount.Element(Ram + "CalculationPercent");
                var basis = discount.Element(Ram + "BasisAmount");
                Assert.Equal(percent is null, basis is null);
                if (percent is not null)
                {
                    Assert.True(Math.Abs(Amount(discount, "BasisAmount") * Amount(discount, "CalculationPercent") / 100m - Amount(discount, "ActualAmount")) <= 0.02m, name);
                }
            }

            Assert.Equal(issued.Totals.Gross, Amount(doc.Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single(), "GrandTotalAmount"));
        }
    }

    [DatabaseFact]
    public async Task A_typed_exemption_reason_no_breakdown_names_is_a_note()
    {
        // reverse charge has its own note as the reason of its breakdown; the reason typed at the document is on the paper too
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var input = Input(EInvoiceFormat.XRechnung, (10m, 80m));
        input = input with
        {
            Contact = input.Contact! with { VatId = "DE987654321" },
            TaxCase = "reverse-charge",
            ExemptionReason = "§ 13b Abs. 2 Nr. 4 UStG",
        };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
        var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Keep("kernel-reverse-charge-with-reason", xml.Content);
        var doc = XDocument.Parse(Encoding.UTF8.GetString(xml.Content));
        Assert.Contains("§ 13b Abs. 2 Nr. 4 UStG", doc.Descendants(Ram + "IncludedNote").Select(n => n.Element(Ram + "Content")!.Value));
    }

    [DatabaseFact]
    public async Task Sources_with_different_buyer_references_leave_the_successor_without_one()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        var schools = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.OrderId, DocumentsFactory.Input((1m, 10m)) with { BuyerReference = "04011000-11111-11" })));
        var building = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.OrderId, DocumentsFactory.Input((2m, 10m)) with { BuyerReference = "04011000-22222-22" })));
        // one source alone keeps its reference
        var single = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [schools.Id], [new SuccessorLineInput(schools.Lines[0].Id, 0.5m)])));
        Assert.Equal("04011000-11111-11", single.BuyerReference);

        // two with different references: none, so that an XRechnung asks for it
        var both = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [schools.Id, building.Id])));
        Assert.Null(both.BuyerReference);
    }

    [DatabaseFact]
    public async Task What_the_paper_says_is_in_the_xml_too()
    {
        // second name lines, subject, introduction, a line of text, closing text, a serial number under a position; positions numbered as on paper
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company, nameLine2: "Inh. Mara Klang");
        var input = Input(EInvoiceFormat.XRechnung, (1m, 20m), (2m, 10m));
        input = input with
        {
            Contact = input.Contact! with { Name = "Stadt Musterhausen" },
            BillingAddress = input.BillingAddress! with { Name = "Stadt Musterhausen", NameLine2 = "Amt f\u00fcr Schulen, Ref. 40" },
            ShippingAddress = new DocumentAddressDto { Name = "Baustelle Kita Nord", NameLine2 = "Bauleitung", Street = "Nordweg 5", PostalCode = "20459", City = "Hamburg", Country = "DE" },
            Subject = "Ihre Bestellung B-77",
            IntroText = "Vergabe-Nr. 2026-114, Bauabschnitt 2",
            ClosingText = "Es gelten unsere AGB.",
            Lines =
            [
                new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Leistungen laut Aufma\u00df", Description = "vom 12.12.2026" },
                input.Lines[0] with { Name = "Buch", RateClass = "reduced" },
                input.Lines[1] with { Name = "Verst\u00e4rker", Extensions = new Dictionary<string, System.Text.Json.JsonElement> { ["test.serial"] = System.Text.Json.JsonSerializer.SerializeToElement(new { serial = "S-4711" }) } },
            ],
        };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
        var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Keep("kernel-name-lines-and-notes", xml.Content);
        var doc = XDocument.Parse(Encoding.UTF8.GetString(xml.Content));

        Assert.EndsWith(", Inh. Mara Klang", doc.Descendants(Ram + "SellerTradeParty").Single().Element(Ram + "Name")?.Value, StringComparison.Ordinal);
        Assert.Equal("Stadt Musterhausen, Amt f\u00fcr Schulen, Ref. 40", doc.Descendants(Ram + "BuyerTradeParty").Single().Element(Ram + "Name")?.Value);
        Assert.Equal("Baustelle Kita Nord, Bauleitung", doc.Descendants(Ram + "ShipToTradeParty").Single().Element(Ram + "Name")?.Value);
        Assert.Equal(
            ["Ihre Bestellung B-77", "Vergabe-Nr. 2026-114, Bauabschnitt 2", "Leistungen laut Aufma\u00df\nvom 12.12.2026", "Es gelten unsere AGB."],
            doc.Descendants(Ram + "IncludedNote").Select(n => n.Element(Ram + "Content")!.Value));

        // the line of text counts on no paper: the items are 1 (7 %) and 2 (19 %), in this order
        var items = doc.Descendants(Ram + "IncludedSupplyChainTradeLineItem").ToList();
        Assert.Equal(["1", "2"], items.Select(i => i.Descendants(Ram + "LineID").Single().Value));
        Assert.Equal(["Buch", "Verst\u00e4rker"], items.Select(i => i.Descendants(Ram + "Name").First().Value));
        Assert.Equal("Seriennummer S-4711", items[1].Descendants(Ram + "Description").Single().Value);
    }

    [DatabaseFact]
    public async Task An_exempt_service_and_a_margin_good_share_a_breakdown_without_a_foreign_code()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var input = Input(EInvoiceFormat.Zugferd, (1m, 50m), (1m, 800m)) with { TaxCase = "exempt", ExemptionReason = "Steuerfrei nach \u00a7 4 Nr. 8 UStG" };
        input = input with { Lines = [input.Lines[0], input.Lines[1] with { Name = "Gebrauchter Verst\u00e4rker", TaxCase = "margin" }] };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
        var xml = await OutputAsync(company, o => o.XmlAsync(issued.Id));
        Keep("kernel-zugferd-exempt-and-margin", xml.Content);
        var breakdown = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(xml.Content)).Descendants(Ram + "ApplicableTradeTax"), t => t.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement");
        Assert.Equal("E", breakdown.Element(Ram + "CategoryCode")?.Value);
        Assert.Contains("\u00a7 4 Nr. 8 UStG", breakdown.Element(Ram + "ExemptionReason")?.Value, StringComparison.Ordinal);
        Assert.Null(breakdown.Element(Ram + "ExemptionReasonCode"));

        // the margin scheme alone keeps its code
        var margin = Input(EInvoiceFormat.Zugferd, (1m, 800m));
        margin = margin with { Lines = [margin.Lines[0] with { TaxCase = "margin" }] };
        var alone = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, margin)));
        var code = XDocument.Parse(Encoding.UTF8.GetString((await OutputAsync(company, o => o.XmlAsync(alone.Id))).Content))
            .Descendants(Ram + "ApplicableTradeTax").Single(t => t.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement").Element(Ram + "ExemptionReasonCode")?.Value;
        Assert.Equal("VATEX-EU-F", code);
    }

    [DatabaseFact]
    public async Task A_greek_customer_with_EL_is_written_as_GR()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        var input = Input(EInvoiceFormat.Zugferd, (1m, 500m));
        input = input with
        {
            Contact = input.Contact! with { Name = "Athens Hi-Fi", Country = "EL", VatId = "EL123456789" },
            BillingAddress = new DocumentAddressDto { Name = "Athens Hi-Fi", Street = "Odos Ermou 1", PostalCode = "10563", City = "Athen", Country = "EL" },
            TaxCase = "intra-eu-supply",
        };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
        var doc = XDocument.Parse(Encoding.UTF8.GetString((await OutputAsync(company, o => o.XmlAsync(issued.Id))).Content));
        Keep("kernel-zugferd-greece", (await OutputAsync(company, o => o.XmlAsync(issued.Id))).Content);
        Assert.Equal("GR", doc.Descendants(Ram + "BuyerTradeParty").Single().Descendants(Ram + "CountryID").Single().Value);
        Assert.Equal("GR", doc.Descendants(Ram + "ShipToTradeParty").Single().Descendants(Ram + "CountryID").Single().Value);
    }

    [DatabaseFact]
    public async Task The_buyer_reference_follows_a_new_contact_and_one_typed_by_hand_stays()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        var first = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, Input(EInvoiceFormat.XRechnung, (1m, 10m))));
        Assert.Equal("04011000-12345-03", first.BuyerReference);

        // the client sends the document back with another authority and the reference it got
        var other = DocumentsFactory.Input((1m, 10m));
        var changed = await app.DocsAsync(company, d => d.UpdateAsync(first.Id, other with
        {
            EInvoiceFormat = EInvoiceFormat.XRechnung,
            Contact = other.Contact! with { Name = "Kreis Nord", BuyerReference = "991-12345-67" },
            BuyerReference = first.BuyerReference,
        }, first.Revision));
        Assert.Equal("991-12345-67", changed.BuyerReference);

        // one typed by hand stays with the next contact
        var typed = await app.DocsAsync(company, d => d.UpdateAsync(first.Id, other with
        {
            EInvoiceFormat = EInvoiceFormat.XRechnung,
            Contact = other.Contact! with { Name = "Kreis Nord", BuyerReference = "991-12345-67" },
            BuyerReference = "991-00000-11",
        }, changed.Revision));
        var again = await app.DocsAsync(company, d => d.UpdateAsync(first.Id, other with
        {
            EInvoiceFormat = EInvoiceFormat.XRechnung,
            Contact = other.Contact! with { Name = "Kreis S\u00fcd", BuyerReference = "992-12345-67" },
            BuyerReference = typed.BuyerReference,
        }, typed.Revision));
        Assert.Equal("991-00000-11", again.BuyerReference);
    }

    [DatabaseFact]
    public async Task A_zugferd_pdf_with_a_transparent_logo_is_kept_for_the_check_of_pdf_a()
    {
        var company = await app.CompanyAsync("E-Rechnung");
        await MasterDataAsync(company);
        await app.AsAsync(TestActors.Admin(company), async sp =>
            await sp.GetRequiredService<CompanyService>().SetLogoAsync(await File.ReadAllBytesAsync(Path.Combine(SourceTree.Root, "src", "MatBiz", "wwwroot", "img", "icon-192.png"))));
        var issued = await app.IssueAsync(company, await DraftAsync(company, EInvoiceFormat.Zugferd, (1m, 100m)));
        var pdf = await OutputAsync(company, o => o.PdfAsync(issued.Id));
        KeepPdf("kernel-zugferd-transparent-logo", pdf.Content);
        using var document = PdfDocument.Open(pdf.Content);
        Assert.True(document.Advanced.TryGetEmbeddedFiles(out var files) && files.Any(f => f.Name == "factur-x.xml"));
    }

    /// <summary>A bill to a public buyer with a Leitweg-ID and an e-mail for invoices.</summary>
    private static DocumentInput Input(EInvoiceFormat format, params (decimal Quantity, decimal Price)[] lines)
    {
        var input = DocumentsFactory.Input(lines);
        return input with
        {
            EInvoiceFormat = format,
            Contact = input.Contact! with { Number = "K-0001", BuyerReference = "04011000-12345-03", InvoiceEmail = "rechnung@hafenkneipe.example" },
            PaymentTermDays = 14,
            CashDiscountPercent = 2m,
            CashDiscountDays = 7,
        };
    }

    private Task<DocumentDto> DraftAsync(long company, EInvoiceFormat format, params (decimal Quantity, decimal Price)[] lines) =>
        app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, Input(format, lines)));

    /// <summary>Master data an XRechnung needs: address, VAT id, tax number, contact with phone and e-mail, a bank account.</summary>
    private Task MasterDataAsync(long company, string? nameLine2 = null) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await companies.SaveAsync(master.Id, master.ToInput() with
        {
            NameLine2 = nameLine2,
            Street = "Hauptstrasse 1",
            PostalCode = "68159",
            City = "Mannheim",
            Country = "DE",
            Email = "rechnung@firma.example",
            Phone = "+49 621 123456",
            ContactName = "Mara Klang",
            ContactPhone = "+49 621 123457",
            ContactEmail = "mara@firma.example",
            VatId = "DE123456789",
            TaxNumber = "37/123/45678",
        }, master.Revision);
        if ((await companies.BankAccountsAsync()).Count == 0)
        {
            await companies.SaveBankAccountAsync(new BankAccountInput(null, "Hausbank", "Commerzbank", "DE89 3704 0044 0532 0130 00", "COBADEFFXXX", null, true), null);
        }
    });

    /// <summary>Writes a column of an issued document directly (past the guard of the context), as a tampering would.</summary>
    private Task<int> ChangeBehindTheCoreAsync(long company, Guid document, string? reference = null, EInvoiceFormat? format = null) =>
        app.AsAsync(TestActors.Admin(company), sp =>
        {
            var documents = sp.GetRequiredService<KernelDbContext>().Set<Kernel.Documents.Document>().Where(d => d.AppId == document);
            return format is { } f
                ? documents.ExecuteUpdateAsync(s => s.SetProperty(d => d.EInvoiceFormat, f))
                : documents.ExecuteUpdateAsync(s => s.SetProperty(d => d.BuyerReference, reference));
        });

    private Task<T> OutputAsync<T>(long company, Func<IDocumentOutput, Task<T>> action) =>
        app.AsAsync(TestActors.Admin(company), sp => action(sp.GetRequiredService<IDocumentOutput>()));

    private Task<int> ArtifactCountAsync(long company, Guid document) =>
        app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().CountAsync(a => a.DocumentAppId == document));

    private static decimal Amount(XElement parent, string name) =>
        decimal.Parse(parent.Element(Ram + name)?.Value ?? "0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Keeps a ZUGFeRD PDF for veraPDF in the CI (<c>pdf/</c> under <c>MATBIZ_EINVOICE_OUT</c>).</summary>
    private static void KeepPdf(string name, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("MATBIZ_EINVOICE_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(Path.Combine(folder, "pdf"));
            File.WriteAllBytes(Path.Combine(folder, "pdf", name + ".pdf"), pdf);
        }
    }

    /// <summary>Keeps an e-invoice for the validator of the KoSIT in the CI (<c>MATBIZ_EINVOICE_OUT</c>).</summary>
    internal static void Keep(string name, byte[] xml)
    {
        if (Environment.GetEnvironmentVariable("MATBIZ_EINVOICE_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".xml"), xml);
        }
    }
}
