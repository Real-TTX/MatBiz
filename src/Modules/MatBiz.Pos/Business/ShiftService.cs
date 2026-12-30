using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>The shifts of the tills: opening with cash, cash without a sale, the report and the closing with what was counted.</summary>
public sealed class ShiftService
{
    private readonly PosScope _scope;
    private readonly PosStock _stock;

    internal ShiftService(PosScope scope, PosStock stock) => (_scope, _stock) = (scope, stock);

    private Data.PosDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>The definition of the list in the language of the caller, with the tills one can choose.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default)
    {
        _scope.Actor.Demand(PosRights.Read);
        return ShiftList.Definition(_scope.Actor.Language, await PosLists.RegistersAsync(Db, ct));
    }

    /// <summary>A page of the shifts, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<PosShiftDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(PosRights.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<PosShiftDto>([], 0, 0, 1, ShiftList.PageSize);
        }

        var page = await ListRunner.RunAsync(Db.Shift.AsNoTracking(), request, ShiftList.Spec(request.Filters.GetValueOrDefault(PosLists.RegisterFilter)), s => s.Id, ct);
        var rows = (await LoadAsync(Db.Shift.Where(s => page.Items.Contains(s.Id)), ct)).ToDictionary(s => s.Key, s => s.Value);
        return new PageResult<PosShiftDto>([.. page.Items.Where(rows.ContainsKey).Select(id => rows[id])], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>A shift; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PosShiftDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        DemandSight();
        return (await LoadAsync(Db.Shift.Where(s => s.AppId == id), ct)).Values.FirstOrDefault();
    }

    /// <summary>The open shift of a till; null while it is closed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PosShiftDto?> CurrentAsync(Guid registerId, CancellationToken ct = default)
    {
        DemandSight();
        return (await LoadAsync(Db.Shift.Where(s => s.Register.AppId == registerId && s.State == TillShiftState.Open), ct)).Values.FirstOrDefault();
    }

    /// <summary>What a shift took in: as it is now while it is open, as it was written down once it is closed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<PosShiftReportDto> ReportAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(PosRights.Read);
        var shift = await Db.Shift.AsNoTracking().Include(s => s.Register).FirstOrDefaultAsync(s => s.AppId == id, ct) ?? throw NotFound();
        return shift.ClosingData is { } written ? InMyWords(PosScope.Read<PosShiftReportDto>(written)) : await WorkOutAsync(shift, ct);
    }

    /// <summary>
    /// The report as a CSV file (sums per way to pay and per rate), for the bookkeeping. Every row names the till, the closing and its times (as the clocks of the company show them), so
    /// that the files of several tills and days can be put together; the name of the file has the till and the day the shift began.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<(string FileName, byte[] Content)> CsvAsync(Guid id, CancellationToken ct = default)
    {
        var report = await ReportAsync(id, ct);
        var code = await Db.Shift.Where(s => s.AppId == id).Select(s => s.Register.Code).FirstAsync(ct);
        var zone = (await _scope.CompanyAsync(ct)).TimeZone;
        DateTime Local(DateTime utc) => HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone);
        string? Time(DateTime? utc) => utc is { } at ? Local(at).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
        var number = report.Shift.ClosingNumber?.ToString(CultureInfo.InvariantCulture);
        string?[] shift = [report.Shift.RegisterName, code, number, Time(report.Shift.OpenedAt), Time(report.Shift.ClosedAt)];
        var culture = HomeClock.CultureOf(_scope.Actor.Language);
        string T(string key) => Text.In(_scope.Actor.Language, key);
        string Money(decimal amount) => amount.ToString("0.00", culture);
        var rows = new List<IReadOnlyList<string?>>();
        void Row(string group, string label, decimal? net, decimal? tax, decimal amount) =>
            rows.Add([.. shift, group, label, net is { } n ? Money(n) : null, tax is { } t ? Money(t) : null, Money(amount), report.Shift.Currency]);
        foreach (var tax in report.Taxes)
        {
            Row(T("pos.Report.Taxes"), $"{tax.Label} {tax.Percent.ToString("0.##", culture)} %", tax.Net, tax.Tax, tax.Gross);
        }

        if (report.Rounding != 0m)
        {
            Row(T("pos.Report.Taxes"), T("pos.Report.Rounding"), null, null, report.Rounding);
        }

        foreach (var payment in report.Payments)
        {
            Row(T("pos.Report.Payments"), payment.Label, null, null, payment.Amount);
        }

        foreach (var move in report.Moves)
        {
            Row(T("pos.Move." + move.Kind), move.Reason, null, null, move.Kind == CashMoveKind.Deposit ? move.Amount : -move.Amount);
        }

        Row(T("pos.Report.Cash"), T("pos.Report.Opening"), null, null, report.Shift.OpeningCash);
        Row(T("pos.Report.Cash"), T("pos.Report.Expected"), null, null, report.Shift.ExpectedCash);
        if (report.Shift.CountedCash is { } counted)
        {
            Row(T("pos.Report.Cash"), T("pos.Report.Counted"), null, null, counted);
            Row(T("pos.Report.Cash"), T("pos.Report.Difference"), null, null, report.Shift.Difference ?? 0m);
        }

        var till = string.Concat(code.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var day = Local(report.Shift.OpenedAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var name = string.Join('-', new[] { T("pos.Report.FileName"), till, day, number }.Where(p => p is not null)) + ".csv";
        string[] columns = [T("pos.Column.Register"), T("pos.Field.Code"), T("pos.Column.Closing"), T("pos.Column.Opened"), T("pos.Column.Closed")];
        return (name, Csv.Write([.. columns, T("pos.Report.Column.Group"), T("pos.Report.Column.Label"), T("pos.Report.Net"), T("pos.Report.Tax"), T("pos.Report.Column.Amount"), T("pos.Report.Column.Currency")], rows));
    }

    // ------------------------------------------------------------------------------------------------------------- opening, cash, closing

    /// <summary>Opens a till with the cash that lies in it. The same call again (the same id) answers with the shift it opened.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>register_inactive</c>, <c>shift_open</c>, <c>invalid_amount</c>, <c>id_taken</c>.</exception>
    public async Task<PosShiftDto> OpenAsync(Guid registerId, PosOpenInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Sell);
        var cash = PosScope.Cash(input.OpeningCash, nameof(input.OpeningCash));
        var id = input.Id ?? Guid.CreateVersion7();
        var currency = (await _scope.CompanyAsync(ct)).Currency;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var register = await Db.Register.FirstOrDefaultAsync(r => r.AppId == registerId, ct);
            if (register is null || !await Db.LockAsync(register, ct))
            {
                throw RegisterService.NotFound();
            }

            if (await Db.Shift.AsNoTracking().Where(s => s.RegisterId == register.Id && (s.State == TillShiftState.Open || s.AppId == id)).Select(s => (Guid?)s.AppId).FirstOrDefaultAsync(ct) is { } there)
            {
                return there == id ? await FindSavedAsync(id, ct) : throw PosScope.Error("shift_open", "pos.Error.ShiftOpen");
            }

            if (!register.IsActive)
            {
                throw PosScope.Error("register_inactive", "pos.Error.RegisterInactive");
            }

            Db.Add(new Shift { AppId = id, RegisterId = register.Id, State = TillShiftState.Open, Currency = currency, OpenedDate = _scope.Now, OpenedById = _scope.Actor.PersonId, OpeningCash = cash });
            try
            {
                await Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (PosScope.Taken(ex) is not null)
            {
                Db.ChangeTracker.Clear();
                throw PosScope.At("id_taken", "pos.Error.IdTaken", nameof(input.Id));
            }
        }

        await _stock.CatchUpAsync(ct: ct);
        return await FindSavedAsync(id, ct);
    }

    /// <summary>Puts cash into the drawer or takes some out. The same call again (the same id) moves nothing more.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>shift_closed</c>, <c>invalid_amount</c>, <c>required</c>, <c>too_long</c>, <c>not_enough_cash</c>, <c>id_taken</c>.</exception>
    public async Task<PosShiftDto> MoveCashAsync(Guid shiftId, PosCashInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Close);
        var amount = PosScope.Cash(input.Amount, nameof(input.Amount), zero: false);
        var reason = PosScope.Clean(input.Reason, CashMovement.ReasonLength, nameof(input.Reason)) ?? throw PosScope.At("required", "pos.Error.ReasonRequired", nameof(input.Reason));
        if (!Enum.IsDefined(input.Kind))
        {
            throw PosScope.At("invalid", "pos.Error.MoveKind", nameof(input.Kind));
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var shift = await HoldAsync(Db, shiftId, ct);
        var id = input.Id ?? Guid.CreateVersion7();
        if (await Db.CashMovement.AnyAsync(m => m.AppId == id && m.ShiftId == shift.Id, ct))
        {
            return await FindSavedAsync(shiftId, ct);
        }

        if (shift.State != TillShiftState.Open)
        {
            throw Closed();
        }

        if (input.Kind == CashMoveKind.Withdrawal && await ExpectedAsync(Db, shift, ct) is var there && amount > there)
        {
            throw PosScope.At("not_enough_cash", "pos.Error.NotEnoughCash", nameof(input.Amount), PosScope.Money(there, shift.Currency, _scope.Actor.Language));
        }

        Db.Add(new CashMovement { AppId = id, ShiftId = shift.Id, ShiftAppId = shift.AppId, Kind = input.Kind, Amount = amount, Reason = reason, MovedDate = _scope.Now });
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PosScope.Taken(ex) is not null)
        {
            Db.ChangeTracker.Clear();
            throw PosScope.At("id_taken", "pos.Error.IdTaken", nameof(input.Id));
        }

        await transaction.CommitAsync(ct);
        return await FindSavedAsync(shiftId, ct);
    }

    /// <summary>
    /// Closes a shift with the cash somebody counted: the report is written down, the closing gets the next number of the till, and nothing is sold in the shift any more. Closing it again with
    /// the same amount answers with the same report.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>invalid_amount</c>, <c>shift_closed</c>, <c>shift_moved</c>.</exception>
    public async Task<PosShiftReportDto> CloseAsync(Guid shiftId, PosCloseInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PosRights.Close, PosRights.Read);
        var counted = PosScope.Cash(input.CountedCash, nameof(input.CountedCash));
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var shift = await HoldAsync(Db, shiftId, ct);
            if (shift.State != TillShiftState.Open)
            {
                return shift.CountedCash == counted ? InMyWords(PosScope.Read<PosShiftReportDto>(shift.ClosingData!)) : throw Closed();
            }

            var register = await Db.Register.FirstAsync(r => r.Id == shift.RegisterId, ct);
            await Db.LockAsync(register, ct);
            var report = await WorkOutAsync(shift, ct);
            if (input.Entries is { } seen && seen != report.Shift.Entries)
            {
                throw PosScope.Error("shift_moved", "pos.Error.ShiftMoved");
            }

            register.LastClosing++;
            register.LastCounted = counted;
            shift.State = TillShiftState.Closed;
            (shift.ClosedDate, shift.ClosedById) = (_scope.Now, _scope.Actor.PersonId);
            (shift.ExpectedCash, shift.CountedCash) = (report.Shift.ExpectedCash, counted);
            shift.Difference = PosMath.Difference(counted, report.Shift.ExpectedCash);
            shift.ClosingNumber = register.LastClosing;
            report = report with
            {
                Shift = report.Shift with
                {
                    State = shift.State,
                    ClosedAt = shift.ClosedDate,
                    ClosedBy = (await _scope.PeopleAsync([shift.ClosedById], ct)).Values.FirstOrDefault(),
                    ClosingNumber = shift.ClosingNumber,
                    CountedCash = counted,
                    Difference = shift.Difference,
                },
            };
            shift.ClosingData = PosScope.Write(report);
            Db.Publish(PosEvents.ShiftClosed, 1, new PosShiftEvent
            {
                Id = shift.AppId,
                RegisterId = register.AppId,
                RegisterName = register.Name,
                ClosingNumber = register.LastClosing,
                Total = report.Total,
                ExpectedCash = report.Shift.ExpectedCash,
                CountedCash = counted,
                Difference = shift.Difference.Value,
                Currency = shift.Currency,
                ClosedAt = shift.ClosedDate.Value,
            });
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        await _stock.CatchUpAsync(ct: ct);
        return await ReportAsync(shiftId, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- inside the module

    /// <summary>The row of a shift, held until the transaction ends: sales, moves of cash and the closing of one shift come one after the other.</summary>
    internal static async Task<Shift> HoldAsync(Data.PosDbContext db, Guid id, CancellationToken ct)
    {
        var shift = await db.Shift.FirstOrDefaultAsync(s => s.AppId == id, ct);
        return shift is not null && await db.LockAsync(shift, ct) ? shift : throw NotFound();
    }

    /// <summary>What has to lie in the drawer of a shift now.</summary>
    internal static async Task<decimal> ExpectedAsync(Data.PosDbContext db, Shift shift, CancellationToken ct)
    {
        var sales = await db.SalePayment.Where(p => p.Sale.ShiftId == shift.Id && p.Kind == TenderKind.Cash).SumAsync(p => p.Amount, ct);
        var moves = await db.CashMovement.Where(m => m.ShiftId == shift.Id).GroupBy(m => m.Kind).Select(g => new { g.Key, Sum = g.Sum(m => m.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);
        return PosMath.ExpectedCash(shift.OpeningCash, sales, moves.GetValueOrDefault(CashMoveKind.Deposit), moves.GetValueOrDefault(CashMoveKind.Withdrawal));
    }

    internal static BizException NotFound() => new("not_found", "pos.Error.ShiftNotFound");

    internal static BizException Closed() => new("shift_closed", "pos.Error.ShiftClosed");

    /// <summary>The words of a report that was written down, in the language of the reader; its figures stay.</summary>
    private PosShiftReportDto InMyWords(PosShiftReportDto report) => report with
    {
        Payments = [.. report.Payments.Select(p => p with { Label = PosText.Tender(p.Kind, _scope.Actor.Language) })],
    };

    /// <summary>What was paid per method; the sales come with their payments.</summary>
    internal static IReadOnlyList<PosTenderSumDto> PaymentsOf(IEnumerable<Sale> sales, string language) =>
        [.. sales.SelectMany(s => s.Payments).GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => new PosTenderSumDto(g.Key, PosText.Tender(g.Key, language), g.Count(), g.Sum(p => p.Amount)))];

    /// <summary>What was sold per tax case and rate, as the receipts say it.</summary>
    internal static IReadOnlyList<PosTaxDto> TaxesOf(IEnumerable<Sale> sales) =>
    [
        .. sales.SelectMany(s => PosScope.Read<List<PosTaxDto>>(s.Taxes)).GroupBy(t => (t.TaxCase, t.Percent)).OrderByDescending(g => g.Key.Percent).ThenBy(g => g.Key.TaxCase, StringComparer.Ordinal)
            .Select(g => new PosTaxDto(g.Key.TaxCase, g.First().Label, g.Key.Percent, g.Sum(t => t.Net), g.Sum(t => t.Tax), g.Sum(t => t.Gross))),
    ];

    private async Task<PosShiftReportDto> WorkOutAsync(Shift shift, CancellationToken ct)
    {
        var sales = await Db.Sale.AsNoTracking().Include(s => s.Payments).Where(s => s.ShiftId == shift.Id).OrderBy(s => s.Id).ToListAsync(ct);
        var moves = await Db.CashMovement.AsNoTracking().Where(m => m.ShiftId == shift.Id).OrderBy(m => m.Id).ToListAsync(ct);
        var people = await _scope.PeopleAsync(moves.Select(m => m.CreateUserId), ct);
        var payments = sales.SelectMany(s => s.Payments).ToList();
        decimal Moved(CashMoveKind kind) => moves.Where(m => m.Kind == kind).Sum(m => m.Amount);
        return new PosShiftReportDto
        {
            Shift = (await LoadAsync(Db.Shift.Where(s => s.Id == shift.Id), ct)).Values.First(),
            Sales = sales.Count(s => s.Kind == TillSaleKind.Sale),
            Cancellations = sales.Count(s => s.Kind == TillSaleKind.Cancellation),
            FirstNumber = sales.FirstOrDefault()?.Number,
            LastNumber = sales.LastOrDefault()?.Number,
            Net = sales.Sum(s => s.Net),
            Tax = sales.Sum(s => s.Tax),
            Rounding = sales.Sum(s => s.Rounding),
            Total = sales.Sum(s => s.Total),
            Payments = PaymentsOf(sales, _scope.Actor.Language),
            Taxes = TaxesOf(sales),
            CashSales = payments.Where(p => p.Kind == TenderKind.Cash).Sum(p => p.Amount),
            Deposits = Moved(CashMoveKind.Deposit),
            Withdrawals = Moved(CashMoveKind.Withdrawal),
            Moves = [.. moves.Select(m => new PosCashDto(m.AppId, m.Kind, m.Amount, m.Reason, m.MovedDate, m.CreateUserId is { } by ? people.GetValueOrDefault(by) : null))],
            IsTraining = sales.Exists(s => s.IsTraining),
        };
    }

    /// <summary>Who sells sees the shift they sell in; the reports need the right to read.</summary>
    private void DemandSight()
    {
        if (!_scope.May(PosRights.Sell) && !_scope.May(PosRights.Close))
        {
            _scope.Demand(PosRights.Read);
        }
    }

    private async Task<PosShiftDto> FindSavedAsync(Guid id, CancellationToken ct) => (await LoadAsync(Db.Shift.Where(s => s.AppId == id), ct)).Values.FirstOrDefault() ?? throw NotFound();

    private async Task<Dictionary<long, PosShiftDto>> LoadAsync(IQueryable<Shift> shifts, CancellationToken ct)
    {
        var rows = await shifts.AsNoTracking().Include(s => s.Register).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var sales = await Db.Sale.AsNoTracking().Where(s => ids.Contains(s.ShiftId)).GroupBy(s => s.ShiftId)
            .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(s => s.Total) }).ToDictionaryAsync(g => g.Key, ct);
        var cash = await Db.SalePayment.AsNoTracking().Where(p => ids.Contains(p.Sale.ShiftId) && p.Kind == TenderKind.Cash).GroupBy(p => p.Sale.ShiftId)
            .Select(g => new { g.Key, Sum = g.Sum(p => p.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);
        var moves = await Db.CashMovement.AsNoTracking().Where(m => ids.Contains(m.ShiftId)).GroupBy(m => new { m.ShiftId, m.Kind })
            .Select(g => new { g.Key.ShiftId, g.Key.Kind, Count = g.Count(), Sum = g.Sum(m => m.Amount) }).ToListAsync(ct);
        var people = await _scope.PeopleAsync(rows.SelectMany(r => new[] { r.OpenedById, r.ClosedById }), ct);
        string? Name(long? id) => id is { } person ? people.GetValueOrDefault(person) : null;
        return rows.ToDictionary(r => r.Id, r =>
        {
            var mine = moves.Where(m => m.ShiftId == r.Id).ToList();
            return new PosShiftDto
            {
                Id = r.AppId,
                Revision = r.Revision,
                RegisterId = r.Register.AppId,
                RegisterName = r.Register.Name,
                State = r.State,
                Currency = r.Currency,
                OpenedAt = r.OpenedDate,
                OpenedBy = Name(r.OpenedById),
                OpeningCash = r.OpeningCash,
                ClosedAt = r.ClosedDate,
                ClosedBy = Name(r.ClosedById),
                ClosingNumber = r.ClosingNumber,
                Total = sales.GetValueOrDefault(r.Id)?.Total ?? 0m,
                ExpectedCash = r.ExpectedCash ?? PosMath.ExpectedCash(
                    r.OpeningCash,
                    cash.GetValueOrDefault(r.Id),
                    mine.Where(m => m.Kind == CashMoveKind.Deposit).Sum(m => m.Sum),
                    mine.Where(m => m.Kind == CashMoveKind.Withdrawal).Sum(m => m.Sum)),
                CountedCash = r.CountedCash,
                Difference = r.Difference,
                Entries = (sales.GetValueOrDefault(r.Id)?.Count ?? 0) + mine.Sum(m => m.Count),
            };
        });
    }
}
