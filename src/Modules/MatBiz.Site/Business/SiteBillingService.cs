using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Texts;
using MatBiz.Site.Data;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>
/// Progress and final invoices of a site (E-07). What is billed already say the documents alone (<see cref="IDocuments.OpenQuantitiesAsync"/>), so a cancelled invoice, a credit note, a
/// deleted draft, a line taken off one, and an invoice somebody made of the order without the site all count as they stand. The draft, its row and the marks at the sheets are one
/// transaction on the held row of the site: two people at once get one draft, and a crash leaves nothing. More than was ordered and extra work have no line of an order as their source;
/// they stand only on the final invoice, and a site has one that counts.
/// </summary>
public sealed class SiteBillingService
{
    /// <summary>How often it starts again when an order is billed elsewhere at the same moment.</summary>
    private const int Tries = 3;

    private const string InvoiceType = InvoicingDocuments.Invoice;

    private readonly SiteScope _scope;
    private readonly SiteInvoices _invoices;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal SiteBillingService(SiteScope scope, SiteInvoices invoices)
    {
        _scope = scope;
        _invoices = invoices;
    }

    private SiteDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts may bill sites: with the right for it, with orders to read, and with invoices to read and write.</summary>
    public bool MayBill => Needed.All(_scope.Actor.Has);

    private static string[] Needed => [SiteModule.Read, SiteModule.Bill, SiteModule.ReadOrders, SiteModule.ReadInvoices, SiteModule.WriteInvoices];

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>The invoices of a site as they stand now, in the order they were issued, a draft last.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<SiteInvoiceDto>> InvoicesAsync(Guid siteId, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.ReadInvoices);
        var site = await Db.BuildingSite.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == siteId, ct) ?? throw SiteScope.NotFound();
        return [.. (await OfAsync(Db, site, drafts: true, ct)).Select(i => i.ToDto())];
    }

    /// <summary>What the next invoice of a site goes by unless somebody says it: what the last one went by, and without one the setting.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<BillingBasis> BasisAsync(Guid siteId, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.ReadInvoices);
        var site = await Db.BuildingSite.AsNoTracking().Where(s => s.AppId == siteId).Select(s => (long?)s.Id).FirstOrDefaultAsync(ct) ?? throw SiteScope.NotFound();
        return await BasisAsync(Db, site, ct);
    }

    private async Task<BillingBasis> BasisAsync(SiteDbContext db, long site, CancellationToken ct) => (await _scope.BasesAsync(db, [site], ct))[site];

    private async Task<List<InvoiceOfSite>> OfAsync(SiteDbContext db, BuildingSite site, bool drafts, CancellationToken ct) =>
        (await _invoices.ForAsync(db, [site.Id], await _scope.OrdersAsync(db, [site.Id], ct), drafts, ct)).GetValueOrDefault(site.Id) ?? [];

    /// <summary>
    /// What the invoice would have. It is made as <see cref="DraftAsync"/> makes it and thrown away, so it says exactly what the draft will: the same lines, the same tax, the same refusals.
    /// While a draft is there, it is that one.
    /// </summary>
    /// <exception cref="BizException">As <see cref="DraftAsync"/>.</exception>
    public async Task<SiteBillingPreviewDto> PreviewAsync(Guid siteId, SiteBillingInput input, CancellationToken ct = default)
    {
        try
        {
            await MakeAsync(siteId, input, keep: false, refresh: false, ct);
        }
        catch (Looked looked)
        {
            return looked.Preview;
        }

        throw new InvalidOperationException("The look at an invoice kept it.");
    }

    // ------------------------------------------------------------------------------------------------------------- billing

    /// <summary>Makes the draft of a progress or the final invoice. While a draft of the same kind is there, that one is the answer, with its statement brought up to date.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>site_closed</c>, <c>site_settled</c>, <c>not_accepted</c>, <c>draft_exists</c>, <c>invoice_exists</c>, <c>no_orders</c>,
    /// <c>contact_locked</c>, <c>percent</c>, <c>day</c>, <c>below_billed</c>, <c>price_missing</c>, <c>nothing_to_bill</c>, <c>retention_due</c>, <c>conflict</c>, and what the document core
    /// refuses.
    /// </exception>
    public async Task<SiteBillingDto> DraftAsync(Guid siteId, SiteBillingInput input, CancellationToken ct = default)
    {
        var made = await MakeAsync(siteId, input, keep: true, refresh: false, ct);
        return new SiteBillingDto(new InvoiceOfSite(made.Document, made.Row, SiteInvoices.SharesOf(made.Document)).ToDto(), made.Existing);
    }

    /// <summary>Brings the statement of the draft that waits up to date; what somebody wrote and the lines stay.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>draft_gone</c>, <c>retention_due</c>, and what the document core refuses.</exception>
    public async Task<SiteInvoiceDto> RefreshAsync(Guid siteId, CancellationToken ct = default)
    {
        var made = await MakeAsync(siteId, new SiteBillingInput(), keep: true, refresh: true, ct);
        return new InvoiceOfSite(made.Document, made.Row, SiteInvoices.SharesOf(made.Document)).ToDto();
    }

    private async Task<Made> MakeAsync(Guid siteId, SiteBillingInput input, bool keep, bool refresh, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(Needed);
        if (!Enum.IsDefined(input.Kind) || (input.Basis is { } basis && !Enum.IsDefined(basis)))
        {
            throw SiteScope.At(nameof(input.Kind), "invalid", "site.Error.Kind");
        }

        for (var attempt = 1; ; attempt++)
        {
            Db.ChangeTracker.Clear();
            try
            {
                return await _scope.Documents.TogetherAsync(
                    async (work, token) =>
                    {
                        await using var db = await _scope.Services.JoinAsync<SiteDbContext>(work.Connection, work.Transaction, token);
                        var made = await InsideAsync(db, siteId, input, refresh, token);
                        return keep ? made : throw new Looked(await PreviewOfAsync(db, made, token));
                    },
                    ct);
            }
            catch (BilledMeanwhile) when (attempt < Tries)
            {
                // somebody took from an order between the look at it and the draft: look again
            }
            catch (BilledMeanwhile)
            {
                throw new BizException("conflict", "site.Error.BilledMeanwhile");
            }
        }
    }

    /// <summary>A progress invoice in percent needs to know how much, and since when.</summary>
    private async Task CheckAsync(SiteBillingInput input, CancellationToken ct)
    {
        if (input.Kind == SiteInvoiceKind.Final || input.Basis == BillingBasis.Measured)
        {
            return;
        }

        if (input.Percent is not { } percent || percent == 0m || !SiteRules.IsProgress(percent))
        {
            throw SiteScope.At(nameof(input.Percent), "percent", "site.Error.Percent");
        }

        if (input.Day is not { } day || !SiteRules.IsWorkDay(day, await _scope.TodayAsync(ct)))
        {
            throw SiteScope.At(nameof(input.Day), "day", "site.Error.BillingDay");
        }
    }

    /// <summary>With the final invoice it is known when the money that is kept back is due.</summary>
    private static void RequireDueDay(BuildingSite site)
    {
        if (site is { RetentionPercent: > 0m, RetentionDueDate: null })
        {
            throw new BizException("retention_due", "site.Error.RetentionDue");
        }
    }

    /// <summary>The draft with everything that belongs to it, in the transaction of the document core. A refusal leaves nothing.</summary>
    private async Task<Made> InsideAsync(SiteDbContext db, Guid siteId, SiteBillingInput input, bool refresh, CancellationToken ct)
    {
        // whoever comes second waits here, and then sees what the first one did; the news of an invoice may still be on its way
        var site = await SiteScope.HoldAsync(db, siteId, ct);
        var rows = await SettleAsync(db, site, ct);
        await db.SaveChangesAsync(ct);
        if (rows.Find(r => r.Status == SiteInvoiceStatus.Draft) is { } draft)
        {
            return refresh || draft.Kind == input.Kind ? await RefreshAsync(db, site, draft, ct) : throw new BizException("draft_exists", "site.Error.DraftExists");
        }

        if (refresh)
        {
            // issued or deleted meanwhile: nobody asked for another one
            throw new BizException("draft_gone", "site.Error.DraftGone");
        }

        // only a new invoice needs more than its kind
        input = input with { Basis = input.Basis ?? await BasisAsync(db, site.Id, ct) };
        await CheckAsync(input, ct);
        await _scope.RequireOpenAsync(db, site, ct);
        if (input.Kind == SiteInvoiceKind.Final)
        {
            if (site is not { Status: SiteStatus.Accepted, AcceptanceDate: not null })
            {
                throw new BizException("not_accepted", "site.Error.NotAccepted");
            }

            RequireDueDay(site);
        }

        var orders = (await _scope.OrdersAsync(db, [site.Id], ct)).Where(o => o.Counts).ToList();
        if (orders.Count == 0)
        {
            throw new BizException("no_orders", "site.Error.NoOrders");
        }

        if (site.ContactId is { } customer && (await _scope.Contacts.FindAsync(customer, ct))?.Status == ContactStatus.Locked)
        {
            throw new BizException("contact_locked", "site.Error.ContactLocked");
        }

        var earlier = await OfAsync(db, site, drafts: false, ct);
        if (!input.Again && await OtherAsync(site, rows, earlier, ct) is { } other)
        {
            throw other.Number is { } number ? new BizException("invoice_exists", "site.Error.InvoiceExists", number) : new BizException("invoice_exists", "site.Error.InvoiceExists.Draft");
        }

        var work = await WorkAsync(db, site, orders, input, ct);
        var row = new SiteInvoice
        {
            AppId = Guid.CreateVersion7(),
            Site = site,
            Kind = input.Kind,
            Sequence = rows.Where(r => r is { Status: SiteInvoiceStatus.Issued, Kind: SiteInvoiceKind.Progress }).Select(r => r.Sequence).DefaultIfEmpty().Max() + 1,
            Basis = input.Basis.Value,
            DocumentId = Guid.CreateVersion7(),
            RetentionPercent = site.RetentionPercent,
            RetentionDueDate = site.RetentionDueDate,
        };
        var document = await DocumentAsync(db, site, row, orders, earlier, work, input, ct);
        db.Add(row);
        var final = row.Kind == SiteInvoiceKind.Final;

        // extra work waits for the final invoice, so a sheet that has nothing else does too
        foreach (var sheet in await db.Measurement.Where(m => m.SiteId == site.Id && m.Status == MeasurementStatus.Final && m.InvoiceId == null
                     && (final || db.MeasurementLine.Any(l => l.MeasurementId == m.Id && l.OrderLineId != null))).ToListAsync(ct))
        {
            sheet.Invoice = row;
        }

        foreach (var state in await db.LineProgress.Where(p => p.SiteId == site.Id && p.InvoiceId == null).ToListAsync(ct))
        {
            (state.Site, state.Invoice) = (site, row);
        }

        db.ShowAnew(site);
        db.Publish(SiteEvents.InvoiceDrafted, 1, new SiteInvoiceEvent { Id = site.AppId, Number = site.Number, Name = site.Name, Kind = row.Kind, Sequence = row.Sequence, DocumentId = document.Id });
        await db.SaveChangesAsync(ct);
        return new Made(site, row, document, [.. earlier.Where(e => e.Counts)], work, Existing: false);
    }

    /// <summary>The invoice (or draft) that names the site although it is none of its own: a copy of one that was cancelled bills the same work, and no order knows of it.</summary>
    private async Task<DocumentListItem?> OtherAsync(BuildingSite site, List<SiteInvoice> rows, List<InvoiceOfSite> known, CancellationToken ct)
    {
        var own = rows.Select(r => r.DocumentId).Concat(known.Select(k => k.Document.Id)).ToHashSet();
        foreach (var phase in new[] { DocumentPhase.Issued, DocumentPhase.Draft })
        {
            var found = await _scope.Documents.ListAsync(new DocumentQuery(InvoiceType, site.Number, Phase: phase, Page: new Contracts.Lists.PageQuery(1, 100)), ct);
            if (found.Items.FirstOrDefault(i => !own.Contains(i.Id) && Names(i.Subject, site.Number)) is { } other
                && !(await _scope.Documents.ChainAsync(other.Id, ct)).Predecessors.Any())
            {
                return other;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="text"/> names <paramref name="number"/>, not one that only begins like it.</summary>
    internal static bool Names(string? text, string number)
    {
        for (var at = text?.IndexOf(number, StringComparison.OrdinalIgnoreCase) ?? -1; at >= 0; at = text!.IndexOf(number, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + number.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text![at - 1])) && (end == text!.Length || !char.IsLetterOrDigit(text[end])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the invoice takes: the lines of the orders, what was done beyond them, the extra work, and the days of it.</summary>
    private async Task<Work> WorkAsync(SiteDbContext db, BuildingSite site, List<OrderOfSite> orders, SiteBillingInput input, CancellationToken ct)
    {
        var final = input.Kind == SiteInvoiceKind.Final;
        var percent = input.Basis == BillingBasis.Percent;
        var quantities = await _scope.QuantitiesAsync(orders, ct);
        var done = await SiteScope.DoneAsync(db, [site.Id], ct);
        var shares = ProgressBilling.Shares(SiteScope.LinesOf(orders, quantities, done, percent && !final ? input.Percent : null, rest: percent && final));
        var names = orders.SelectMany(o => o.Lines).ToDictionary(l => l.Id, l => l.Name);
        if (shares.BelowBilled is [var below, ..])
        {
            throw new BizException("below_billed", "site.Error.BelowBilled", names[below]);
        }

        var extras = await ExtrasAsync(db, site, ct);
        var taken = shares.Lines.Where(s => s.Quantity != 0m).ToList();
        var excess = shares.Lines.Where(s => s.Excess != 0m).ToList();
        if (final && extras.Find(e => e.UnitPrice is null) is { } free)
        {
            throw new BizException("price_missing", "site.Error.PriceMissing", free.Description);
        }

        if (taken.Count == 0 && (!final || (excess.Count == 0 && extras.Count == 0)))
        {
            throw new BizException("nothing_to_bill", excess.Count > 0 || extras.Count > 0 ? "site.Preview.Waits" : "site.Error.NothingToBill");
        }

        List<string> assumed = percent && final ? [.. taken.Where(t => !done.ContainsKey(t.LineId)).Select(t => names[t.LineId])] : [];
        return new Work(quantities, taken, final ? excess : [], final ? extras : [], [.. shares.Unknown.Select(u => names[u])], assumed, !final && (excess.Count > 0 || extras.Count > 0));
    }

    private static Task<List<MeasurementLine>> ExtrasAsync(SiteDbContext db, BuildingSite site, CancellationToken ct) =>
        db.MeasurementLine.AsNoTracking().Include(l => l.Measurement).Where(l => l.Measurement!.SiteId == site.Id && l.Measurement.Status == MeasurementStatus.Final && l.OrderLineId == null)
            .OrderBy(l => l.Measurement!.MeasureDate).ThenBy(l => l.Id).ToListAsync(ct);

    /// <summary>The first and the last day of the work on the invoice.</summary>
    private static async Task<(DateOnly From, DateOnly To)> PeriodAsync(SiteDbContext db, BuildingSite site, Work work, List<InvoiceOfSite> earlier, SiteBillingInput input, bool percent, CancellationToken ct)
    {
        var days = new List<DateOnly>();
        if (percent && input.Day is { } day && input.Kind == SiteInvoiceKind.Progress)
        {
            days.Add(day);
        }
        else
        {
            var lines = work.Taken.Concat(work.Excess).Select(s => (Guid?)s.LineId).ToList();
            var sheets = db.MeasurementLine.AsNoTracking()
                .Where(l => l.Measurement!.SiteId == site.Id && l.Measurement.Status == MeasurementStatus.Final && (l.OrderLineId == null || lines.Contains(l.OrderLineId)));
            var states = db.LineProgress.AsNoTracking().Where(p => p.SiteId == site.Id && p.Percent > 0m && lines.Contains(p.OrderLineId));
            if (input.Kind == SiteInvoiceKind.Progress)
            {
                sheets = sheets.Where(l => l.OrderLineId != null);
            }

            days.AddRange(await sheets.Where(l => l.Measurement!.InvoiceId == null).Select(l => l.Measurement!.MeasureDate).Distinct().ToListAsync(ct));
            days.AddRange(await states.Where(p => p.InvoiceId == null).Select(p => p.Day).Distinct().ToListAsync(ct));
            if (days.Count == 0)
            {
                // a line that was taken off a draft: its sheet is covered already, the work is from its day all the same
                var covered = (await sheets.Select(l => l.Measurement!.MeasureDate).Distinct().ToListAsync(ct)).Concat(await states.Select(p => p.Day).ToListAsync(ct)).ToList();
                if (covered.Count > 0)
                {
                    days.Add(covered.Max());
                }
            }
        }

        var before = earlier.Where(e => e is { Counts: true, Row: not null }).Select(e => e.Document.SupplyDateTo ?? e.Document.SupplyDate).Max();
        return SiteRules.Period(days, before, site.StartDate, input.Kind == SiteInvoiceKind.Final ? site.AcceptanceDate : null)
            ?? throw SiteScope.At(nameof(input.Day), "day", "site.Error.BillingDay");
    }

    // ------------------------------------------------------------------------------------------------------------- the document

    private async Task<DocumentDto> DocumentAsync(
        SiteDbContext db, BuildingSite site, SiteInvoice row, List<OrderOfSite> orders, List<InvoiceOfSite> earlier, Work work, SiteBillingInput input, CancellationToken ct)
    {
        var (from, to) = await PeriodAsync(db, site, work, earlier, input, row.Basis == BillingBasis.Percent, ct);
        var first = orders[0].Document!;
        var language = await LanguageAsync(first, ct);
        var made = work.Taken.Count > 0 ? await SuccessorAsync(row.DocumentId, orders, work, ct) : null;

        // without a line of an order the core makes no successor, so what an order must not hand on is left out here: a discount of a fixed amount belongs to its own lines and is granted
        // with them, and which file goes with the invoice says the buyer
        var head = made is not null ? DocumentInputs.From(made) : DocumentInputs.From(first) with
        {
            Id = row.DocumentId,
            Revision = null,
            DocumentDate = null,
            DueDate = null,
            ValidUntil = null,
            Fields = null,
            EInvoiceFormat = null,
            DiscountAmount = null,
            DiscountLabel = first.DiscountPercent is null or 0m ? null : first.DiscountLabel,
        };
        var lines = made is null ? [] : head.Lines.ToList();
        var ordered = orders.SelectMany(o => o.Document!.Lines).ToDictionary(l => l.Id);
        foreach (var share in work.Excess)
        {
            var line = ordered[share.LineId];
            lines.Add(new DocumentLineInput
            {
                Id = SiteStatement.LineId(row.DocumentId, share.LineId),
                ItemId = line.ItemId,
                ItemNumber = line.ItemNumber,
                Name = line.Name,
                Description = Text.In(language, "site.Invoice.Excess"),
                Quantity = share.Excess,
                Unit = line.Unit,
                UnitPrice = line.UnitPrice,
                DiscountPercent = line.DiscountPercent,
                TaxCase = line.OwnTaxCase,
                RateClass = line.RateClass,
            });
        }

        foreach (var extra in work.Extras)
        {
            lines.Add(new DocumentLineInput
            {
                Id = SiteStatement.LineId(row.DocumentId, extra.AppId),
                Name = extra.Description,
                Description = string.Join(": ", new[] { extra.Location, extra.Formula }.Where(t => !string.IsNullOrEmpty(t))),
                Quantity = extra.Quantity,
                Unit = extra.Unit,
                UnitPrice = extra.UnitPrice!.Value,
                RateClass = TaxRateClasses.Standard,
            });
        }

        if (site.ReverseCharge && !(await _scope.CompanyAsync(ct)).SmallBusiness)
        {
            // only a proposal: the note, the rate and what the buyer must bring along say the tax cases, and a line with a case of its own keeps it. Who levies no tax (§ 19 UStG) leaves
            // none to the buyer either (§ 13b Abs. 5 UStG)
            head = head with { TaxCase = TaxCaseKeys.ReverseCharge, ExemptionReason = null };
        }

        if (site.PrivateCustomer && _scope.LabourNote)
        {
            lines = await WithLabourAsync(lines, ct);
        }

        head = head with
        {
            Subject = SiteStatement.Subject(site, row.Kind, row.Sequence, language),
            SupplyDate = from,
            SupplyDateTo = to == from ? null : to,
            Lines = lines,
        };
        var saved = made is null ? await _scope.Documents.CreateAsync(InvoiceType, head, ct) : await _scope.Documents.UpdateAsync(made.Id, head, made.Revision, ct);
        return await StateAsync(site, row, saved, [.. earlier.Where(e => e.Counts)], ct);
    }

    /// <summary>The draft with exactly the quantities of <paramref name="work"/>, if nobody took from the orders since they were looked at.</summary>
    private async Task<DocumentDto> SuccessorAsync(Guid id, List<OrderOfSite> orders, Work work, CancellationToken ct)
    {
        var used = orders.Where(o => o.Lines.Any(l => work.Taken.Exists(t => t.LineId == l.Id))).Select(o => o.Row.OrderId).ToList();
        DocumentDto made;
        try
        {
            made = await _scope.Documents.CreateSuccessorAsync(new SuccessorInput(InvoiceType, used, [.. work.Taken.Select(t => new SuccessorLineInput(t.LineId, t.Quantity))], id), ct);
        }
        catch (BizException ex) when (ex.Code is "quantity_exceeds_open" or "source_not_issued")
        {
            throw new BilledMeanwhile();
        }

        // the core holds the orders now: what they say is what stays
        var now = await _scope.QuantitiesAsync(orders, ct);
        foreach (var (line, before) in work.Quantities)
        {
            var wanted = work.Taken.Find(t => t.LineId == line)?.Quantity ?? 0m;
            if (!now.TryGetValue(line, out var after) || after.Taken + after.Drafted != before.Taken + before.Drafted + wanted)
            {
                throw new BilledMeanwhile();
            }
        }

        return made;
    }

    /// <summary>The share of labour of every line whose article says it: a service is all labour, goods are none. What nobody said is asked for.</summary>
    private async Task<List<DocumentLineInput>> WithLabourAsync(List<DocumentLineInput> lines, CancellationToken ct)
    {
        var items = (await _scope.Items.FindManyAsync([.. lines.Select(l => l.ItemId).OfType<Guid>().Distinct()], ct)).ToDictionary(i => i.AppId, i => i.Kind);
        return
        [
            .. lines.Select(l =>
            {
                if (l.Kind != DocumentLineKind.Item || l.Extensions?.ContainsKey(SiteNames.LabourExtension) == true || l.ItemId is not { } item || !items.TryGetValue(item, out var kind))
                {
                    return l;
                }

                var data = new Dictionary<string, JsonElement>(l.Extensions ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal)
                {
                    [SiteNames.LabourExtension] = LabourLines.Data(kind == ItemKind.Service ? 100m : 0m),
                };
                return l with { Extensions = data };
            }),
        ];
    }

    private async Task<string> LanguageAsync(DocumentDto document, CancellationToken ct) => BizLanguages.Normalize(document.Language ?? (await _scope.CompanyAsync(ct)).Language);

    /// <summary>The draft with its statement; it is saved only when something changed.</summary>
    private async Task<DocumentDto> StateAsync(BuildingSite site, SiteInvoice row, DocumentDto document, List<InvoiceOfSite> earlier, CancellationToken ct)
    {
        var statement = await WriteAsync(site, row, document, earlier, ct);
        return SiteStatement.Has(document.ClosingText, site.Number, statement)
            ? document
            : await _scope.Documents.UpdateAsync(document.Id, DocumentInputs.From(document) with { ClosingText = SiteStatement.Put(document.ClosingText, site.Number, statement) }, document.Revision, ct);
    }

    private async Task<string> WriteAsync(BuildingSite site, SiteInvoice row, DocumentDto document, List<InvoiceOfSite> earlier, CancellationToken ct) =>
        SiteStatement.Write(site, row, document, earlier, site.PrivateCustomer && _scope.LabourNote ? LabourLines.Of(document) : null, await LanguageAsync(document, ct));

    /// <summary>A draft that is there already: its lines stay as somebody left them, its statement and what is kept back follow the site.</summary>
    private async Task<Made> RefreshAsync(SiteDbContext db, BuildingSite site, SiteInvoice row, CancellationToken ct)
    {
        if (row.Kind == SiteInvoiceKind.Final)
        {
            RequireDueDay(site);
        }

        (row.RetentionPercent, row.RetentionDueDate) = (site.RetentionPercent, site.RetentionDueDate);
        await db.SaveChangesAsync(ct);
        var document = await _scope.Documents.GetAsync(row.DocumentId, ct) ?? throw SiteScope.NotFound();
        var earlier = (await OfAsync(db, site, drafts: false, ct)).Where(e => e.Counts && e.Document.Id != document.Id).ToList();
        return new Made(site, row, await StateAsync(site, row, document, earlier, ct), earlier, null, Existing: true);
    }

    private async Task<SiteBillingPreviewDto> PreviewOfAsync(SiteDbContext db, Made made, CancellationToken ct)
    {
        var (document, row, site) = (made.Document, made.Row, made.Site);
        var billed = new InvoiceOfSite(document, row, SiteInvoices.SharesOf(document));
        var statement = ProgressBilling.Statement([.. made.Earlier.Select(e => e.Billed)], billed.Billed, document.Totals.Rounding);
        var excess = (await _scope.OrdersAsync(db, [site.Id], ct)).SelectMany(o => o.Lines).Select(l => SiteStatement.LineId(document.Id, l.Id)).ToHashSet();
        return new SiteBillingPreviewDto
        {
            SiteId = site.AppId,
            Kind = row.Kind,
            Basis = row.Basis,
            Subject = document.Subject ?? string.Empty,
            From = document.SupplyDate ?? document.DocumentDate,
            To = document.SupplyDateTo ?? document.SupplyDate ?? document.DocumentDate,
            PriceMode = document.PriceMode,
            Lines =
            [
                .. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new SiteBillingLineDto(
                    l.SourceLineId is not null ? SiteBillingSource.Order : excess.Contains(l.Id) ? SiteBillingSource.Excess : SiteBillingSource.Extra, l.Name, l.Quantity, l.Unit, l.UnitPrice, l.Amount)),
            ],
            Earlier = [.. made.Earlier.Select(e => e.ToDto())],
            Taxes = billed.Taxes,
            Net = document.Totals.Net,
            Tax = document.Totals.Tax,
            Gross = document.Totals.Gross,
            Retention = statement.Retention,
            RetentionDueDate = row.RetentionDueDate,
            Payable = statement.Payable,
            Currency = document.Currency,
            Statement = await WriteAsync(site, row, document, made.Earlier, ct),
            Unmeasured = made.Work?.Unknown ?? [],
            Assumed = made.Work?.Assumed ?? [],
            WaitsForFinal = made.Work?.Waits ?? false,
        };
    }

    // ------------------------------------------------------------------------------------------------------------- what an invoice lacks

    /// <summary>What is wrong with an invoice as it is about to be saved or issued (<see cref="SiteInvoiceValidator"/>).</summary>
    internal async Task<SiteInvoiceProblems> ProblemsAsync(DocumentDto document, CancellationToken ct)
    {
        var row = await Db.SiteInvoice.AsNoTracking().Include(i => i.Site).FirstOrDefaultAsync(i => i.DocumentId == document.Id, ct);
        if (row is null)
        {
            // a copy bills work no order and no site knows of
            var subject = document.Subject;
            var named = string.IsNullOrEmpty(subject) || document.Lines.Any(l => l.SourceLineId is not null)
                ? []
                : await Db.BuildingSite.AsNoTracking().Where(s => subject.Contains(s.Number)).Select(s => s.Number).ToListAsync(ct);
            return new SiteInvoiceProblems(named.Find(n => Names(subject, n)), false, false, 0);
        }

        // what is kept back follows the site as long as it is a draft, so the statement has to say what the site says now
        var site = row.Site!;
        (row.RetentionPercent, row.RetentionDueDate) = (site.RetentionPercent, site.RetentionDueDate);
        var earlier = (await OfAsync(Db, site, drafts: false, ct)).Where(e => e.Counts && e.Document.Id != document.Id).ToList();
        var stale = !SiteStatement.Has(document.ClosingText, site.Number, await WriteAsync(site, row, document, earlier, ct));
        var labour = site.PrivateCustomer && _scope.LabourNote && LabourLines.Of(document) is null;
        var missing = 0;
        if (row.Kind == SiteInvoiceKind.Final)
        {
            var orders = (await _scope.OrdersAsync(Db, [site.Id], ct)).Where(o => o.Counts).ToList();
            var shares = ProgressBilling.Shares(SiteScope.LinesOf(
                orders, await _scope.QuantitiesAsync(orders, ct), await SiteScope.DoneAsync(Db, [site.Id], ct), rest: row.Basis == BillingBasis.Percent));
            var here = document.Lines.Select(l => l.Id).ToHashSet();
            missing = shares.Lines.Count(s => s.Quantity != 0m)
                + shares.Lines.Count(s => s.Excess != 0m && !here.Contains(SiteStatement.LineId(document.Id, s.LineId)))
                + (await ExtrasAsync(Db, site, ct)).Count(e => !here.Contains(SiteStatement.LineId(document.Id, e.AppId)));
        }

        return new SiteInvoiceProblems(null, stale, labour, missing);
    }

    /// <summary>The site an invoice was made for; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<Guid?> OfInvoiceAsync(Guid document, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.ReadInvoices);
        return await Db.SiteInvoice.AsNoTracking().Where(i => i.DocumentId == document).Select(i => (Guid?)i.Site!.AppId).FirstOrDefaultAsync(ct);
    }

    /// <summary>Whether an invoice is one of a site whose customer is a private person.</summary>
    internal Task<bool> AsksLabourAsync(Guid document, CancellationToken ct) => Db.SiteInvoice.AsNoTracking().AnyAsync(i => i.DocumentId == document && i.Site!.PrivateCustomer, ct);

    // ------------------------------------------------------------------------------------------------------------- what became of an invoice

    /// <summary>Looks at an invoice something happened to. As the system of the company.</summary>
    internal async Task FollowAsync(Guid document, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        if (await Db.SiteInvoice.AsNoTracking().Where(i => i.DocumentId == document).Select(i => (Guid?)i.Site!.AppId).FirstOrDefaultAsync(ct) is not { } id)
        {
            return;
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await SettleAsync(Db, await SiteScope.HoldAsync(Db, id, ct), ct);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Makes up for what nobody told: while the module was off, or for demo data, whose events only the running app delivers. As the system of the company.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        foreach (var document in await Db.SiteInvoice.AsNoTracking().Where(i => i.Status != SiteInvoiceStatus.Cancelled).Select(i => i.DocumentId).ToListAsync(ct))
        {
            await FollowAsync(document, ct);
        }
    }

    /// <summary>Brings the rows of a held site to where their documents stand now; answers with those that are there.</summary>
    private async Task<List<SiteInvoice>> SettleAsync(SiteDbContext db, BuildingSite site, CancellationToken ct)
    {
        var rows = await db.SiteInvoice.Where(i => i.SiteId == site.Id).OrderBy(i => i.Id).ToListAsync(ct);
        foreach (var row in rows.Where(r => r.Status != SiteInvoiceStatus.Cancelled))
        {
            row.Site = site;
            var phase = (await _scope.AsSystemAsync(d => d.IssuedAsync(new IssuedDocumentQuery([InvoiceType], Ids: [row.DocumentId]), ct))).FirstOrDefault()?.Phase
                ?? (await _scope.AsSystemAsync(d => d.GetAsync(row.DocumentId, ct)))?.Phase;
            switch (phase)
            {
                case DocumentPhase.Draft:
                    break;
                case DocumentPhase.Issued:
                    if (row.Status == SiteInvoiceStatus.Draft)
                    {
                        row.Status = SiteInvoiceStatus.Issued;
                        db.ShowAnew(site);
                        await FreeUnbilledAsync(db, site, row, ct);
                    }

                    break;
                case null:
                    // deleted as a draft
                    row.UpdateState = UpdateState.Deleted;
                    await FreeAsync(db, site, row, null, ct);
                    break;
                default:
                    // taken back completely
                    row.Status = SiteInvoiceStatus.Cancelled;
                    await FreeAsync(db, site, row, null, ct);
                    break;
            }
        }

        return [.. rows.Where(r => r.UpdateState != UpdateState.Deleted)];
    }

    /// <summary>What was taken off a draft before it was issued waits for the next invoice: its sheets are covered by none.</summary>
    private async Task FreeUnbilledAsync(SiteDbContext db, BuildingSite site, SiteInvoice row, CancellationToken ct)
    {
        if (row.Kind == SiteInvoiceKind.Final)
        {
            return;
        }

        var orders = (await _scope.OrdersAsync(db, [site.Id], ct)).Where(o => o.Counts).ToList();
        var open = ProgressBilling.Shares(SiteScope.LinesOf(orders, await _scope.QuantitiesAsync(orders, ct), await SiteScope.DoneAsync(db, [site.Id], ct))).Lines.Where(s => s.Quantity != 0m).Select(s => (Guid?)s.LineId).ToList();
        if (open.Count > 0)
        {
            await FreeAsync(db, site, row, open, ct);
        }
    }

    /// <summary>The sheets and states the invoice covers can be billed again; only those with one of <paramref name="lines"/> when given.</summary>
    private static async Task FreeAsync(SiteDbContext db, BuildingSite site, SiteInvoice row, List<Guid?>? lines, CancellationToken ct)
    {
        db.ShowAnew(site);
        foreach (var sheet in await db.Measurement.Where(m => m.InvoiceId == row.Id && (lines == null || db.MeasurementLine.Any(l => l.MeasurementId == m.Id && lines.Contains(l.OrderLineId)))).ToListAsync(ct))
        {
            (sheet.InvoiceId, sheet.Invoice) = (null, null);
        }

        foreach (var state in await db.LineProgress.Where(p => p.InvoiceId == row.Id && (lines == null || lines.Contains(p.OrderLineId))).ToListAsync(ct))
        {
            (state.Site, state.InvoiceId, state.Invoice) = (site, null, null);
        }
    }

    /// <summary>What an invoice takes.</summary>
    /// <param name="Quantities">What the orders said when it was worked out.</param>
    /// <param name="Taken">The quantities of lines of the orders.</param>
    /// <param name="Excess">What was done beyond them.</param>
    /// <param name="Extras">The extra work.</param>
    /// <param name="Unknown">Lines nobody said anything about.</param>
    /// <param name="Assumed">Lines nobody said anything about that are billed all the same.</param>
    /// <param name="Waits">Whether something waits for the final invoice.</param>
    private sealed record Work(Dictionary<Guid, DocumentOpenQuantity> Quantities, List<ProgressShare> Taken, List<ProgressShare> Excess, List<MeasurementLine> Extras, List<string> Unknown, List<string> Assumed, bool Waits);

    /// <summary>A draft that was made or found.</summary>
    private sealed record Made(BuildingSite Site, SiteInvoice Row, DocumentDto Document, List<InvoiceOfSite> Earlier, Work? Work, bool Existing);

    /// <summary>Ends the look at an invoice: everything it made goes with the transaction.</summary>
    private sealed class Looked(SiteBillingPreviewDto preview) : Exception
    {
        public SiteBillingPreviewDto Preview => preview;
    }

    /// <summary>An order was billed elsewhere between the look at it and the draft.</summary>
    private sealed class BilledMeanwhile : Exception;
}

/// <summary>What an invoice lacks.</summary>
/// <param name="Unknown">The number of a site it names although it is none of its invoices.</param>
/// <param name="Stale">Whether its statement does not say what its lines and the other invoices say.</param>
/// <param name="Labour">Whether the share of labour of a line is not known.</param>
/// <param name="Missing">How many lines of the site are not on the final invoice.</param>
internal sealed record SiteInvoiceProblems(string? Unknown, bool Stale, bool Labour, int Missing);

/// <summary>What the module invoicing and the document core tell: every news only says which invoice to look at, so twice, late and in any order come to the same.</summary>
internal sealed class SiteBillingHandler(SiteBillingService billing) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Type == DocumentEvents.Deleted
            ? envelope.DataAs<DocumentDeletedEvent>() is { TypeId: InvoicingDocuments.Invoice } deleted ? billing.FollowAsync(deleted.AppId, ct) : Task.CompletedTask
            : billing.FollowAsync(envelope.DataAs<InvoiceEvent>().AppId, ct);
    }
}
