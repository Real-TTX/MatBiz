using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using MatBiz.Rendering.EInvoicing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// Builds the values of an e-invoice (<see cref="EInvoiceData"/>, V-08) from an issued document: its snapshot of the company (<c>Seller</c>, K-02:
/// contact person, phone, e-mail, bank), the snapshot of the contact (business, Leitweg-ID, the e-mail for invoices as the buyer's electronic
/// address; V-01), its lines with their tax decisions and its tax lines (V-03, V-04). A document entered gross is written net: each line's net
/// amount is taken out of its gross amount, the rounding rest of a tax group goes to its largest line, and the discount of the document becomes
/// a discount per category and rate whose net amount makes the group's lines add up to its tax line. A discount names its basis and percent only
/// when they give its amount (PEPPOL-EN16931-R040). What the paper says goes in too: the second name lines, subject, introduction, lines of text
/// and closing text as notes, what extensions print under a position in its description, the numbers of the positions as on the paper (items
/// counted, lines of text not). The package computes nothing.
/// </summary>
internal sealed class EInvoiceDataBuilder(KernelDbContext db, ITaxProfiles taxes, ILineExtensions extensions, ICompanyReader companies, IDocumentTypes types)
{
    /// <summary>The values of <paramref name="document"/> (issued: with its number and its snapshot of the company).</summary>
    public async Task<EInvoiceData> BuildAsync(DocumentDto document, DocumentTypeDefinition type, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(type);
        var profile = await taxes.ForCompanyAsync(ct);
        var language = BizLanguages.Normalize(document.Language);
        var seller = document.Seller ?? new DocumentSellerDto();
        var gross = document.PriceMode == PriceMode.Gross;

        // the positions as the paper numbers them, and what extensions of lines print under them (PrintDocumentBuilder.LinesAsync)
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.Position).ToList();
        var numbers = items.Select((l, i) => (l.Id, Number: i + 1)).ToDictionary(x => x.Id, x => x.Number);
        var printed = await PrintedNotesAsync(document, type, items, language, ct);

        var lines = new List<EInvoiceLine>();
        var groups = new List<Group>();
        foreach (var taxLine in document.Totals.TaxLines)
        {
            var @case = profile.Case(taxLine.TaxCase);
            var selfAssessed = @case?.SelfAssessed ?? false;
            var members = document.Lines
                .Where(l => l.Kind == DocumentLineKind.Item && l.TaxCase == taxLine.TaxCase && l.TaxPercent == taxLine.Percent)
                .ToList();
            var category = Category(taxLine.Category);
            var rate = category == EInvoiceCategory.S ? taxLine.Percent : 0m;
            var netOfGross = gross && !selfAssessed;

            // the net amount of the group's lines before the discount of the document, and of each line
            var linesTotal = members.Sum(l => l.Amount);
            var linesNet = netOfGross ? TaxMath.NetOfGross(linesTotal, taxLine.Percent) : linesTotal;
            var nets = members.Select(l => netOfGross ? TaxMath.NetOfGross(l.Amount, taxLine.Percent) : l.Amount).ToArray();
            if (nets.Length > 0 && nets.Sum() != linesNet)
            {
                var largest = Array.IndexOf(nets, nets.OrderByDescending(Math.Abs).First());
                nets[largest] += linesNet - nets.Sum();
            }

            for (var i = 0; i < members.Count; i++)
            {
                var line = members[i];
                var unitPrice = netOfGross ? Rounding.Commercial(line.UnitPrice * 100m / (100m + taxLine.Percent), 4) : line.UnitPrice;
                var discount = line.DiscountPercent > 0m ? TaxMath.Round(line.Quantity * unitPrice) - nets[i] : 0m;

                // basis and percent only when they give the amount (R040 compares unrounded, within 0.02); a gross line with the rest of its group
                // or a rounded unit price may not
                var percentFits = discount != 0m && Math.Abs((nets[i] + discount) * line.DiscountPercent / 100m - discount) <= EInvoiceRules.DiscountTolerance;
                lines.Add(new EInvoiceLine
                {
                    Id = numbers[line.Id].ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ItemNumber = line.ItemNumber,
                    Name = line.Name,
                    Description = string.Join("\n", new[] { Clean(line.Description) }.Concat(printed.GetValueOrDefault(line.Id, [])).OfType<string>()) is { Length: > 0 } description ? description : null,
                    Quantity = line.Quantity,
                    Unit = line.Unit,
                    NetUnitPrice = unitPrice,
                    DiscountPercent = percentFits ? line.DiscountPercent : 0m,
                    DiscountAmount = discount,
                    Net = nets[i],
                    Category = category,
                    Percent = rate,
                });
            }

            groups.Add(new Group(category, rate, linesNet, linesNet - taxLine.Net, taxLine.Net, taxLine.Tax, Reason(document, @case, profile, language), Code(@case, category, profile)));
        }

        // one breakdown per category and rate (two cases of reverse charge share one)
        var breakdown = groups
            .GroupBy(g => (g.Category, g.Rate))
            .Select(g => new Group(
                g.Key.Category,
                g.Key.Rate,
                g.Sum(x => x.LinesNet),
                g.Sum(x => x.Allowance),
                g.Sum(x => x.Basis),
                g.Sum(x => x.Tax),
                string.Join(" / ", g.Select(x => x.Reason).OfType<string>().Distinct(StringComparer.Ordinal)) is { Length: > 0 } reason ? reason : null,
                // a code only when every case of the group has the same one (an exempt service is no second-hand good)
                g.Select(x => x.Code).Distinct(StringComparer.Ordinal).Count() == 1 ? g.First().Code : null))
            .ToList();
        var percentOff = document.DiscountPercent is { } p && p != 0m ? p : (decimal?)null;
        var allowances = breakdown
            .Where(g => g.Allowance != 0m)
            .Select(g => percentOff is { } off && Math.Abs(g.LinesNet * off / 100m - g.Allowance) <= EInvoiceRules.DiscountTolerance
                ? new EInvoiceAllowance(g.Category, g.Rate, g.Allowance, g.LinesNet, off, document.DiscountLabel)
                : new EInvoiceAllowance(g.Category, g.Rate, g.Allowance, null, null, document.DiscountLabel))
            .ToList();
        lines = [.. lines.OrderBy(l => int.Parse(l.Id, System.Globalization.CultureInfo.InvariantCulture))];

        var totals = document.Totals;
        var lineTotal = lines.Sum(l => l.Net);
        var allowanceTotal = allowances.Sum(a => a.Amount);
        var counterOf = await CorrectedAsync(document, ct);
        // the Swiss payment part as on the paper (PrintDocumentBuilder: an issued invoice that falls due) and the account that goes with it
        var bill = document.Kind == DocumentKind.Regular && type.Direction == TaxDirection.Output && document.DueDate is not null
            ? SwissPayment.Of(profile, document.Number, document.Currency, totals.Payable, seller, document.BillingAddress, document.Contact).Bill
            : null;
        var account = SwissPayment.Account(
            profile, seller, profile.PaymentSlip == PaymentSlip.SwissQrBill ? (await companies.CurrentAsync(ct)).BankAccounts : null, bill, onPaper: false);

        return new EInvoiceData
        {
            Number = document.Number ?? string.Empty,
            Kind = document.Kind == DocumentKind.Regular ? EInvoiceKind.Invoice : EInvoiceKind.Correction,
            IssueDate = document.DocumentDate,
            SupplyDate = document.SupplyDate is { } from && document.SupplyDateTo is { } to && to != from ? null : document.SupplyDate ?? document.SupplyDateTo ?? document.DocumentDate,
            PeriodStart = document.SupplyDate is { } start && document.SupplyDateTo is { } end && end != start ? start : null,
            PeriodEnd = document.SupplyDate is { } s && document.SupplyDateTo is { } e && e != s ? e : null,
            DueDate = document.DueDate,
            Currency = document.Currency,
            Language = language,
            BuyerReference = document.BuyerReference,
            // a counter document carries the number of its original as its reference: that is BT-25, not an order (BT-13)
            OrderReference = document.CounterOfId is null ? document.Reference : null,
            SalesOrderReference = await PredecessorAsync(document, ct),
            CorrectedInvoiceNumber = counterOf?.Number,
            CorrectedInvoiceDate = counterOf?.Date,
            Notes = Notes(document, ExemptionReasonUnused(document, profile)),
            Seller = new EInvoiceParty
            {
                Name = WithLine2(seller.Name, seller.NameLine2) ?? string.Empty,
                Address = new EInvoiceAddress(seller.Street, null, seller.PostalCode, seller.City, seller.Country),
                VatId = seller.VatId,
                TaxNumber = seller.TaxNumber,
                ContactName = seller.ContactName,
                Phone = Clean(seller.ContactPhone) ?? seller.Phone,
                Email = Clean(seller.ContactEmail) ?? seller.Email,
                ElectronicAddress = Clean(seller.Email) ?? seller.ContactEmail,
            },
            Buyer = Buyer(document, seller.Country),
            DeliverTo = document.ShippingAddress is { } ship && (Clean(ship.Street) ?? Clean(ship.PostalCode) ?? Clean(ship.City)) is not null
                ? new EInvoiceAddress(
                    ship.Street,
                    ship.Street2,
                    ship.PostalCode,
                    ship.City,
                    Clean(ship.Country) ?? Clean(document.BillingAddress?.Country) ?? Clean(document.Contact?.Country) ?? seller.Country,
                    WithLine2(ship.Name, ship.NameLine2))
                : null,
            Lines = lines,
            Allowances = allowances,
            Taxes = [.. breakdown.Select(g => new EInvoiceTax(g.Category, g.Rate, g.Basis, g.Tax, Exempt(g.Category) ? g.Reason : null, Exempt(g.Category) ? g.Code : null))],
            // the amount to pay as on the paper and in the QR-bill: CHF rounded to 0.05, the difference as the rounding (BT-114, X-04)
            Totals = new EInvoiceTotals(lineTotal, allowanceTotal, totals.Net, totals.Tax, totals.Gross, totals.Payable) { Rounding = totals.Rounding },
            PaymentTerms = totals.Gross > 0m && document.DueDate is { } due
                ? new EInvoicePaymentTerms(Text.In(language, "doc.EInvoice.PayUntil", DocFmt.For(PrintDocumentBuilder.CultureOf(language)).Date(due)), document.CashDiscountPercent, document.CashDiscountDays)
                : SettledWith(document, counterOf, language),
            // the account of SwissPayment.Account, the one the paper names; with the Swiss payment part its reference too (X-04): a QR-IBAN only
            // takes payments that carry it
            BankAccounts = account is null ? [] : [new EInvoiceBankAccount(account.Iban, account.Bic, account.BankName, account.AccountHolder)],
            PaymentReference = bill?.Reference,
        };
    }

    /// <summary>
    /// The terms of a counter document that ends above zero without a day to pay by (a cancellation that has only a deduction left to take back): it
    /// is settled with its original. An amount to pay needs a day or terms (BR-CO-25).
    /// </summary>
    private static EInvoicePaymentTerms? SettledWith(DocumentDto document, (string? Number, DateOnly Date)? original, string language) =>
        document.Kind != DocumentKind.Regular && document.Totals.Payable > 0m && document.DueDate is null
            ? new EInvoicePaymentTerms(Text.In(language, "doc.EInvoice.SettledWith", original?.Number ?? document.Reference ?? string.Empty))
            : null;

    /// <summary>The VATEX code of a category that has one of its own when the tax case names none.</summary>
    public static string? DefaultExemptionCode(EInvoiceCategory category) => category switch
    {
        EInvoiceCategory.AE => "VATEX-EU-AE",
        EInvoiceCategory.K => "VATEX-EU-IC",
        EInvoiceCategory.G => "VATEX-EU-G",
        EInvoiceCategory.O => "VATEX-EU-O",
        _ => null,
    };

    /// <summary>
    /// The buyer: the contact, as on the paper (<see cref="PrintDocumentBuilder"/>). Another name of the billing address (a department, a branch) is no other
    /// buyer: it stands with the person to turn to.
    /// </summary>
    private static EInvoiceParty Buyer(DocumentDto document, string? sellerCountry)
    {
        var contact = document.Contact ?? new DocumentPartyDto();
        var billing = document.BillingAddress ?? new DocumentAddressDto();
        var isOther = PrintDocumentBuilder.IsOtherName(billing.Name, contact.Name);
        var person = Clean(billing.ContactPerson) ?? Clean(contact.ContactPerson);
        return new EInvoiceParty
        {
            Name = WithLine2(Clean(contact.Name) ?? billing.Name, Clean(billing.Name) is null || isOther ? contact.NameLine2 : billing.NameLine2) ?? string.Empty,
            Id = contact.Number,
            Address = new EInvoiceAddress(billing.Street, billing.Street2, billing.PostalCode, billing.City, Clean(billing.Country) ?? Clean(contact.Country) ?? sellerCountry),
            VatId = contact.VatId,
            ContactName = isOther ? WithLine2(WithLine2(billing.Name, billing.NameLine2), person) : person,
            Email = contact.Email,
            ElectronicAddress = Clean(contact.InvoiceEmail) ?? contact.Email,
        };
    }

    /// <summary>A name with its second line (<c>Klangwerk HiFi, Inh. Mara Klang</c>), as the paper prints both.</summary>
    private static string? WithLine2(string? name, string? line2) =>
        (Clean(name), Clean(line2)) switch
        {
            (null, var second) => second,
            (var first, null) => first,
            (var first, var second) => first + ", " + second,
        };

    /// <summary>
    /// The reason typed at the document when no breakdown carries it: the paper prints it beside the notes of the cases, so it is a note of the
    /// XML too (an exempt group whose case has no note of its own takes it as its reason, <see cref="Reason"/>).
    /// </summary>
    private static string? ExemptionReasonUnused(DocumentDto document, TaxProfile profile) =>
        document.Totals.TaxLines.Any(t => Exempt(Category(t.Category)) && profile.Case(t.TaxCase)?.NoteKey is null) ? null : Clean(document.ExemptionReason);

    /// <summary>What the paper says besides the positions, in its order: subject, introduction, the lines of text, the reason of an exemption no breakdown names, closing text.</summary>
    private static List<string> Notes(DocumentDto document, string? exemptionReason)
    {
        var notes = new List<string?> { Clean(document.Subject), Clean(document.IntroText) };
        notes.AddRange(document.Lines
            .Where(l => l.Kind == DocumentLineKind.Text)
            .OrderBy(l => l.Position)
            .Select(l => string.Join("\n", new[] { Clean(l.Name), Clean(l.Description) }.OfType<string>())));
        notes.Add(exemptionReason);
        notes.Add(Clean(document.ClosingText));
        return [.. notes.OfType<string>().Where(n => n.Length > 0)];
    }

    /// <summary>What the extensions of lines print under each position (serial numbers …), by line.</summary>
    private async Task<Dictionary<Guid, List<string>>> PrintedNotesAsync(DocumentDto document, DocumentTypeDefinition type, List<DocumentLineDto> items, string language, CancellationToken ct)
    {
        var printing = extensions.For(new LineScope(type.Id, type.MovesGoods));
        var notes = new Dictionary<Guid, List<string>>();
        foreach (var line in items)
        {
            foreach (var extension in printing)
            {
                System.Text.Json.JsonElement? data = line.Extensions.TryGetValue(extension.Id, out var value) ? value : null;
                if (await extension.PrintTextAsync(new LineContext(type.Id, document.Id, line.Id, line.ItemId, line.Quantity) { Language = language }, data, ct) is { Length: > 0 } text)
                {
                    (notes.TryGetValue(line.Id, out var list) ? list : notes[line.Id] = []).Add(text);
                }
            }
        }

        return notes;
    }

    /// <summary>
    /// The mandatory note of the case (in the language of the document), else the reason given at the document, else, for a case that asks for no
    /// reason of its own (CH: not liable to VAT, X-04), its name as the paper prints it at the tax line.
    /// </summary>
    private static string? Reason(DocumentDto document, TaxCase? @case, TaxProfile profile, string language)
    {
        if (@case?.NoteKey is { } key)
        {
            // the document keeps the wording it was issued with, whatever the company says today (S-01)
            return document.Notes.FirstOrDefault(n => TaxProfile.StandardNoteKey(n.Key) == TaxProfile.StandardNoteKey(key))?.Text ?? profile.NoteText(key, language);
        }

        return Clean(document.ExemptionReason)
            ?? (@case is not null && !@case.Requires.HasFlag(TaxRequirement.ExemptionReason) ? TaxTexts.Get(profile.CaseNameKey(@case.Key), language) : null);
    }

    /// <summary>
    /// The VATEX code: the case's own, else the one of the category. The codes of the EU fit a profile in the EU only (X-04): outside it only
    /// "not subject to VAT" (O), whose meaning is neutral, and a code the case names itself.
    /// </summary>
    private static string? Code(TaxCase? @case, EInvoiceCategory category, TaxProfile profile) =>
        Clean(@case?.ExemptionCode) ?? (profile.InEu || category == EInvoiceCategory.O ? DefaultExemptionCode(category) : null);

    private static bool Exempt(EInvoiceCategory category) => category is not (EInvoiceCategory.S or EInvoiceCategory.Z);

    /// <summary>Number and date of the document a counter document takes back.</summary>
    private async Task<(string? Number, DateOnly Date)?> CorrectedAsync(DocumentDto document, CancellationToken ct)
    {
        if (document.CounterOfId is not { } original)
        {
            return null;
        }

        var row = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == original).Select(d => new { d.Number, d.DocumentDate }).FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Number, row.DocumentDate);
    }

    /// <summary>
    /// The number of the order this document was made from (BT-14), when there is one: of the issued documents before it, and behind a delivery note of the
    /// one that was made from. With several orders it stays empty: there is room for one, and one of them alone would be wrong.
    /// </summary>
    private async Task<string?> PredecessorAsync(DocumentDto document, CancellationToken ct)
    {
        var id = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == document.Id).Select(d => (long?)d.Id).FirstOrDefaultAsync(ct);
        if (id is null)
        {
            return null;
        }

        var orders = new HashSet<string>(StringComparer.Ordinal);
        var level = new List<long> { id.Value };
        for (var depth = 0; level.Count > 0 && depth < 32; depth++)
        {
            var before = await db.Set<DocumentLink>().AsNoTracking()
                .Where(l => level.Contains(l.ToDocumentId) && l.Kind == DocumentLinkKind.Successor)
                .Join(db.Set<Document>(), l => l.FromDocumentId, d => d.Id, (l, d) => new { d.Id, d.TypeId, d.Number, d.Phase })
                .Distinct()
                .ToListAsync(ct);
            var goods = before.Where(d => types.Find(d.TypeId)?.Definition.MovesGoods == true).ToList();
            orders.UnionWith(before.Except(goods).Where(d => d.Phase != DocumentPhase.Draft).Select(d => d.Number).OfType<string>());
            level = [.. goods.Select(d => d.Id)];
        }

        return orders.Count == 1 ? orders.First() : null;
    }

    private static EInvoiceCategory Category(TaxCategory category) => category switch
    {
        TaxCategory.S => EInvoiceCategory.S,
        TaxCategory.Z => EInvoiceCategory.Z,
        TaxCategory.E => EInvoiceCategory.E,
        TaxCategory.AE => EInvoiceCategory.AE,
        TaxCategory.K => EInvoiceCategory.K,
        TaxCategory.G => EInvoiceCategory.G,
        TaxCategory.O => EInvoiceCategory.O,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
    };

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private sealed record Group(EInvoiceCategory Category, decimal Rate, decimal LinesNet, decimal Allowance, decimal Basis, decimal Tax, string? Reason, string? Code);
}
