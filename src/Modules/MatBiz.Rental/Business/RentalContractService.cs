using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Lists;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Rental.Business;

/// <summary>
/// The rental contracts of the company (E-12) for pages and API alike: the list, one contract with its lines, making and changing it, holding its units, handing out, taking back and the
/// deposit. Whoever changes a contract holds its row, and whoever takes something from what is free holds the units too, always in the same order: no piece is given twice for the same
/// day. Billing is <see cref="RentalBillingService"/>.
/// </summary>
public sealed class RentalContractService
{
    /// <summary>The most lines of a contract.</summary>
    public const int MaxLines = 200;

    /// <summary>The most entries of a deposit.</summary>
    public const int MaxDeposits = 200;

    private readonly RentalScope _scope;
    private readonly RentalStock _stock;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal RentalContractService(RentalScope scope, RentalStock stock)
    {
        _scope = scope;
        _stock = stock;
    }

    private RentalDbContext Db => _scope.Db;

    /// <summary>Whether nothing is handed out before the deposit is there.</summary>
    public bool DepositRequired => _scope.DepositRequired;

    /// <summary>The hour something has to be back; it is only shown.</summary>
    public int ReturnHour => _scope.ReturnHour;

    /// <summary>When the rent of a new contract is billed.</summary>
    public RentalCycle DefaultCycle => _scope.DefaultCycle;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _scope.TodayAsync(ct);

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a customer and a unit.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        var language = _scope.Actor.Language;
        var contact = Guid.TryParse(request?.Filters.GetValueOrDefault(ContractList.ContactFilter), out var c) && _scope.Actor.Has(RentalScope.ReadContacts) ? await _scope.Contacts.FindAsync(c, ct) : null;
        var unit = Guid.TryParse(request?.Filters.GetValueOrDefault(ContractList.UnitFilter), out var u) && _scope.Actor.CompanyId is not null && _scope.Actor.Has(RentalModule.Read)
            ? await Db.RentalUnit.AsNoTracking().Where(x => x.AppId == u).Select(x => x.Number + " \u00b7 " + x.Name).FirstOrDefaultAsync(ct)
            : null;
        return RentalFilters.Named(
            ContractList.Spec(Db, null, [], default).Describe(language),
            language,
            (ContractList.ContactFilter, "rental.Filter.Contact", contact?.AppId, contact?.Name),
            (ContractList.UnitFilter, "rental.Filter.Unit", unit is null ? null : u, unit));
    }

    /// <summary>One page of the contracts.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<RentalContractDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(RentalModule.Read);
        var today = await _scope.TodayAsync(ct);
        IReadOnlyCollection<long> due = request.Filters.GetValueOrDefault(ContractList.StatusFilter) == ContractList.Due && _scope.Actor.Has(RentalModule.Bill) ? await DueAsync(today, ct) : [];
        var page = await ListRunner.RunAsync(Db.RentalContract.AsNoTracking(), request, ContractList.Spec(Db, request, due, today), c => c, ct);
        return new PageResult<RentalContractDto>(await ToDtosAsync(page.Items, full: false, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>The contracts with rent, or something kept of the deposit, that can be billed by <paramref name="today"/>.</summary>
    internal async Task<List<long>> DueAsync(DateOnly today, CancellationToken ct)
    {
        var contracts = await Db.RentalContract.AsNoTracking().Where(c => c.Status == RentalStatus.Out || c.Status == RentalStatus.Returned).ToListAsync(ct);
        var ids = contracts.Select(c => c.Id).ToList();
        var lines = (await Db.RentalLine.AsNoTracking().Where(l => ids.Contains(l.ContractId) && l.HandedOutOn != null).ToListAsync(ct)).ToLookup(l => l.ContractId);
        var billed = (await Db.RentalBilling.AsNoTracking().Where(b => ids.Contains(b.ContractId)).ToListAsync(ct)).ToLookup(b => b.ContractId);
        var kept = await Db.RentalDeposit.AsNoTracking().Where(d => ids.Contains(d.ContractId) && d.InvoiceTaxCase != null && d.InvoiceId == null).Select(d => d.ContractId).ToListAsync(ct);
        return
        [
            .. contracts.Where(c => kept.Contains(c.Id) || lines[c.Id].Any(l => RentalScope.Open(l, c.BillingCycle, billed[c.Id], RentalScope.DueUntil(c, today)).Any(s => s.Amount > 0m)))
                .Select(c => c.Id),
        ];
    }

    /// <summary>A contract with its lines, its deposit and what is billed; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RentalContractDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        return await Db.RentalContract.AsNoTracking().FirstOrDefaultAsync(c => c.AppId == id, ct) is { } contract ? (await ToDtosAsync([contract], full: true, ct))[0] : null;
    }

    /// <summary>What there is to do. How many contracts can be billed says 0 to who may not bill.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RentalSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        var today = await _scope.TodayAsync(ct);
        var moves = await MovesAsync(today, ct);
        return new RentalSummaryDto(
            moves.Where(m => m.IsReturn && m.Day == today).Select(m => m.Contract).Distinct().Count(),
            moves.Where(m => m.IsReturn && m.Day < today).Select(m => m.Contract).Distinct().Count(),
            moves.Where(m => !m.IsReturn).Select(m => m.Contract).Distinct().Count(),
            _scope.Actor.Has(RentalModule.Bill) ? (await DueAsync(today, ct)).Count : 0);
    }

    /// <summary>What comes back and goes out today or should have before, one entry for each contract and way: what is late first.</summary>
    internal async Task<List<RentalMove>> MovesAsync(DateOnly today, CancellationToken ct)
    {
        var lines = await Db.RentalLine.AsNoTracking()
            .Where(l => l.ReturnedOn == null && (l.Contract!.Status == RentalStatus.Reserved || l.Contract.Status == RentalStatus.Out)
                && ((l.HandedOutOn != null && l.ToDate <= today) || (l.HandedOutOn == null && l.FromDate <= today)))
            .Select(l => new { l.Contract!.AppId, l.Contract.Number, l.Contract.ContactName, IsReturn = l.HandedOutOn != null, Day = l.HandedOutOn != null ? l.ToDate : l.FromDate })
            .ToListAsync(ct);
        return
        [
            .. lines.GroupBy(l => new { l.AppId, l.Number, l.ContactName, l.IsReturn }).Select(g => new RentalMove(g.Key.AppId, g.Key.Number, g.Key.ContactName, g.Key.IsReturn, g.Min(l => l.Day)))
                .OrderByDescending(m => m.IsReturn).ThenBy(m => m.Day).ThenBy(m => m.Number, StringComparer.Ordinal),
        ];
    }

    /// <summary>How many contracts of <paramref name="contact"/> hold units.</summary>
    internal Task<int> CountAsync(Guid contact, CancellationToken ct) =>
        Db.RentalContract.CountAsync(c => c.ContactId == contact && (c.Status == RentalStatus.Reserved || c.Status == RentalStatus.Out), ct);

    private async Task<List<RentalContractDto>> ToDtosAsync(IReadOnlyList<RentalContract> contracts, bool full, CancellationToken ct)
    {
        var ids = contracts.Select(c => c.Id).ToList();
        var lines = (await Db.RentalLine.AsNoTracking().Include(l => l.Unit).Where(l => ids.Contains(l.ContractId)).OrderBy(l => l.Id).ToListAsync(ct)).ToLookup(l => l.ContractId);
        var billed = (await Db.RentalBilling.AsNoTracking().Where(b => ids.Contains(b.ContractId)).OrderBy(b => b.FromDate).ThenBy(b => b.Id).ToListAsync(ct)).ToLookup(b => b.ContractId);
        var deposits = (await Db.RentalDeposit.AsNoTracking().Where(d => ids.Contains(d.ContractId)).OrderBy(d => d.Date).ThenBy(d => d.Id).ToListAsync(ct)).ToLookup(d => d.ContractId);
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        var today = await _scope.TodayAsync(ct);
        var invoices = _scope.Actor.Has(RentalModule.ReadInvoices);

        // only while something can be done about it, and never for a whole list: every invoice is looked at
        var look = !full ? [] : contracts.Where(c => RentalRules.IsBillable(c.Status)).Select(c => c.Id).ToList();
        var missing = await _scope.MissingAsync(look.SelectMany(c => billed[c]), look.SelectMany(c => deposits[c]), ct);
        return
        [
            .. contracts.Select(c =>
            {
                var (own, invoiced) = (lines[c.Id].ToList(), billed[c.Id].ToList());
                return new RentalContractDto
                {
                    Id = c.AppId,
                    Revision = c.Revision,
                    Number = c.Number,
                    Status = c.Status,
                    NextStatuses = RentalRules.NextStatuses(c.Status),
                    ContactId = c.ContactId,
                    ContactName = c.ContactName,
                    Address = full ? new RentalAddressDto(c.Addition, c.Street, c.PostalCode, c.City, c.CountryCode) : null,
                    FromDate = c.FromDate,
                    ToDate = c.ToDate,
                    Cycle = c.BillingCycle,
                    IsLate = own.Any(l => l.IsOut && l.ToDate < today),
                    LineCount = own.Count,
                    Rent = own.Sum(l => l.Quantity * RentalRules.Price(l.Prices, l.Period)),
                    Unbilled = RentalScope.Unbilled(own, c.BillingCycle, invoiced),
                    BilledUntil = BilledUntil(c, own, invoiced),
                    Currency = currency,
                    AgreedDeposit = c.AgreedDeposit,
                    SuggestedDeposit = RentalScope.Suggested(own),
                    HeldDeposit = Held(deposits[c.Id]),
                    HasMissing = invoiced.Exists(b => missing.Contains(b.InvoiceLineId)) || deposits[c.Id].Any(d => d.InvoiceLineId is { } on && missing.Contains(on)),
                    CancelReason = full ? c.CancelReason : null,
                    Notes = full ? c.Notes : null,
                    Lines = full ? [.. own.Select(l => LineDto(l, invoiced, today))] : [],
                    Deposits = !full ? [] : [.. deposits[c.Id].Select(d => new DepositDto
                    {
                        Id = d.AppId,
                        Revision = d.Revision,
                        Kind = d.Kind,
                        Amount = d.Amount,
                        Date = d.Date,
                        Method = d.Method,
                        Reason = d.Reason,
                        InvoiceTaxCase = d.InvoiceTaxCase,
                        IsBilled = d.InvoiceId is not null,
                        IsMissing = d.InvoiceLineId is { } on && missing.Contains(on),
                        InvoiceId = invoices ? d.InvoiceId : null,
                    })],
                    Billings = !full || !invoices ? [] : [.. invoiced.Select(b => new RentalBillingDto
                    {
                        LineId = own.First(l => l.Id == b.LineId).AppId,
                        UnitName = own.First(l => l.Id == b.LineId).Unit!.Name,
                        FromDate = b.FromDate,
                        ToDate = b.ToDate,
                        Amount = b.Amount,
                        InvoiceId = b.InvoiceId,
                        InvoiceNumber = b.InvoiceNumber,
                        IsMissing = missing.Contains(b.InvoiceLineId),
                    })],
                    Created = c.CreateDate,
                    Updated = c.UpdateDate,
                };
            }),
        ];
    }

    private static RentalLineDto LineDto(RentalLine line, List<RentalBilling> billed, DateOnly today)
    {
        var piece = RentalRules.Price(line.Prices, line.Period);
        return new RentalLineDto
        {
            Id = line.AppId,
            Revision = line.Revision,
            UnitId = line.Unit!.AppId,
            UnitNumber = line.Unit.Number,
            UnitName = line.Unit.Name,
            Quantity = line.Quantity,
            FromDate = line.FromDate,
            ToDate = line.ToDate,
            DayPrice = line.DayPrice,
            WeekPrice = line.WeekPrice,
            MonthPrice = line.MonthPrice,
            Deposit = line.Deposit,
            PiecePrice = piece,
            Amount = line.Quantity * piece,
            HandedOutOn = line.HandedOutOn,
            ReturnedOn = line.ReturnedOn,
            ReturnState = line.ReturnState,
            AffectedQuantity = line.AffectedQuantity,
            ReturnNote = line.ReturnNote,
            IsLate = line.IsOut && line.ToDate < today,
            BilledUntil = billed.Where(b => b.LineId == line.Id).Max(b => (DateOnly?)b.ToDate),
        };
    }

    /// <summary>The day until which every line is billed without a gap; null while nothing is.</summary>
    private static DateOnly? BilledUntil(RentalContract contract, List<RentalLine> lines, List<RentalBilling> billed)
    {
        if (billed.Count == 0)
        {
            return null;
        }

        var first = lines.SelectMany(l => RentalScope.Open(l, contract.BillingCycle, billed, null)).Min(s => (DateOnly?)s.Period.From);
        return first is not { } open ? contract.ToDate : open > contract.FromDate ? open.AddDays(-1) : null;
    }

    private static decimal Held(IEnumerable<RentalDeposit> deposits) => RentalRules.Held(deposits.Select(d => (d.Kind, d.Amount)));

    // ------------------------------------------------------------------------------------------------------------- the contract itself

    /// <summary>
    /// Makes a contract with the next number, or changes the one with <paramref name="id"/>. While units are held, other days are taken only when they are free; once something is out the days
    /// change with the lines (<see cref="ChangeLineAsync"/>).
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>contact_required</c>, <c>contact_not_found</c>, <c>contact_locked</c>, <c>contact_fixed</c>, <c>too_long</c>, <c>price</c>, <c>period</c>,
    /// <c>period_too_long</c>, <c>days_by_line</c>, <c>contract_closed</c>, <c>lines_separate</c>, <c>not_free</c>, <c>unit_blocked</c>, <c>invalid</c>, <c>id_taken</c>, and for the lines of a new
    /// one what <see cref="AddLineAsync"/> refuses.
    /// </exception>
    public async Task<RentalContractDto> SaveAsync(RentalContractInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(RentalModule.Read, RentalModule.Write);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            RentalContract contract;
            List<RentalLine> lines = [];
            if (id is { } known)
            {
                contract = await RentalScope.HoldAsync(Db, known, ct);
                Db.ExpectRevision(contract, input.Revision);
                if (contract.Status is RentalStatus.Closed or RentalStatus.Cancelled)
                {
                    throw Closed();
                }

                if (input.Lines is { Count: > 0 })
                {
                    throw RentalScope.At(nameof(input.Lines), "lines_separate", "rental.Error.LinesSeparate");
                }

                lines = await RentalScope.LinesAsync(Db, contract, ct);
            }
            else
            {
                contract = new RentalContract { AppId = RentalScope.NewId(input.Id), BillingCycle = _scope.DefaultCycle };
                if (await Db.RentalContract.AnyAsync(c => c.AppId == contract.AppId, ct))
                {
                    throw RentalScope.Taken();
                }
            }

            await ApplyAsync(contract, lines, input, isNew: id is null, ct);
            if (id is null)
            {
                contract.Number = await _scope.Numbers.NextAsync(Db, RentalModule.ContractRange, await _scope.TodayAsync(ct), ct);
                Db.Add(contract);
                await Db.SaveChangesAsync(ct);

                // all units at once and in their order, whatever the order of the lines: two that need the same never wait for each other
                var named = (input.Lines ?? []).Select(l => l.UnitId).OfType<Guid>().Distinct().ToList();
                await RentalScope.HoldUnitsAsync(Db, await Db.RentalUnit.Where(u => named.Contains(u.AppId)).Select(u => u.Id).ToListAsync(ct), ct);

                // a line without days has those that were asked for, not what the lines before it made of the contract
                var (from, to) = (contract.FromDate, contract.ToDate);
                foreach (var line in input.Lines ?? [])
                {
                    await AddAsync(contract, lines, line with { FromDate = line.FromDate ?? from, ToDate = line.ToDate ?? to }, ct);
                }
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            saved = contract.AppId;
        }

        return await FindAsync(saved, ct) ?? throw RentalScope.NotFound();
    }

    private async Task ApplyAsync(RentalContract contract, List<RentalLine> lines, RentalContractInput input, bool isNew, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var notes = RentalScope.Clean(input.Notes, RentalContract.TextLength, nameof(input.Notes));
        var deposit = RentalScope.Price(input.AgreedDeposit, nameof(input.AgreedDeposit));
        if (input.Cycle is { } cycle && !Enum.IsDefined(cycle))
        {
            throw RentalScope.At(nameof(input.Cycle), "invalid", "rental.Error.Cycle");
        }

        if (contract.Status == RentalStatus.Draft)
        {
            await TakeContactAsync(contract, input.ContactId, isNew, ct);
        }
        else if (input.ContactId is { } other && other != contract.ContactId)
        {
            // one that is locked or gone gets no invoice any more: only then somebody else pays
            if (await _scope.Contacts.FindAsync(contract.ContactId, ct) is { Status: not ContactStatus.Locked })
            {
                throw RentalScope.At(nameof(input.ContactId), "contact_fixed", "rental.Error.ContactFixed");
            }

            await TakeContactAsync(contract, other, isNew: false, ct);
        }

        var from = input.FromDate ?? (isNew ? today : contract.FromDate);
        var to = input.ToDate ?? (isNew || (input.FromDate is not null && contract.ToDate < from) ? from : contract.ToDate);
        if (isNew || from != contract.FromDate || to != contract.ToDate)
        {
            CheckPeriod(new RentalPeriod(from, to), nameof(input.ToDate));
            if (contract.Status is RentalStatus.Out or RentalStatus.Returned)
            {
                throw RentalScope.At(nameof(input.ToDate), "days_by_line", "rental.Error.DaysByLine");
            }

            await MoveAsync(contract, lines, from, to, today, ct);
        }

        (contract.BillingCycle, contract.AgreedDeposit, contract.Notes) = (input.Cycle ?? contract.BillingCycle, deposit, notes);
    }

    /// <summary>
    /// Other days for a contract. When it only starts on another day and is as long as before, every line goes along by as many days. Otherwise those that start on its first day or end on
    /// its last one do, and one that would lie outside is named: it is changed first. While units are held, the days that are new have to be free.
    /// </summary>
    private async Task MoveAsync(RentalContract contract, List<RentalLine> lines, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var days = from.DayNumber - contract.FromDate.DayNumber;
        var shifted = days != 0 && to.DayNumber - contract.ToDate.DayNumber == days;
        var added = new List<(RentalLine Line, RentalPeriod Period)>();
        foreach (var line in lines)
        {
            var before = line.Period;
            var moved = shifted
                ? new RentalPeriod(before.From.AddDays(days), before.To.AddDays(days))
                : new RentalPeriod(before.From == contract.FromDate ? from : before.From, before.To == contract.ToDate ? to : before.To);
            if (moved.To < moved.From)
            {
                throw RentalScope.At(nameof(RentalContractInput.FromDate), "period", "rental.Error.LinePeriod", line.Unit!.Name);
            }

            if (moved.From < from || moved.To > to)
            {
                throw RentalScope.At(moved.From < from ? nameof(RentalContractInput.FromDate) : nameof(RentalContractInput.ToDate), "period", "rental.Error.LineOutside", line.Unit!.Name);
            }

            CheckPeriod(moved, nameof(RentalContractInput.ToDate));
            (line.FromDate, line.ToDate) = (moved.From, moved.To);
            added.AddRange(Added(before, moved).Select(p => (line, p)));
        }

        (contract.FromDate, contract.ToDate) = (from, to);
        Fit(contract, lines);
        if (contract.Status == RentalStatus.Reserved)
        {
            await _scope.DemandFreeAsync(Db, contract, lines, added, nameof(RentalContractInput.ToDate), blockedToo: false, today, ct);
        }
    }

    /// <summary>The days of <paramref name="after"/> that are not in <paramref name="before"/>: only they are taken from what is free, the others are held already.</summary>
    private static IEnumerable<RentalPeriod> Added(RentalPeriod before, RentalPeriod after)
    {
        if (!before.Touches(after))
        {
            yield return after;
            yield break;
        }

        if (after.From < before.From)
        {
            yield return after with { To = before.From.AddDays(-1) };
        }

        if (after.To > before.To)
        {
            yield return after with { From = before.To.AddDays(1) };
        }
    }

    /// <summary>A contract goes from the first day of its first line to the last day of its last one.</summary>
    private static void Fit(RentalContract contract, List<RentalLine> lines)
    {
        if (lines.Count > 0)
        {
            (contract.FromDate, contract.ToDate) = (lines.Min(l => l.FromDate), lines.Max(l => l.ToDate));
        }
    }

    private static void CheckPeriod(RentalPeriod period, string field)
    {
        switch (RentalRules.Check(1, period))
        {
            case RentalLineProblem.Period:
                throw RentalScope.At(field, "period", "rental.Error.Period");
            case RentalLineProblem.Length:
                throw RentalScope.At(field, "period_too_long", "rental.Error.TooManyDays", RentalRules.MaxDays);
        }
    }

    /// <summary>The customer with its name and address of now. One that is chosen has to be there, one nobody knows any more keeps what the contract has.</summary>
    private async Task TakeContactAsync(RentalContract contract, Guid? wanted, bool isNew, CancellationToken ct)
    {
        if (wanted is not { } id || id == Guid.Empty)
        {
            throw RentalScope.At(nameof(RentalContractInput.ContactId), "contact_required", "rental.Error.ContactRequired");
        }

        if (isNew || id != contract.ContactId)
        {
            _scope.Actor.Demand(RentalScope.ReadContacts);
            switch (await _scope.Contacts.FindAsync(id, ct))
            {
                case null:
                    throw RentalScope.At(nameof(RentalContractInput.ContactId), "contact_not_found", "rental.Error.ContactNotFound");
                case { Status: ContactStatus.Locked }:
                    throw RentalScope.At(nameof(RentalContractInput.ContactId), "contact_locked", "rental.Error.ContactLocked");
            }
        }

        contract.ContactId = id;
        if (await _scope.Contacts.SnapshotAsync(id, ct: ct) is { } known)
        {
            (contract.ContactName, contract.Addition) = (RentalScope.Cut(known.Name, 500), RentalScope.Cut(known.Billing.Addition ?? known.Addition, 500));
            (contract.Street, contract.PostalCode) = (RentalScope.Cut(known.Billing.Street, 500), RentalScope.Cut(known.Billing.PostalCode, 40));
            (contract.City, contract.CountryCode) = (RentalScope.Cut(known.Billing.City, 200), RentalScope.Cut(known.Billing.Country, 10));
        }
    }

    /// <summary>Deletes a contract that is still a draft.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>not_draft</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read, RentalModule.Write);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var contract = await RentalScope.HoldAsync(Db, id, ct);
        Db.ExpectRevision(contract, revision);
        if (contract.Status != RentalStatus.Draft)
        {
            throw new BizException("not_draft", "rental.Error.NotDraft");
        }

        foreach (var line in await RentalScope.LinesAsync(Db, contract, ct))
        {
            line.UpdateState = UpdateState.Deleted;
        }

        contract.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- its lines

    /// <summary>Puts a unit on a contract nothing was handed out of yet; a line with an id the contract has already is not made again. While units are held it has to be free.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>unit_required</c>, <c>unit_not_found</c>, <c>unit_blocked</c>, <c>quantity</c>, <c>period</c>, <c>period_too_long</c>, <c>not_free</c>,
    /// <c>lines_fixed</c>, <c>contract_closed</c>, <c>too_many</c>, <c>id_taken</c>.
    /// </exception>
    public Task<RentalContractDto> AddLineAsync(Guid contractId, RentalLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithAsync(contractId, async (contract, lines) =>
        {
            if (input.Id is { } chosen && lines.Any(l => l.AppId == chosen))
            {
                return false;
            }

            await AddAsync(contract, lines, input, ct);
            return true;
        }, ct);
    }

    private async Task AddAsync(RentalContract contract, List<RentalLine> lines, RentalLineInput input, CancellationToken ct)
    {
        if (contract.Status is not (RentalStatus.Draft or RentalStatus.Reserved))
        {
            throw contract.Status is RentalStatus.Out ? LinesFixed() : Closed();
        }

        if (lines.Count >= MaxLines)
        {
            throw new BizException("too_many", "rental.Error.TooManyLines", MaxLines);
        }

        var line = new RentalLine { AppId = RentalScope.NewId(input.Id), Contract = contract };
        if (await Db.RentalLine.AnyAsync(l => l.AppId == line.AppId, ct))
        {
            throw RentalScope.Taken();
        }

        await ApplyLineAsync(contract, lines, line, input, ct);
        Db.Add(line);
        lines.Add(line);
        Fit(contract, lines);
    }

    /// <summary>
    /// Changes a line. Once it is handed out only its last day does: the contract is made longer, when the unit is free, or shorter, but never shorter than what is billed.
    /// </summary>
    /// <exception cref="BizException">As <see cref="AddLineAsync"/>, and <c>conflict</c>, <c>billed_beyond</c>.</exception>
    public Task<RentalContractDto> ChangeLineAsync(Guid contractId, Guid lineId, RentalLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithAsync(contractId, async (contract, lines) =>
        {
            var line = lines.FirstOrDefault(l => l.AppId == lineId) ?? throw RentalScope.NotFound();
            Db.ExpectRevision(line, input.Revision);
            if (contract.Status is RentalStatus.Closed or RentalStatus.Cancelled or RentalStatus.Returned || line.ReturnedOn is not null)
            {
                throw Closed();
            }

            if (line.HandedOutOn is null)
            {
                await ApplyLineAsync(contract, lines, line, input, ct);
            }
            else
            {
                await ExtendAsync(contract, lines, line, input, ct);
            }

            Fit(contract, lines);
            return Db.ChangeTracker.HasChanges();
        }, ct);
    }

    private async Task ApplyLineAsync(RentalContract contract, List<RentalLine> lines, RentalLine line, RentalLineInput input, CancellationToken ct)
    {
        if (input.UnitId is not { } id || id == Guid.Empty)
        {
            throw RentalScope.At(nameof(input.UnitId), "unit_required", "rental.Error.UnitRequired");
        }

        var unit = await Db.RentalUnit.FirstOrDefaultAsync(u => u.AppId == id, ct) ?? throw UnitNotFound();
        var period = new RentalPeriod(input.FromDate ?? contract.FromDate, input.ToDate ?? contract.ToDate);
        CheckPeriod(period, nameof(input.ToDate));
        if (RentalRules.Check(input.Quantity, period) == RentalLineProblem.Quantity)
        {
            throw RentalScope.At(nameof(input.Quantity), "quantity", "rental.Error.Quantity");
        }

        // held also for a draft: the unit is not deleted while a line is made for it
        unit = (await RentalScope.HoldUnitsAsync(Db, [unit.Id], ct))[unit.Id];
        if (input.Quantity > unit.Quantity)
        {
            throw RentalScope.At(nameof(input.Quantity), "quantity", "rental.Error.MoreThanThere", unit.Quantity);
        }

        IReadOnlyList<RentalPeriod> added = line.Id == 0 || unit.Id != line.UnitId || input.Quantity > line.Quantity ? [period] : [.. Added(line.Period, period)];
        if (unit.Id != line.UnitId || line.Id == 0)
        {
            // the prices of now; they stay with the line, whatever the unit costs later
            (line.UnitId, line.Unit) = (unit.Id, unit);
            (line.DayPrice, line.WeekPrice, line.MonthPrice, line.Deposit) = (unit.DayPrice, unit.WeekPrice, unit.MonthPrice, unit.Deposit);
        }

        (line.Quantity, line.FromDate, line.ToDate) = (input.Quantity, period.From, period.To);
        if (RentalRules.Holds(contract.Status))
        {
            await _scope.DemandFreeAsync(Db, contract, lines, [.. added.Select(p => (line, p))], nameof(input.Quantity), blockedToo: true, await _scope.TodayAsync(ct), ct);
        }
    }

    private async Task ExtendAsync(RentalContract contract, List<RentalLine> lines, RentalLine line, RentalLineInput input, CancellationToken ct)
    {
        if ((input.UnitId is { } unit && unit != line.Unit!.AppId) || input.Quantity != line.Quantity || (input.FromDate is { } from && from != line.FromDate))
        {
            throw LinesFixed();
        }

        var before = line.Period;
        var period = before with { To = input.ToDate ?? line.ToDate };
        if (period == before)
        {
            return;
        }

        CheckPeriod(period, nameof(input.ToDate));
        await DemandBilledWithinAsync(line, period.To, nameof(input.ToDate), ct);
        line.ToDate = period.To;
        var today = await _scope.TodayAsync(ct);
        var added = new RentalPeriod(before.To < today ? today : before.To.AddDays(1), period.To);
        if (added.Days > 0)
        {
            await _scope.DemandFreeAsync(Db, contract, lines, [(line, added)], nameof(input.ToDate), blockedToo: false, today, ct);
        }
    }

    /// <summary>Refuses when more days of a line stand on an invoice than it will have: that invoice comes first.</summary>
    private async Task DemandBilledWithinAsync(RentalLine line, DateOnly to, string field, CancellationToken ct)
    {
        if (await Db.RentalBilling.Where(b => b.LineId == line.Id).MaxAsync(b => (DateOnly?)b.ToDate, ct) is { } billed && billed > to)
        {
            throw RentalScope.At(field, "billed_beyond", "rental.Error.BilledBeyond", line.Unit!.Name, _scope.Day(billed));
        }
    }

    /// <summary>Takes a line that was not handed out from a contract; the last one stays while the contract holds units.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>lines_fixed</c>, <c>last_line</c>, <c>contract_closed</c>.</exception>
    public Task<RentalContractDto> RemoveLineAsync(Guid contractId, Guid lineId, long? revision = null, CancellationToken ct = default) => WithAsync(contractId, (contract, lines) =>
    {
        var line = lines.FirstOrDefault(l => l.AppId == lineId) ?? throw RentalScope.NotFound();
        Db.ExpectRevision(line, revision);
        if (contract.Status is RentalStatus.Closed or RentalStatus.Cancelled)
        {
            throw Closed();
        }

        if (line.HandedOutOn is not null)
        {
            throw LinesFixed();
        }

        if (contract.Status != RentalStatus.Draft && lines.Count == 1)
        {
            throw new BizException("last_line", "rental.Error.LastLine");
        }

        line.UpdateState = UpdateState.Deleted;
        lines.Remove(line);
        Fit(contract, lines);
        if (contract.Status == RentalStatus.Out && lines.TrueForAll(l => l.ReturnedOn is not null))
        {
            // what was waited for does not come: everything that was out is back
            contract.Status = RentalStatus.Returned;
            Db.Publish(RentalEvents.Returned, 1, RentalScope.Event(contract, lines));
        }

        return Task.FromResult(true);
    }, ct);

    // ------------------------------------------------------------------------------------------------------------- held, out, back

    /// <summary>Holds the units of a draft for its days, all of them or none; one that is held already stays as it is.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>status_not_allowed</c>, <c>no_lines</c>, <c>contact_locked</c>, <c>unit_blocked</c>, <c>not_free</c>.
    /// </exception>
    public Task<RentalContractDto> ReserveAsync(Guid id, long? revision = null, CancellationToken ct = default) => WithAsync(id, async (contract, lines) =>
    {
        if (contract.Status == RentalStatus.Reserved)
        {
            return false;
        }

        Db.ExpectRevision(contract, revision);
        Follow(contract, RentalStatus.Reserved);
        if (lines.Count == 0)
        {
            throw RentalScope.At(nameof(RentalContractDto.Lines), "no_lines", "rental.Error.NoLines");
        }

        if (await _scope.Contacts.FindAsync(contract.ContactId, ct) is null or { Status: ContactStatus.Locked })
        {
            throw RentalScope.At(nameof(contract.ContactId), "contact_locked", "rental.Error.ContactLocked");
        }

        await _scope.DemandFreeAsync(Db, contract, lines, [.. lines.Select(l => (l, l.Period))], nameof(RentalContractDto.Lines), blockedToo: true, await _scope.TodayAsync(ct), ct);

        // from here on the contract keeps the customer as it is now
        await TakeContactAsync(contract, contract.ContactId, isNew: false, ct);
        contract.Status = RentalStatus.Reserved;
        Db.Publish(RentalEvents.Reserved, 1, RentalScope.Event(contract, lines));
        return true;
    }, ct);

    /// <summary>Hands out lines of a contract today; those that are out already stay as they are. The stock follows, when it is on and the unit has an article.</summary>
    /// <param name="id">The contract.</param>
    /// <param name="lineIds">The lines; null for all that were not handed out.</param>
    /// <param name="revision">The revision the caller saw; null does not check.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>not_reserved</c>, <c>no_lines</c>, <c>deposit_missing</c>, <c>period_over</c>, <c>unit_blocked</c>, <c>not_free</c>.
    /// </exception>
    public Task<RentalContractDto> HandOutAsync(Guid id, IReadOnlyCollection<Guid>? lineIds = null, long? revision = null, CancellationToken ct = default) => WithAsync(id, async (contract, lines) =>
    {
        if (lineIds is not null && lineIds.Any(l => lines.All(x => x.AppId != l)))
        {
            throw RentalScope.NotFound();
        }

        var wanted = lines.Where(l => l.HandedOutOn is null && (lineIds is null || lineIds.Contains(l.AppId))).ToList();
        if (wanted.Count == 0 && lines.Count > 0 && lineIds is not { Count: 0 })
        {
            // sent twice: what should go out is out
            return false;
        }

        Db.ExpectRevision(contract, revision);
        if (contract.Status is not (RentalStatus.Reserved or RentalStatus.Out))
        {
            throw new BizException("not_reserved", "rental.Error.NotReserved");
        }

        if (wanted.Count == 0)
        {
            throw RentalScope.At(nameof(RentalContractDto.Lines), "no_lines", "rental.Error.ChooseLines");
        }

        await DemandDepositAsync(contract, lines, ct);
        var today = await _scope.TodayAsync(ct);
        if (wanted.Find(l => l.ToDate < today) is { } over)
        {
            throw RentalScope.At(nameof(RentalContractDto.Lines), "period_over", "rental.Error.PeriodOver", over.Unit!.Name);
        }

        // all units first and in their order: what follows asks for some of them again
        await RentalScope.HoldUnitsAsync(Db, wanted.Select(l => l.UnitId), ct);

        // one that leaves earlier than agreed takes days nobody gave it yet; on its own days it needs a piece that is there
        var early = wanted.Where(l => l.FromDate > today).Select(l => (l, new RentalPeriod(today, l.FromDate.AddDays(-1)))).ToList();
        await _scope.DemandFreeAsync(Db, contract, lines, early, nameof(RentalContractDto.Lines), blockedToo: true, today, wanted, reservedToo: true, ct);
        await _scope.DemandFreeAsync(Db, contract, lines, [.. wanted.Select(l => (l, l.Period with { From = Later(today, l.FromDate) }))], nameof(RentalContractDto.Lines), blockedToo: true, today, wanted, reservedToo: false, ct);
        foreach (var line in wanted)
        {
            line.HandedOutOn = today;
            line.StockItemId = _scope.Stock.Available ? line.Unit!.ItemId : null;
        }

        contract.Status = RentalStatus.Out;
        Db.Publish(RentalEvents.HandedOut, 1, RentalScope.Event(contract, lines));
        return true;
    }, ct);

    private async Task DemandDepositAsync(RentalContract contract, List<RentalLine> lines, CancellationToken ct)
    {
        if (!_scope.DepositRequired)
        {
            return;
        }

        var held = Held(await DepositsAsync(contract, ct));
        if ((contract.AgreedDeposit ?? RentalScope.Suggested(lines)) is not { } needed)
        {
            // nobody said how much: then at least something has to be there
            if (held <= 0m)
            {
                throw RentalScope.At(nameof(RentalContractDto.Deposits), "deposit_missing", "rental.Error.DepositMissing");
            }
        }
        else if (held < needed)
        {
            throw RentalScope.At(nameof(RentalContractDto.Deposits), "deposit_missing", "rental.Error.DepositMissing.Of", await _scope.MoneyAsync(needed, ct), await _scope.MoneyAsync(held, ct));
        }
    }

    /// <summary>
    /// Takes lines back. Who says until when the rent is charged decides about an early or a late return; without it the agreed days are, and every day more. Damaged pieces can be blocked
    /// with it, missing ones always are. The stock gets back what came back.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>not_out</c>, <c>no_lines</c>, <c>already_returned</c>, <c>day</c>, <c>charge_until</c>, <c>billed_beyond</c>,
    /// <c>quantity</c>, <c>too_long</c>, <c>invalid</c>.
    /// </exception>
    public Task<RentalContractDto> ReturnAsync(Guid id, ReturnInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithAsync(id, async (contract, lines) =>
        {
            var said = input.Lines ?? [.. lines.Where(l => l.IsOut).Select(l => new ReturnLineInput(l.AppId))];
            var back = said.Select(s => (Said: s, Line: lines.FirstOrDefault(l => l.AppId == s.LineId) ?? throw RentalScope.NotFound())).ToList();
            if (back.Count > 0 && back.TrueForAll(b => b.Line.ReturnedOn is not null))
            {
                // sent twice: it is back as it was said. Said otherwise it would be lost, so that is refused
                return back.TrueForAll(b => Same(b.Line, b.Said)) ? false : throw new BizException("already_returned", "rental.Error.AlreadyReturned");
            }

            Db.ExpectRevision(contract, input.Revision);
            if (contract.Status != RentalStatus.Out)
            {
                throw new BizException("not_out", "rental.Error.NotOut");
            }

            if (back.Count == 0)
            {
                throw RentalScope.At(nameof(input.Lines), "no_lines", "rental.Error.ChooseLines");
            }

            if (back.Select(b => b.Line).Distinct().Count() != back.Count || back.Exists(b => !b.Line.IsOut))
            {
                throw new BizException("already_returned", "rental.Error.AlreadyReturned");
            }

            var today = await _scope.TodayAsync(ct);
            var day = input.Date ?? today;
            if (day > today || back.Exists(b => b.Line.HandedOutOn > day))
            {
                throw RentalScope.At(nameof(input.Date), "day", "rental.Error.ReturnDay");
            }

            var units = await RentalScope.HoldUnitsAsync(Db, back.Select(b => b.Line.UnitId), ct);
            var longest = back.Max(b => Later(b.Line.ToDate, day));
            var until = input.ChargeUntil ?? longest;
            if (until > longest || until < back.Min(b => b.Line.FromDate))
            {
                throw RentalScope.At(nameof(input.ChargeUntil), "charge_until", "rental.Error.ChargeUntil", _scope.Day(back.Min(b => b.Line.FromDate)), _scope.Day(longest));
            }

            foreach (var (s, line) in back)
            {
                // nobody pays for more than was agreed or used, and at least for the first day
                var end = Later(line.FromDate, Earlier(until, Later(line.ToDate, day)));
                await DemandBilledWithinAsync(line, end, nameof(input.ChargeUntil), ct);
                TakeBack(line, s, units[line.UnitId], day, end);
            }

            Fit(contract, lines);
            if (lines.TrueForAll(l => l.ReturnedOn is not null))
            {
                contract.Status = RentalStatus.Returned;
            }

            Db.Publish(RentalEvents.Returned, 1, RentalScope.Event(contract, lines));
            return true;
        }, ct);
    }

    private static void TakeBack(RentalLine line, ReturnLineInput said, RentalUnit unit, DateOnly day, DateOnly end)
    {
        if (!Enum.IsDefined(said.State))
        {
            throw RentalScope.At(nameof(said.State), "invalid", "rental.Error.ReturnState");
        }

        var affected = said.State == RentalReturnState.Ok ? 0 : said.AffectedQuantity ?? line.Quantity;
        if (said.State != RentalReturnState.Ok && (affected < 1 || affected > line.Quantity))
        {
            throw RentalScope.At(nameof(said.AffectedQuantity), "quantity", "rental.Error.Affected", line.Quantity);
        }

        (line.ReturnedOn, line.ToDate, line.ReturnState, line.AffectedQuantity) = (day, end, said.State, affected);
        line.ReturnNote = RentalScope.Clean(said.Note, RentalLine.NoteLength, nameof(said.Note));
        if (affected == 0 || (said.State == RentalReturnState.Damaged && !said.Block))
        {
            return;
        }

        if (unit.Quantity == 1)
        {
            unit.IsAvailable = false;
        }
        else
        {
            unit.OutOfService = Math.Min(unit.Quantity, unit.OutOfService + affected);
        }
    }

    private static bool Same(RentalLine line, ReturnLineInput said) =>
        line.ReturnState == said.State && (said.State == RentalReturnState.Ok || line.AffectedQuantity == (said.AffectedQuantity ?? line.Quantity))
        && string.Equals(line.ReturnNote?.ReplaceLineEndings("\n"), string.IsNullOrWhiteSpace(said.Note) ? null : said.Note.Trim().ReplaceLineEndings("\n"), StringComparison.Ordinal);

    private static DateOnly Later(DateOnly one, DateOnly other) => one > other ? one : other;

    private static DateOnly Earlier(DateOnly one, DateOnly other) => one < other ? one : other;

    /// <summary>Gives up a contract nothing was handed out of; its units are free again. One that was given up already stays as it is.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>status_not_allowed</c>, <c>deposit_open</c>, <c>too_long</c>.</exception>
    public Task<RentalContractDto> CancelAsync(Guid id, string? reason = null, long? revision = null, CancellationToken ct = default) => WithAsync(id, async (contract, _) =>
    {
        if (contract.Status == RentalStatus.Cancelled)
        {
            return false;
        }

        Db.ExpectRevision(contract, revision);
        Follow(contract, RentalStatus.Cancelled);

        // nothing was handed out, so nothing is kept: it goes back
        DemandNothingHeld(await DepositsAsync(contract, ct), "rental.Error.DepositOpen.Refund");
        contract.CancelReason = RentalScope.Clean(reason, RentalContract.ReasonLength, "Reason");
        contract.Status = RentalStatus.Cancelled;
        return true;
    }, ct);

    /// <summary>
    /// Closes a contract whose units are back. It is refused while a deposit is held, and while rent stands on no invoice, or was taken out of the one it was billed with, unless
    /// <paramref name="waiveRent"/> says that it is given up.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>status_not_allowed</c>, <c>deposit_open</c>, <c>unbilled</c>.</exception>
    public Task<RentalContractDto> CloseAsync(Guid id, long? revision = null, bool waiveRent = false, CancellationToken ct = default) => WithAsync(id, async (contract, lines) =>
    {
        if (contract.Status == RentalStatus.Closed)
        {
            return false;
        }

        Db.ExpectRevision(contract, revision);
        Follow(contract, RentalStatus.Closed);
        var deposits = await DepositsAsync(contract, ct);
        DemandNothingHeld(deposits, "rental.Error.DepositOpen");
        if (!waiveRent)
        {
            var billed = await Db.RentalBilling.AsNoTracking().Where(b => b.ContractId == contract.Id).ToListAsync(ct);
            if (RentalScope.Unbilled(lines, contract.BillingCycle, billed) > 0m || deposits.Exists(d => d is { InvoiceTaxCase: not null, InvoiceId: null })
                || (await _scope.MissingAsync(billed, deposits, ct)).Count > 0)
            {
                throw new BizException("unbilled", "rental.Error.Unbilled");
            }
        }

        contract.Status = RentalStatus.Closed;
        return true;
    }, ct);

    private static void Follow(RentalContract contract, RentalStatus status)
    {
        if (!RentalRules.CanFollow(contract.Status, status))
        {
            throw new BizException("status_not_allowed", "rental.Error.StatusNotAllowed");
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the deposit

    /// <summary>The tax cases somebody can choose for what is kept of a deposit. None is suggested.</summary>
    public async Task<IReadOnlyList<string>> RetainedTaxCasesAsync(CancellationToken ct = default)
    {
        _scope.Demand(RentalModule.Read);
        return [.. (await _scope.Services.GetRequiredService<ITaxProfiles>().ForCompanyAsync(ct)).Offered(TaxDirection.Output).Select(c => c.Key)];
    }

    /// <summary>
    /// Books money of the deposit; an entry with an id the contract has already is not booked again. Nobody gives back or keeps more than is held, and what is kept has a reason.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>deposit_not_now</c>, <c>price</c>, <c>deposit_balance</c>, <c>reason_required</c>, <c>day</c>, <c>too_long</c>,
    /// <c>tax_case</c>, <c>invalid</c>, <c>too_many</c>, <c>id_taken</c>.
    /// </exception>
    public Task<RentalContractDto> AddDepositAsync(Guid contractId, DepositInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithAsync(contractId, async (contract, _) =>
        {
            var deposits = await DepositsAsync(contract, ct);
            if (input.Id is { } chosen && deposits.Exists(d => d.AppId == chosen))
            {
                return false;
            }

            Db.ExpectRevision(contract, input.Revision);
            var entry = new RentalDeposit { AppId = RentalScope.NewId(input.Id), Contract = contract };
            if (await Db.RentalDeposit.AnyAsync(d => d.AppId == entry.AppId, ct))
            {
                throw RentalScope.Taken();
            }

            if (!Enum.IsDefined(input.Kind))
            {
                throw RentalScope.At(nameof(input.Kind), "invalid", "rental.Error.DepositKind");
            }

            // money comes and goes while units are held or out, or everything is back; it is kept only for something that was handed out
            if (!(RentalRules.IsBillable(contract.Status) || (contract.Status == RentalStatus.Reserved && input.Kind != RentalDepositKind.Retained)))
            {
                throw RentalScope.At(nameof(input.Kind), "deposit_not_now", "rental.Error.DepositNotNow");
            }

            if (deposits.Count >= MaxDeposits)
            {
                throw new BizException("too_many", "rental.Error.TooManyDeposits", MaxDeposits);
            }

            if (input.Amount <= 0m || !RentalRules.IsPrice(input.Amount))
            {
                throw RentalScope.At(nameof(input.Amount), "price", "rental.Error.DepositAmount");
            }

            if (input.Kind != RentalDepositKind.Received && input.Amount > Held(deposits))
            {
                throw RentalScope.At(nameof(input.Amount), "deposit_balance", "rental.Error.DepositBalance");
            }

            var today = await _scope.TodayAsync(ct);
            if ((input.Date ?? today) is var day && (day > today || day < RentalRules.FirstDay))
            {
                throw RentalScope.At(nameof(input.Date), "day", "rental.Error.DepositDay");
            }

            entry.Reason = RentalScope.Clean(input.Reason, RentalDeposit.ReasonLength, nameof(input.Reason));
            if (input.Kind == RentalDepositKind.Retained && entry.Reason is null)
            {
                throw RentalScope.At(nameof(input.Reason), "reason_required", "rental.Error.ReasonRequired");
            }

            (entry.Kind, entry.Amount, entry.Date) = (input.Kind, input.Amount, day);
            entry.Method = RentalScope.Clean(input.Method, RentalDeposit.MethodLength, nameof(input.Method));
            entry.InvoiceTaxCase = input.Kind == RentalDepositKind.Retained ? await TaxCaseAsync(input.InvoiceTaxCase, ct) : null;
            Db.Add(entry);
            return true;
        }, ct);
    }

    /// <summary>Says whether, and with which tax case, something kept of the deposit goes into the next invoice.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>contract_closed</c>, <c>deposit_billed</c>, <c>tax_case</c>, <c>invalid</c>.</exception>
    public Task<RentalContractDto> SetRetainedInvoiceAsync(Guid contractId, Guid depositId, string? taxCase, long? revision = null, CancellationToken ct = default) => WithAsync(contractId, async (contract, _) =>
    {
        var entry = await EntryAsync(contract, depositId, revision, ct);
        if (entry.Kind != RentalDepositKind.Retained)
        {
            throw RentalScope.At(nameof(DepositInput.Kind), "invalid", "rental.Error.DepositKind");
        }

        entry.InvoiceTaxCase = await TaxCaseAsync(taxCase, ct);
        return Db.ChangeTracker.HasChanges();
    }, ct);

    /// <summary>Takes an entry of the deposit back that was a mistake.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>contract_closed</c>, <c>deposit_billed</c>, <c>deposit_balance</c>.</exception>
    public Task<RentalContractDto> RemoveDepositAsync(Guid contractId, Guid depositId, long? revision = null, CancellationToken ct = default) => WithAsync(contractId, async (contract, _) =>
    {
        var entry = await EntryAsync(contract, depositId, revision, ct);
        if (Held((await DepositsAsync(contract, ct)).Where(d => d != entry)) < 0m)
        {
            throw new BizException("deposit_balance", "rental.Error.DepositBalance");
        }

        entry.UpdateState = UpdateState.Deleted;
        return true;
    }, ct);

    private async Task<RentalDeposit> EntryAsync(RentalContract contract, Guid id, long? revision, CancellationToken ct)
    {
        var entry = (await DepositsAsync(contract, ct)).Find(d => d.AppId == id) ?? throw RentalScope.NotFound();
        Db.ExpectRevision(entry, revision);
        if (contract.Status is RentalStatus.Closed or RentalStatus.Cancelled)
        {
            throw Closed();
        }

        return entry.InvoiceId is null ? entry : throw new BizException("deposit_billed", "rental.Error.DepositBilled");
    }

    private async Task<List<RentalDeposit>> DepositsAsync(RentalContract contract, CancellationToken ct)
    {
        var deposits = await Db.RentalDeposit.Where(d => d.ContractId == contract.Id).OrderBy(d => d.Id).ToListAsync(ct);
        deposits.ForEach(d => d.Contract = contract);
        return deposits;
    }

    private async Task<string?> TaxCaseAsync(string? key, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(key) ? null
        : (await RetainedTaxCasesAsync(ct)).Contains(key, StringComparer.Ordinal) ? key : throw RentalScope.At(nameof(DepositInput.InvoiceTaxCase), "tax_case", "rental.Error.TaxCase");

    private static void DemandNothingHeld(List<RentalDeposit> deposits, string textKey)
    {
        if (Held(deposits) != 0m)
        {
            throw new BizException("deposit_open", textKey);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- one change

    /// <summary>
    /// Changes a held contract with its lines; <paramref name="change"/> says whether something changed. Then the revision of the contract rises, so whoever decides on an older page hears it,
    /// and the stock follows.
    /// </summary>
    private async Task<RentalContractDto> WithAsync(Guid id, Func<RentalContract, List<RentalLine>, Task<bool>> change, CancellationToken ct)
    {
        _scope.Demand(RentalModule.Read, RentalModule.Write);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var contract = await RentalScope.HoldAsync(Db, id, ct);
            if (await change(contract, await RentalScope.LinesAsync(Db, contract, ct)))
            {
                await _scope.SaveAsync(Db, contract, ct);
            }

            await transaction.CommitAsync(ct);
        }

        await _stock.TrySyncAsync(id, ct);
        return await FindAsync(id, ct) ?? throw RentalScope.NotFound();
    }

    private static BizException Closed() => new("contract_closed", "rental.Error.ContractClosed");

    private static BizException LinesFixed() => new("lines_fixed", "rental.Error.LinesFixed");

    private static BizException UnitNotFound() => RentalScope.At(nameof(RentalLineInput.UnitId), "unit_not_found", "rental.Error.UnitNotFound");
}

/// <summary>Something that comes back or goes out by a day.</summary>
internal sealed record RentalMove(Guid Contract, string Number, string? ContactName, bool IsReturn, DateOnly Day);
