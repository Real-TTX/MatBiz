using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Site.Data;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Site.Business;

/// <summary>What the services of the module share in one call: who acts, today in the company, the settings, the other modules, the rows they hold, and the orders of a site.</summary>
internal sealed class SiteScope(IServiceProvider services, SiteDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<SiteModule> settings)
{
    /// <summary>The right of the module contacts to read them.</summary>
    public const string ReadContacts = "contacts.read";

    public SiteDbContext Db => db;

    public IServiceProvider Services => services;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IPeopleReader People => services.GetRequiredService<IPeopleReader>();

    public INumbers Numbers => services.GetRequiredService<INumbers>();

    public ICustomFields Fields => services.GetRequiredService<ICustomFields>();

    /// <summary>What a customer keeps back of a new site, in percent.</summary>
    public decimal RetentionPercent => settings.GetDecimal(SiteModule.RetentionKey, 0m) is var percent && SiteRules.IsRetention(percent) ? percent : 0m;

    /// <summary>What an invoice goes by unless somebody says it.</summary>
    public BillingBasis DefaultBasis => Enum.TryParse<BillingBasis>(settings.Get(SiteModule.BasisKey), out var basis) ? basis : BillingBasis.Measured;

    /// <summary>
    /// What the next invoice of every one of <paramref name="sites"/> goes by unless somebody says it: what the last one that is issued went by, and without one the setting. Pages, API
    /// and the next step all ask here. Whether one is issued say the documents: the news of it may still be on its way to the row.
    /// </summary>
    public async Task<Dictionary<long, BillingBasis>> BasesAsync(SiteDbContext context, IReadOnlyCollection<long> sites, CancellationToken ct)
    {
        var rows = await context.SiteInvoice.AsNoTracking().Where(i => sites.Contains(i.SiteId) && i.Status != SiteInvoiceStatus.Cancelled).OrderBy(i => i.Id)
            .Select(i => new { i.SiteId, i.Basis, i.DocumentId }).ToListAsync(ct);
        var ids = rows.Select(r => r.DocumentId).ToList();
        var issued = ids.Count == 0
            ? []
            : (await AsSystemAsync(d => d.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice], Ids: ids), ct))).Where(d => d.Phase == DocumentPhase.Issued).Select(d => d.Id).ToHashSet();
        var last = rows.Where(r => issued.Contains(r.DocumentId)).GroupBy(r => r.SiteId).ToDictionary(g => g.Key, g => g.Last().Basis);
        return sites.ToDictionary(s => s, s => last.TryGetValue(s, out var basis) ? basis : DefaultBasis);
    }

    /// <summary>Whether invoices for private customers say how much of them is labour.</summary>
    public bool LabourNote => settings.GetBool(SiteModule.LabourNoteKey);

    /// <summary>Whether the one who acts sees what orders come to.</summary>
    public bool SeesOrders => Actor.Has(SiteModule.ReadOrders);

    /// <summary>Whether the one who acts sees invoices.</summary>
    public bool SeesInvoices => Actor.Has(SiteModule.ReadInvoices);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct) =>
        await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct) ?? throw NoCompany();

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw NoCompany();
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");

    public static BizException NotFound() => new("not_found", "site.Error.NotFound");

    /// <summary>What the database says to an id that is there already, before anything else is checked: a form sent twice is no other mistake.</summary>
    public static BizException Taken() => new("id_taken", "kernel.Error.IdTaken") { Field = "Id" };

    /// <summary>A refusal at a field.</summary>
    public static BizException At(string field, string code, string textKey, params object[] args) => new(code, textKey, args) { Field = field };

    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is { Length: var length } && length > max ? throw At(field, "too_long", "site.Error.TooLong", max) : clean;
    }

    public static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    public static Guid NewId(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    /// <summary>The names of <paramref name="persons"/> who are members of the company now.</summary>
    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IEnumerable<long> persons, CancellationToken ct)
    {
        var ids = persons.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<long, string>() : (await People.FindAsync(ids, ct)).ToDictionary(p => p.PersonId, p => p.Name);
    }

    /// <summary>The site, held until the running transaction ends: whoever measures, bills or changes it takes it first, so everybody decides after the one before.</summary>
    /// <exception cref="BizException"><c>not_found</c>.</exception>
    public static async Task<BuildingSite> HoldAsync(SiteDbContext context, Guid site, CancellationToken ct) =>
        await context.BuildingSite.FirstOrDefaultAsync(s => s.AppId == site, ct) is { } found && await context.LockAsync(found, ct) ? found : throw NotFound();

    /// <summary>The sheet with its site, both held.</summary>
    /// <exception cref="BizException"><c>not_found</c>.</exception>
    public static async Task<Measurement> HoldSheetAsync(SiteDbContext context, Guid sheet, CancellationToken ct)
    {
        var site = await context.Measurement.Where(m => m.AppId == sheet).Select(m => (Guid?)m.Site!.AppId).FirstOrDefaultAsync(ct) ?? throw NotFound();
        var held = await HoldAsync(context, site, ct);
        var found = await context.Measurement.FirstOrDefaultAsync(m => m.AppId == sheet, ct);
        if (found is null || !await context.LockAsync(found, ct))
        {
            throw NotFound();
        }

        found.Site = held;
        return found;
    }

    /// <summary>Stops whoever wants to measure at a site that is closed or has its final invoice, also as a draft.</summary>
    /// <exception cref="BizException"><c>site_closed</c>, <c>site_settled</c>.</exception>
    public async Task RequireOpenAsync(SiteDbContext context, BuildingSite site, CancellationToken ct)
    {
        if (!SiteRules.IsOpen(site.Status))
        {
            throw new BizException("site_closed", "site.Error.Closed");
        }

        if (await context.SiteInvoice.Where(i => i.SiteId == site.Id && i.Kind == SiteInvoiceKind.Final && i.Status != SiteInvoiceStatus.Cancelled)
                .Select(i => (SiteInvoiceStatus?)i.Status).FirstOrDefaultAsync(ct) is { } final)
        {
            throw await SettledAsync(context, site, final, ct);
        }
    }

    /// <summary>The refusal at a site with a final invoice. It names the way out when there is one: a draft can be deleted, one that is out of date can be cancelled. Who may not see invoices does not hear of it.</summary>
    public async Task<BizException> SettledAsync(SiteDbContext context, BuildingSite site, SiteInvoiceStatus final, CancellationToken ct) => new(
        "site_settled",
        !SeesInvoices ? "site.Error.Settled"
            : final == SiteInvoiceStatus.Draft ? "site.Error.FinalDraft"
            : (await OutdatedAsync(context, [site.Id], null, ct)).Count > 0 ? "site.Error.FinalOutdated"
            : "site.Error.Settled");

    /// <summary>The customer of a site: one that is new has to be there, one nobody knows any more stays as it was.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>contact_not_found</c>.</exception>
    public async Task<(Guid? Id, string? Name)> ContactAsync(Guid? wanted, Guid? before, string? name, CancellationToken ct)
    {
        if (wanted is not { } contact)
        {
            return (null, null);
        }

        if (contact == before)
        {
            return (contact, (await Contacts.FindAsync(contact, ct))?.Name ?? name);
        }

        Actor.Demand(ReadContacts);
        return (contact, (await Contacts.FindAsync(contact, ct) ?? throw At("ContactId", "contact_not_found", "site.Error.ContactNotFound")).Name);
    }

    /// <summary>The checked custom fields as they are stored.</summary>
    /// <exception cref="SiteFieldsException">One of them is wrong.</exception>
    public async Task<string?> CustomAsync(IReadOnlyDictionary<string, string[]>? form, System.Text.Json.JsonElement? json, string? before, CancellationToken ct)
    {
        var values = await Fields.ValidateAsync(SiteNames.SiteRecord, form ?? CustomFieldJson.Read(json), before, ct);
        return values.Succeeded ? values.Json : throw new SiteFieldsException(values.Errors);
    }

    // ------------------------------------------------------------------------------------------------------------- what the documents say

    /// <summary>
    /// Reads as the system of the company: who measures needs the lines of the orders, but need not be allowed to open them. Whatever comes out of it is stripped of prices and invoices
    /// before somebody without the right sees it.
    /// </summary>
    public async Task<T> AsSystemAsync<T>(Func<IDocuments, Task<T>> read)
    {
        using (host.RunAs(BizActor.System(Actor.CompanyId)))
        {
            return await read(Documents);
        }
    }

    /// <summary>The orders of <paramref name="sites"/> as they stand now, the first one of each site first.</summary>
    public async Task<List<OrderOfSite>> OrdersAsync(SiteDbContext context, IReadOnlyCollection<long> sites, CancellationToken ct)
    {
        var rows = await context.SiteOrder.AsNoTracking().Where(o => sites.Contains(o.SiteId)).OrderBy(o => o.Id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.OrderId).ToList();
        var documents = (await AsSystemAsync(d => d.IssuedAsync(new IssuedDocumentQuery([SalesDocuments.Order], Ids: ids), ct))).ToDictionary(d => d.Id);
        return [.. rows.Select(r => new OrderOfSite(r, documents.GetValueOrDefault(r.OrderId)))];
    }

    /// <summary>What is ordered, billed and open of the lines of <paramref name="orders"/> that count.</summary>
    public async Task<Dictionary<Guid, DocumentOpenQuantity>> QuantitiesAsync(IEnumerable<OrderOfSite> orders, CancellationToken ct)
    {
        var quantities = new Dictionary<Guid, DocumentOpenQuantity>();
        foreach (var order in orders.Where(o => o.Counts))
        {
            foreach (var line in await AsSystemAsync(d => d.OpenQuantitiesAsync(order.Row.OrderId, InvoicingDocuments.Invoice, ct)))
            {
                quantities[line.LineId] = line;
            }
        }

        return quantities;
    }

    /// <summary>What is done of the lines of the orders of <paramref name="sites"/>: the sums of the sheets that count and the states in percent.</summary>
    public static async Task<Dictionary<Guid, DoneOfLine>> DoneAsync(SiteDbContext context, IReadOnlyCollection<long> sites, CancellationToken ct)
    {
        var done = (await context.MeasurementLine.AsNoTracking()
                .Where(l => sites.Contains(l.Measurement!.SiteId) && l.Measurement.Status == MeasurementStatus.Final && l.OrderLineId != null)
                .GroupBy(l => l.OrderLineId!.Value).Select(g => new { g.Key, Sum = g.Sum(l => l.Quantity) }).ToListAsync(ct))
            .ToDictionary(g => g.Key, g => new DoneOfLine(g.Sum, null, null));
        foreach (var state in await context.LineProgress.AsNoTracking().Where(p => sites.Contains(p.SiteId)).Select(p => new { p.OrderLineId, p.Percent, p.Day }).ToListAsync(ct))
        {
            done[state.OrderLineId] = new DoneOfLine(null, state.Percent, state.Day);
        }

        return done;
    }

    /// <summary>The lines of the orders for the rule (<see cref="ProgressBilling.Shares"/>).</summary>
    /// <param name="orders">The orders that count.</param>
    /// <param name="quantities">What is ordered, billed and open of them.</param>
    /// <param name="done">What is done of them.</param>
    /// <param name="percent">One state for every line of a progress invoice; at 100 what was measured beyond the order stays. Null goes by what is done of each line.</param>
    /// <param name="rest">For the final invoice of a site that is billed in percent: what is done of a line counts, and a line nobody said anything about is done.</param>
    public static List<ProgressLine> LinesOf(
        IEnumerable<OrderOfSite> orders, Dictionary<Guid, DocumentOpenQuantity> quantities, Dictionary<Guid, DoneOfLine> done, decimal? percent = null, bool rest = false) =>
    [
        .. orders.SelectMany(o => o.Lines).Where(l => quantities.ContainsKey(l.Id)).Select(l =>
        {
            var known = quantities[l.Id];

            // what was taken back from the order itself is not ordered any more
            var ordered = known.Taken + known.Drafted + known.Open;
            var state = done.GetValueOrDefault(l.Id)?.Of(l.Quantity);
            if (rest)
            {
                state ??= ordered;
            }
            else if (percent is { } all)
            {
                var at = ProgressBilling.DoneAt(ordered, all);
                state = all == 100m && state is { } measured && Math.Abs(measured) > Math.Abs(at) ? measured : at;
            }

            return new ProgressLine(l.Id, ordered, state, known.Taken, known.Drafted);
        }),
    ];

    /// <summary>
    /// Those of <paramref name="sites"/> whose final invoice is out of date: a progress invoice was cancelled behind it, and its work is on no invoice now. What somebody took back with a
    /// credit note is meant so and does not count.
    /// </summary>
    public async Task<HashSet<long>> OutdatedAsync(SiteDbContext context, IReadOnlyCollection<long> sites, IReadOnlyCollection<OrderOfSite>? orders, CancellationToken ct)
    {
        var rows = (await context.SiteInvoice.AsNoTracking().Where(i => sites.Contains(i.SiteId)).OrderBy(i => i.Id).Select(i => new { i.SiteId, i.Kind, i.Basis, i.DocumentId }).ToListAsync(ct))
            .GroupBy(i => i.SiteId).Where(g => g.Any(i => i.Kind == SiteInvoiceKind.Final) && g.Any(i => i.Kind == SiteInvoiceKind.Progress)).SelectMany(g => g).ToList();
        if (rows.Count == 0)
        {
            return [];
        }

        // the documents say it: the news of a cancelled one may still be on its way to the row
        var ids = rows.Select(r => r.DocumentId).ToList();
        var phases = (await AsSystemAsync(d => d.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice], Ids: ids), ct))).ToDictionary(d => d.Id, d => d.Phase);
        var cancelled = rows.Where(r => r.Kind == SiteInvoiceKind.Progress && phases.TryGetValue(r.DocumentId, out var phase) && phase == DocumentPhase.Cancelled).Select(r => r.SiteId).ToHashSet();
        var finals = rows.Where(r => r.Kind == SiteInvoiceKind.Final && cancelled.Contains(r.SiteId) && phases.TryGetValue(r.DocumentId, out var phase) && phase == DocumentPhase.Issued)
            .GroupBy(r => r.SiteId).ToDictionary(g => g.Key, g => g.Last().Basis);
        if (finals.Count == 0)
        {
            return [];
        }

        List<long> looked = [.. finals.Keys];
        var own = (orders ?? await OrdersAsync(context, looked, ct)).Where(o => o.Counts && finals.ContainsKey(o.Row.SiteId)).ToList();
        var done = await DoneAsync(context, looked, ct);
        var quantities = await QuantitiesAsync(own, ct);
        return
        [
            .. own.GroupBy(o => o.Row.SiteId)
                .Where(g => ProgressBilling.Shares(LinesOf(g, quantities, done, rest: finals[g.Key] == BillingBasis.Percent)).Lines.Any(s => s.Quantity != 0m)).Select(g => g.Key),
        ];
    }

    /// <summary>
    /// Those of <paramref name="sites"/> with work the next progress invoice takes. A sheet or a state no invoice covers is not enough: what goes beyond the order waits for the final
    /// invoice, and an invoice made beside the site may have it already. A line with less done than is billed counts, because somebody has to look at it.
    /// </summary>
    public async Task<HashSet<long>> BillableAsync(SiteDbContext context, IReadOnlyCollection<long> sites, IReadOnlyCollection<OrderOfSite>? orders, CancellationToken ct)
    {
        var marked = await context.Measurement.AsNoTracking()
            .Where(m => sites.Contains(m.SiteId) && m.Status == MeasurementStatus.Final && m.InvoiceId == null && context.MeasurementLine.Any(l => l.MeasurementId == m.Id && l.OrderLineId != null)).Select(m => m.SiteId)
            .Union(context.LineProgress.AsNoTracking().Where(p => sites.Contains(p.SiteId) && p.InvoiceId == null && p.Percent > 0m).Select(p => p.SiteId)).ToListAsync(ct);
        if (marked.Count == 0)
        {
            return [];
        }

        var own = (orders ?? await OrdersAsync(context, marked, ct)).Where(o => o.Counts && marked.Contains(o.Row.SiteId)).ToList();
        var done = await DoneAsync(context, marked, ct);
        var quantities = await QuantitiesAsync(own, ct);
        return
        [
            .. own.GroupBy(o => o.Row.SiteId).Where(g => ProgressBilling.Shares(LinesOf(g, quantities, done)) is var shares && (shares.BelowBilled.Count > 0 || shares.Lines.Any(s => s.Quantity != 0m)))
                .Select(g => g.Key),
        ];
    }
}

/// <summary>An order of a site with its document.</summary>
/// <param name="Row">That it belongs to the site.</param>
/// <param name="Document">The order; null when nobody finds it any more.</param>
internal sealed record OrderOfSite(SiteOrder Row, DocumentDto? Document)
{
    /// <summary>Whether it can be measured and billed: a cancelled order is not.</summary>
    public bool Counts => Document is { Phase: DocumentPhase.Issued };

    /// <summary>Its item lines.</summary>
    public IEnumerable<DocumentLineDto> Lines => Document?.Lines.Where(l => l.Kind == DocumentLineKind.Item) ?? [];
}

/// <summary>What is done of a line of an order.</summary>
/// <param name="Measured">The sum of its sheets; null for a state in percent.</param>
/// <param name="Percent">The state in percent; null when it is measured.</param>
/// <param name="Day">The day of the state in percent; null when it is measured.</param>
internal sealed record DoneOfLine(decimal? Measured, decimal? Percent, DateOnly? Day)
{
    /// <summary>The quantity that is done of <paramref name="ordered"/>.</summary>
    public decimal Of(decimal ordered) => Measured ?? ProgressBilling.DoneAt(ordered, Percent ?? 0m);
}

/// <summary>The custom fields of a site said no: every error by the key of its field (<c>cf.&lt;key&gt;</c> in a form).</summary>
public sealed class SiteFieldsException : BizException
{
    /// <summary>The errors by the key of the field; the first one is the exception's own code, text and field.</summary>
    public SiteFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors)
        : base("invalid", First(errors).Value.TextKey, [.. First(errors).Value.Args])
    {
        Errors = errors;
        Field = "cf." + First(errors).Key;
    }

    /// <summary>The errors by the key of the field.</summary>
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; }

    private static KeyValuePair<string, CustomFieldError> First(IReadOnlyDictionary<string, CustomFieldError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.First();
    }
}
