using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Rental.Business;

/// <summary>What the services of the module share in one call: who acts, today in the company, the settings, the other modules, the rows they hold and what is taken.</summary>
internal sealed class RentalScope(IServiceProvider services, RentalDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<RentalModule> settings)
{
    /// <summary>The right of the module contacts to read them.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>The right of the module items to read them.</summary>
    public const string ReadItems = "items.read";

    public RentalDbContext Db => db;

    public IServiceProvider Services => services;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IDocumentEditor Editor => services.GetRequiredService<IDocumentEditor>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IStockBooking Stock => services.GetRequiredService<IStockBooking>();

    public IStockReader Levels => services.GetRequiredService<IStockReader>();

    public INumbers Numbers => services.GetRequiredService<INumbers>();

    /// <summary>When the rent of a new contract is billed.</summary>
    public RentalCycle DefaultCycle => Enum.TryParse<RentalCycle>(settings.Get(RentalModule.CycleKey), out var cycle) && Enum.IsDefined(cycle) ? cycle : RentalCycle.AtEnd;

    /// <summary>Whether nothing is handed out before the deposit is there.</summary>
    public bool DepositRequired => settings.GetBool(RentalModule.DepositRequiredKey);

    /// <summary>The hour something has to be back; it is only shown.</summary>
    public int ReturnHour => Math.Clamp(settings.GetInt(RentalModule.ReturnHourKey, RentalModule.DefaultReturnHour), 0, 23);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct) => await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct) ?? throw NoCompany();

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

    public static BizException NotFound() => new("not_found", "rental.Error.NotFound");

    /// <summary>What the database says to an id that is there already, before anything else is checked: a form sent twice is no other mistake.</summary>
    public static BizException Taken() => new("id_taken", "kernel.Error.IdTaken") { Field = "Id" };

    /// <summary>A refusal at a field.</summary>
    public static BizException At(string field, string code, string textKey, params object[] args) => new(code, textKey, args) { Field = field };

    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is { Length: var length } && length > max ? throw At(field, "too_long", "rental.Error.TooLong", max) : clean;
    }

    /// <summary>A text of another module cut to what the column takes.</summary>
    public static string? Cut(string? text, int max) => text is { Length: var length } && length > max ? text[..max] : text;

    /// <summary>A price or a deposit.</summary>
    /// <exception cref="BizException"><c>price</c> at <paramref name="field"/>.</exception>
    public static decimal? Price(decimal? price, string field) => price is null || RentalRules.IsPrice(price.Value) ? price : throw At(field, "price", "rental.Error.Price");

    public static Guid NewId(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    /// <summary>A day in the language of the one who acts, for a refusal.</summary>
    public string Day(DateOnly day) => day.ToString("d", HomeClock.CultureOf(Actor.Language));

    /// <summary>An amount in the currency of the company and the language of the one who acts, for a refusal.</summary>
    public async Task<string> MoneyAsync(decimal amount, CancellationToken ct) => HomeClock.Money(amount, (await CompanyAsync(ct)).Currency, HomeClock.CultureOf(Actor.Language));

    // ------------------------------------------------------------------------------------------------------------- the rows that are held

    /// <summary>The contract, held until the running transaction ends. Whoever holds units as well takes the contract first, and then the units by their id.</summary>
    /// <exception cref="BizException"><c>not_found</c>.</exception>
    public static async Task<RentalContract> HoldAsync(RentalDbContext context, Guid contract, CancellationToken ct) =>
        await context.RentalContract.FirstOrDefaultAsync(c => c.AppId == contract, ct) is { } found && await context.LockAsync(found, ct) ? found : throw NotFound();

    /// <summary>The units, held until the running transaction ends, always in the same order: nobody decides about what is free at the same time.</summary>
    public static async Task<Dictionary<long, RentalUnit>> HoldUnitsAsync(RentalDbContext context, IEnumerable<long> units, CancellationToken ct)
    {
        var held = new Dictionary<long, RentalUnit>();
        foreach (var id in units.Distinct().Order())
        {
            if (await context.RentalUnit.FirstOrDefaultAsync(u => u.Id == id, ct) is not { } unit || !await context.LockAsync(unit, ct))
            {
                throw At(nameof(RentalLineInput.UnitId), "unit_not_found", "rental.Error.UnitNotFound");
            }

            held.Add(id, unit);
        }

        return held;
    }

    /// <summary>The lines of a contract in their order, each with its contract.</summary>
    public static async Task<List<RentalLine>> LinesAsync(RentalDbContext context, RentalContract contract, CancellationToken ct)
    {
        var lines = await context.RentalLine.Include(l => l.Unit).Where(l => l.ContractId == contract.Id).OrderBy(l => l.Id).ToListAsync(ct);
        lines.ForEach(l => l.Contract = contract);
        return lines;
    }

    /// <summary>
    /// Saves a change of a held contract. Its revision rises also when only a line, the deposit or what is billed changed, so whoever decides on an older page hears it; the history names
    /// what changed and not the contract as well.
    /// </summary>
    public async Task SaveAsync(RentalDbContext context, RentalContract contract, CancellationToken ct)
    {
        var before = contract.Revision;
        await context.SaveChangesAsync(ct);
        if (contract.Revision != before)
        {
            return;
        }

        var (now, person, after) = (Now, Actor.PersonId, before + 1);
        await context.RentalContract.Where(c => c.Id == contract.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Revision, after).SetProperty(c => c.UpdateDate, now).SetProperty(c => c.UpdateUserId, person), ct);
        await context.LogChangeAsync<RentalContract>(contract.AppId, after, ChangeKind.Updated, ct);
        await context.Entry(contract).ReloadAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- what is taken

    /// <summary>What takes pieces of <paramref name="units"/> on a day of <paramref name="period"/>: the lines of contracts that hold units, and are not back.</summary>
    public static async Task<List<UnitUse>> UsesAsync(RentalDbContext context, IReadOnlyCollection<long> units, RentalPeriod period, DateOnly today, long? exceptContract, CancellationToken ct)
    {
        var (from, to) = period;
        var found = await context.RentalLine.AsNoTracking()
            .Where(l => units.Contains(l.UnitId) && l.ReturnedOn == null && l.ContractId != exceptContract
                && (l.Contract!.Status == RentalStatus.Reserved || l.Contract.Status == RentalStatus.Out)
                && (l.FromDate <= to || l.HandedOutOn != null) && (l.ToDate >= from || l.HandedOutOn != null))
            .Select(l => new { l.UnitId, Contract = l.Contract!.AppId, l.Contract.Number, l.Contract.ContactName, l.FromDate, l.ToDate, l.HandedOutOn, l.Quantity })
            .ToListAsync(ct);
        return
        [
            .. found.Select(l => new UnitUse(
                    l.UnitId, l.Contract, l.Number, l.ContactName, RentalRules.Taken(new RentalPeriod(l.FromDate, l.ToDate), l.HandedOutOn, today), l.Quantity, l.HandedOutOn is not null,
                    l.HandedOutOn is not null && l.ToDate < today))
                .Where(u => u.Period.Touches(period)).OrderBy(u => u.Period.From).ThenBy(u => u.Number, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Refuses when a unit has not enough free pieces for <paramref name="wanted"/>. It holds the units first, so of two contracts that want the last piece at once one waits, and then sees
    /// that it is taken.
    /// </summary>
    /// <param name="context">The context of the running transaction, with everything that is to count already saved or among <paramref name="lines"/>.</param>
    /// <param name="contract">The held contract.</param>
    /// <param name="lines">All of its lines as they will be: they take pieces from each other too.</param>
    /// <param name="wanted">The lines that need their pieces, and on which days.</param>
    /// <param name="field">The field the refusal stands at.</param>
    /// <param name="blockedToo">Whether a blocked unit is refused; a contract is made longer also when its unit is blocked for others.</param>
    /// <param name="today">Today in the company.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>unit_blocked</c>, <c>not_free</c>.</exception>
    public Task DemandFreeAsync(
        RentalDbContext context, RentalContract contract, IReadOnlyList<RentalLine> lines, IReadOnlyList<(RentalLine Line, RentalPeriod Period)> wanted, string field, bool blockedToo, DateOnly today,
        CancellationToken ct) => DemandFreeAsync(context, contract, lines, wanted, field, blockedToo, today, [], reservedToo: true, ct);

    /// <summary>
    /// The same for a hand-out: the lines of <paramref name="leaving"/> take their pieces from today on. Without <paramref name="reservedToo"/> only what is really out counts, for days a line
    /// holds already: a piece that stands there goes to whoever comes first, also when another one is late or broken and not everybody who reserved can get one.
    /// </summary>
    /// <exception cref="BizException"><c>unit_blocked</c>, <c>not_free</c>.</exception>
    public async Task DemandFreeAsync(
        RentalDbContext context, RentalContract contract, IReadOnlyList<RentalLine> lines, IReadOnlyList<(RentalLine Line, RentalPeriod Period)> wanted, string field, bool blockedToo, DateOnly today,
        IReadOnlyCollection<RentalLine> leaving, bool reservedToo, CancellationToken ct)
    {
        if (wanted.Count == 0)
        {
            return;
        }

        var units = await HoldUnitsAsync(context, wanted.Select(w => w.Line.UnitId), ct);
        var all = new RentalPeriod(wanted.Min(w => w.Period.From), wanted.Max(w => w.Period.To));
        var others = (await UsesAsync(context, [.. units.Keys], all, today, contract.Id, ct)).Where(u => reservedToo || u.IsOut).ToLookup(u => u.UnitId, u => new RentalUse(u.Period, u.Quantity));
        foreach (var (line, period) in wanted)
        {
            var unit = units[line.UnitId];
            if (blockedToo && !unit.IsAvailable)
            {
                throw At(field, "unit_blocked", "rental.Error.UnitBlocked", unit.Name);
            }

            var own = lines.Where(l => l != line && l.UnitId == line.UnitId && l.ReturnedOn is null && (reservedToo || l.HandedOutOn is not null || leaving.Contains(l)))
                .Select(l => new RentalUse(leaving.Contains(l) ? new RentalPeriod(today, l.ToDate) : RentalRules.Taken(l.Period, l.HandedOutOn, today), l.Quantity));
            var free = RentalRules.Free(Math.Max(0, unit.Quantity - unit.OutOfService), others[line.UnitId].Concat(own), period);
            if (free < line.Quantity)
            {
                throw free == 0
                    ? At(field, "not_free", "rental.Error.NotFree", unit.Name, Day(period.From), Day(period.To))
                    : At(field, "not_free", "rental.Error.NotFree.Some", unit.Name, Day(period.From), Day(period.To), free);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- money

    /// <summary>
    /// The lines of invoices that are gone although their draft or invoice still stands: somebody took them out. One whose whole invoice is gone is not among them, that is news of its own.
    /// Read as the system of the company: whoever closes a contract hears that something is missing also without the right to read invoices.
    /// </summary>
    public async Task<HashSet<Guid>> MissingAsync(IEnumerable<(Guid Invoice, Guid Line)> billed, CancellationToken ct)
    {
        var missing = new HashSet<Guid>();
        var invoices = billed.ToLookup(b => b.Invoice, b => b.Line);
        if (invoices.Count == 0 || Actor.CompanyId is not { } company)
        {
            return missing;
        }

        using var system = host.RunAs(BizActor.System(company));
        foreach (var lines in invoices)
        {
            if (await Documents.GetAsync(lines.Key, ct) is { Phase: DocumentPhase.Draft or DocumentPhase.Issued } invoice)
            {
                missing.UnionWith(lines.Except(invoice.Lines.Select(l => l.Id)));
            }
        }

        return missing;
    }

    /// <summary>What a contract billed, as <see cref="MissingAsync(IEnumerable{ValueTuple{Guid, Guid}}, CancellationToken)"/> asks for it. Days that cost nothing are missed by nobody.</summary>
    public Task<HashSet<Guid>> MissingAsync(IEnumerable<RentalBilling> billings, IEnumerable<RentalDeposit> deposits, CancellationToken ct) => MissingAsync(
        [
            .. billings.Where(b => b.Amount > 0m).Select(b => (b.InvoiceId, b.InvoiceLineId)),
            .. deposits.Where(d => d.InvoiceId is not null && d.InvoiceLineId is not null).Select(d => (d.InvoiceId!.Value, d.InvoiceLineId!.Value)),
        ], ct);

    /// <summary>What the units of a contract suggest as a deposit; null when one of them says nothing.</summary>
    public static decimal? Suggested(IReadOnlyCollection<RentalLine> lines) => lines.Any(l => l.Deposit is null) ? null : lines.Sum(l => l.Deposit!.Value * l.Quantity);

    /// <summary>The sections of <paramref name="line"/> that are over on <paramref name="until"/> and on no invoice.</summary>
    public static IReadOnlyList<RentalSection> Open(RentalLine line, RentalCycle cycle, IEnumerable<RentalBilling> billed, DateOnly? until) =>
        RentalRules.Sections(line.Prices, line.Period, cycle, billed.Where(b => b.LineId == line.Id).Select(b => b.Period), until);

    /// <summary>What the lines cost that is on no invoice, whenever it is due.</summary>
    public static decimal Unbilled(IEnumerable<RentalLine> lines, RentalCycle cycle, IReadOnlyCollection<RentalBilling> billed) =>
        lines.Sum(l => l.Quantity * Open(l, cycle, billed, null).Sum(s => s.Amount));

    /// <summary>The last day the rent of a contract is billed for when nobody names one: what is over by today, and everything once all is back.</summary>
    public static DateOnly DueUntil(RentalContract contract, DateOnly today) => contract.Status == RentalStatus.Returned && contract.ToDate > today ? contract.ToDate : today;

    /// <summary>The contract with its lines as an event says it.</summary>
    public static RentalContractEvent Event(RentalContract contract, IEnumerable<RentalLine> lines) => new()
    {
        Id = contract.AppId,
        Number = contract.Number,
        Status = contract.Status,
        ContactId = contract.ContactId,
        FromDate = contract.FromDate,
        ToDate = contract.ToDate,
        Lines = [.. lines.Select(l => new RentalEventLine(l.AppId, l.Unit!.AppId, l.Unit.Number, l.Quantity, l.FromDate, l.ToDate, l.HandedOutOn, l.ReturnedOn, l.ReturnState))],
    };
}

/// <summary>A line that takes pieces of a unit.</summary>
internal sealed record UnitUse(long UnitId, Guid Contract, string Number, string? ContactName, RentalPeriod Period, int Quantity, bool IsOut, bool IsLate);
