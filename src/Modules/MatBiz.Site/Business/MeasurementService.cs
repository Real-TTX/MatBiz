using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Site;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Site.Data;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>
/// The sheets of measurements of the sites (E-07), for pages and API alike. Whoever writes on a sheet holds its site first, so nobody measures while somebody else finishes the sheet or
/// bills it. Only a finished sheet counts, and it never changes: what was wrong is corrected with another one.
/// </summary>
public sealed class MeasurementService
{
    /// <summary>The most lines of a sheet.</summary>
    public const int MaxLines = 500;

    private readonly SiteScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal MeasurementService(SiteScope scope) => _scope = scope;

    private SiteDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts; <paramref name="request"/> may name a site.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(ListRequest? request = null, CancellationToken ct = default)
    {
        var site = Guid.TryParse(request?.Filters.GetValueOrDefault(MeasurementList.SiteFilter), out var id) && _scope.Actor.CompanyId is not null && _scope.Actor.Has(SiteModule.Read)
            ? await Db.BuildingSite.AsNoTracking().Where(s => s.AppId == id).Select(s => s.Number + " \u00b7 " + s.Name).FirstOrDefaultAsync(ct)
            : null;
        return MeasurementList.Named(MeasurementList.Spec(null).Describe(_scope.Actor.Language), _scope.Actor.Language, site is null ? null : id, site);
    }

    /// <summary>One page of the sheets, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<MeasurementDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(SiteModule.Read);
        var page = await ListRunner.RunAsync(Db.Measurement.AsNoTracking().Include(m => m.Site), request, MeasurementList.Spec(request), m => m, ct);
        return new PageResult<MeasurementDto>(await ToDtosAsync(page.Items, full: false, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>A sheet with its lines; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<MeasurementDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read);
        return await Db.Measurement.AsNoTracking().Include(m => m.Site).FirstOrDefaultAsync(m => m.AppId == id, ct) is { } sheet ? (await ToDtosAsync([sheet], full: true, ct))[0] : null;
    }

    private async Task<List<MeasurementDto>> ToDtosAsync(IReadOnlyList<Measurement> sheets, bool full, CancellationToken ct)
    {
        var ids = sheets.Select(s => s.Id).ToList();
        var counts = full ? [] : await Db.MeasurementLine.AsNoTracking().Where(l => ids.Contains(l.MeasurementId)).GroupBy(l => l.MeasurementId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var lines = full ? await Db.MeasurementLine.AsNoTracking().Where(l => ids.Contains(l.MeasurementId)).OrderBy(l => l.Id).ToListAsync(ct) : [];
        var names = await _scope.NamesAsync(sheets.Select(s => s.PersonId).OfType<long>(), ct);
        return
        [
            .. sheets.Select(s => new MeasurementDto
            {
                Id = s.AppId,
                Revision = s.Revision,
                SiteId = s.Site!.AppId,
                SiteNumber = s.Site.Number,
                SiteName = s.Site.Name,
                Title = s.Title,
                MeasureDate = s.MeasureDate,
                PersonId = s.PersonId,
                PersonName = s.PersonId is { } person ? names.GetValueOrDefault(person) ?? s.PersonName : s.PersonName,
                Status = s.Status,
                IsBilled = _scope.SeesInvoices ? s.InvoiceId is not null : null,
                Notes = full ? s.Notes : null,
                LineCount = full ? lines.Count : counts.GetValueOrDefault(s.Id),
                Lines = [.. lines.Select(l => ToDto(l, _scope.SeesOrders))],
            }),
        ];
    }

    internal static MeasurementLineDto ToDto(MeasurementLine line, bool price) => new()
    {
        Id = line.AppId,
        Revision = line.Revision,
        OrderLineId = line.OrderLineId,
        Description = line.Description,
        Location = line.Location,
        Formula = line.Formula,
        Quantity = line.Quantity,
        Unit = line.Unit,
        UnitPrice = price ? line.UnitPrice : null,
    };

    // ------------------------------------------------------------------------------------------------------------- the head

    /// <summary>Makes a sheet, or changes the head of the draft with <paramref name="id"/>.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>day</c>, <c>not_member</c>, <c>sheet_final</c>, <c>site_closed</c>,
    /// <c>site_settled</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<MeasurementDto> SaveAsync(MeasurementInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(SiteModule.Read, SiteModule.Measure);
        Db.ChangeTracker.Clear();
        Guid saved;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            Measurement sheet;
            if (id is { } known)
            {
                sheet = await DraftAsync(known, ct);
                Db.ExpectRevision(sheet, input.Revision);
            }
            else
            {
                sheet = new Measurement { AppId = SiteScope.NewId(input.Id) };
                if (await Db.Measurement.AnyAsync(m => m.AppId == sheet.AppId, ct))
                {
                    throw SiteScope.Taken();
                }

                sheet.Site = await SiteScope.HoldAsync(Db, input.SiteId, ct);
                await _scope.RequireOpenAsync(Db, sheet.Site, ct);
            }

            var today = await _scope.TodayAsync(ct);
            var day = input.MeasureDate ?? (id is null ? today : sheet.MeasureDate);
            if (!SiteRules.IsWorkDay(day, today))
            {
                throw SiteScope.At(nameof(input.MeasureDate), "day", "site.Error.Day");
            }

            sheet.Title = SiteScope.Clean(input.Title, Measurement.TitleLength, nameof(input.Title)) ?? throw SiteScope.At(nameof(input.Title), "required", "site.Error.TitleRequired");
            sheet.Notes = SiteScope.Clean(input.Notes, Measurement.TextLength, nameof(input.Notes));
            sheet.MeasureDate = day;
            await PersonAsync(sheet, input.PersonId, ct);
            if (id is null)
            {
                Db.Add(sheet);
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            saved = sheet.AppId;
        }

        return await FindAsync(saved, ct) ?? throw SiteScope.NotFound();
    }

    private async Task PersonAsync(Measurement sheet, long? wanted, CancellationToken ct)
    {
        var person = wanted ?? (sheet.Id == 0 ? _scope.Actor.PersonId : sheet.PersonId);
        if (person is null || (person == sheet.PersonId && sheet.PersonName is not null))
        {
            return;
        }

        if ((await _scope.People.FindAsync([person.Value], ct)).FirstOrDefault() is { } found)
        {
            (sheet.PersonId, sheet.PersonName) = (found.PersonId, SiteScope.Cut(found.Name, Measurement.PersonLength));
        }
        else if (wanted is not null)
        {
            throw SiteScope.At(nameof(MeasurementInput.PersonId), "not_member", "site.Error.NotMember");
        }
    }

    /// <summary>Deletes a sheet that is not finished.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>sheet_final</c>, <c>site_closed</c>, <c>site_settled</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Measure);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var sheet = await DraftAsync(id, ct);
        Db.ExpectRevision(sheet, revision);
        foreach (var line in await Db.MeasurementLine.Where(l => l.MeasurementId == sheet.Id).ToListAsync(ct))
        {
            line.Measurement = sheet;
            line.UpdateState = UpdateState.Deleted;
        }

        sheet.UpdateState = UpdateState.Deleted;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Finishes a sheet: from now on it counts, and it never changes again. One that is finished stays as it is.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>no_lines</c>, <c>line_gone</c>, <c>line_has_percent</c>, <c>below_zero</c>, <c>site_closed</c>, <c>site_settled</c>.
    /// </exception>
    public async Task<MeasurementDto> FinalizeAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Measure);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var sheet = await SiteScope.HoldSheetAsync(Db, id, ct);
            if (sheet.Status != MeasurementStatus.Final)
            {
                Db.ExpectRevision(sheet, revision);
                await _scope.RequireOpenAsync(Db, sheet.Site!, ct);
                var lines = await Db.MeasurementLine.AsNoTracking().Where(l => l.MeasurementId == sheet.Id).OrderBy(l => l.Id).ToListAsync(ct);
                if (lines.Count == 0)
                {
                    throw new BizException("no_lines", "site.Error.NoLines");
                }

                await CheckAsync(sheet, lines, ct);
                sheet.Status = MeasurementStatus.Final;
                Db.Publish(SiteEvents.MeasurementFinalized, 1, new MeasurementEvent
                {
                    Id = sheet.AppId,
                    SiteId = sheet.Site!.AppId,
                    SiteNumber = sheet.Site.Number,
                    Name = sheet.Title,
                    MeasureDate = sheet.MeasureDate,
                    Lines = [.. lines.Select(l => new MeasurementEventLine(l.AppId, l.OrderLineId, l.Description, l.Quantity, l.Unit))],
                });
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw SiteScope.NotFound();
    }

    /// <summary>What a sheet measures is still ordered, has no state in percent, and comes to nothing below zero together with the sheets before.</summary>
    private async Task CheckAsync(Measurement sheet, List<MeasurementLine> lines, CancellationToken ct)
    {
        var ordered = (await _scope.OrdersAsync(Db, [sheet.SiteId], ct)).Where(o => o.Counts).SelectMany(o => o.Lines).ToDictionary(l => l.Id);
        var done = await SiteScope.DoneAsync(Db, [sheet.SiteId], ct);
        foreach (var line in lines.Where(l => l.OrderLineId is not null).GroupBy(l => l.OrderLineId!.Value))
        {
            var name = line.First().Description;
            if (!ordered.TryGetValue(line.Key, out var order))
            {
                throw new BizException("line_gone", "site.Error.LineGone", name);
            }

            var before = done.GetValueOrDefault(line.Key);
            if (before?.Percent is not null)
            {
                throw new BizException("line_has_percent", "site.Error.LineHasPercent", name);
            }

            if (((before?.Measured ?? 0m) + line.Sum(l => l.Quantity)) * (order.Quantity < 0m ? -1m : 1m) < 0m)
            {
                throw new BizException("below_zero", "site.Error.BelowZero", name);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the lines

    /// <summary>Writes a new line on a draft.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>formula</c>, <c>line_gone</c>, <c>line_has_percent</c>, <c>no_orders</c>, <c>price</c>, <c>too_many</c>,
    /// <c>sheet_final</c>, <c>site_closed</c>, <c>site_settled</c>, <c>id_taken</c>.
    /// </exception>
    public Task<MeasurementDto> AddLineAsync(Guid sheetId, MeasurementLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithSheetAsync(sheetId, async sheet =>
        {
            var line = new MeasurementLine { AppId = SiteScope.NewId(input.Id), Measurement = sheet };
            if (await Db.MeasurementLine.AnyAsync(l => l.AppId == line.AppId, ct))
            {
                throw SiteScope.Taken();
            }

            if (await Db.MeasurementLine.CountAsync(l => l.MeasurementId == sheet.Id, ct) >= MaxLines)
            {
                throw new BizException("too_many", "site.Error.TooManyLines", MaxLines);
            }

            await ApplyAsync(sheet, line, input, ct);
            Db.Add(line);
        }, ct);
    }

    /// <summary>Changes a line of a draft.</summary>
    /// <exception cref="BizException">As <see cref="AddLineAsync"/>, and <c>conflict</c>.</exception>
    public Task<MeasurementDto> ChangeLineAsync(Guid sheetId, Guid lineId, MeasurementLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return WithSheetAsync(sheetId, async sheet =>
        {
            var line = await LineAsync(sheet, lineId, ct);
            Db.ExpectRevision(line, input.Revision);
            await ApplyAsync(sheet, line, input, ct);
        }, ct);
    }

    /// <summary>Takes a line off a draft.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>sheet_final</c>, <c>site_closed</c>, <c>site_settled</c>.</exception>
    public Task<MeasurementDto> RemoveLineAsync(Guid sheetId, Guid lineId, long? revision = null, CancellationToken ct = default) => WithSheetAsync(sheetId, async sheet =>
    {
        var line = await LineAsync(sheet, lineId, ct);
        Db.ExpectRevision(line, revision);
        line.UpdateState = UpdateState.Deleted;
    }, ct);

    /// <summary>
    /// Sets the price of extra work. It works on a finished sheet too, because the price is no measurement and who measures need not know it; once the final invoice is there, it stays.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>price</c>, <c>site_closed</c>, <c>site_settled</c>.
    /// </exception>
    public async Task<MeasurementDto> SetPriceAsync(Guid sheetId, Guid lineId, decimal? price, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Write, SiteModule.ReadOrders);
        CheckPrice(price);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var sheet = await SiteScope.HoldSheetAsync(Db, sheetId, ct);
            await _scope.RequireOpenAsync(Db, sheet.Site!, ct);
            var line = await LineAsync(sheet, lineId, ct);
            if (line.OrderLineId is not null)
            {
                // the order says it
                throw SiteScope.NotFound();
            }

            if (line.UnitPrice != price)
            {
                Db.ExpectRevision(line, revision);
                line.UnitPrice = price;
                Db.ShowAnew(sheet);
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await FindAsync(sheetId, ct) ?? throw SiteScope.NotFound();
    }

    private static void CheckPrice(decimal? price)
    {
        if (price is < 0m or > 9_999_999m || (price is { } asked && decimal.Round(asked, 4) != asked))
        {
            throw SiteScope.At(nameof(MeasurementLineInput.UnitPrice), "price", "site.Error.Price");
        }
    }

    private async Task<MeasurementLine> LineAsync(Measurement sheet, Guid id, CancellationToken ct)
    {
        var line = await Db.MeasurementLine.FirstOrDefaultAsync(l => l.MeasurementId == sheet.Id && l.AppId == id, ct) ?? throw SiteScope.NotFound();
        line.Measurement = sheet;
        return line;
    }

    /// <summary>Changes the lines of a held draft.</summary>
    private async Task<MeasurementDto> WithSheetAsync(Guid id, Func<Measurement, Task> change, CancellationToken ct)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Measure);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var sheet = await DraftAsync(id, ct);
            await change(sheet);
            if (Db.ChangeTracker.HasChanges())
            {
                // whoever finishes or deletes the sheet has seen its lines; writing one asks for no revision of the sheet, so two people beside each other meet no conflict
                Db.Entry(sheet).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw SiteScope.NotFound();
    }

    /// <summary>A sheet that can still be written on, held with its site.</summary>
    private async Task<Measurement> DraftAsync(Guid id, CancellationToken ct)
    {
        var sheet = await SiteScope.HoldSheetAsync(Db, id, ct);
        if (sheet.Status == MeasurementStatus.Final)
        {
            throw new BizException("sheet_final", "site.Error.SheetFinal");
        }

        await _scope.RequireOpenAsync(Db, sheet.Site!, ct);
        return sheet;
    }

    private async Task ApplyAsync(Measurement sheet, MeasurementLine line, MeasurementLineInput input, CancellationToken ct)
    {
        var location = SiteScope.Clean(input.Location, MeasurementLine.LocationLength, nameof(input.Location));
        var quantity = QuantityOf(line, input.Formula);

        if (quantity == 0m)
        {
            throw SiteScope.At(nameof(input.Formula), "formula", "site.Error.Formula.Zero");
        }

        if (input.OrderLineId is { } wanted)
        {
            var order = await OrderLineAsync(sheet.SiteId, wanted, ct);
            if (await Db.LineProgress.AnyAsync(p => p.SiteId == sheet.SiteId && p.OrderLineId == wanted, ct))
            {
                throw SiteScope.At(nameof(input.OrderLineId), "line_has_percent", "site.Error.LineHasPercent", order.Name);
            }

            line.OrderLineId = wanted;
            line.Description = SiteScope.Cut(order.Name, MeasurementLine.DescriptionLength);
            line.Unit = order.Unit is { } unit ? SiteScope.Cut(unit, MeasurementLine.UnitLength) : null;
            line.UnitPrice = null;
        }
        else
        {
            // its price is net or gross as the orders are, so there has to be one
            if (!await Db.SiteOrder.AnyAsync(o => o.SiteId == sheet.SiteId, ct))
            {
                throw SiteScope.At(nameof(input.OrderLineId), "no_orders", "site.Error.NoOrders");
            }

            // who may not see the price does not lose it
            var price = _scope.SeesOrders ? input.UnitPrice : line.OrderLineId is null ? line.UnitPrice : null;
            CheckPrice(price);

            line.Description = SiteScope.Clean(input.Description, MeasurementLine.DescriptionLength, nameof(input.Description))
                ?? throw SiteScope.At(nameof(input.Description), "required", "site.Error.DescriptionRequired");
            line.Unit = SiteScope.Clean(input.Unit, MeasurementLine.UnitLength, nameof(input.Unit));
            line.OrderLineId = null;
            line.UnitPrice = price;
        }

        line.Location = location;
        line.Formula = input.Formula!.Trim();
        line.Quantity = quantity;
    }

    /// <summary>What the formula comes to for the one who writes it. One that stays as it is keeps its quantity: a colleague with another decimal sign may have written it.</summary>
    private decimal QuantityOf(MeasurementLine line, string? formula)
    {
        if (line.Formula.Length > 0 && line.Formula == formula?.Trim())
        {
            return line.Quantity;
        }

        var result = MeasureExpression.Evaluate(formula, commaGroups: BizLanguages.Normalize(_scope.Actor.Language) == "en");
        return result.Value ?? throw SiteScope.At(nameof(MeasurementLineInput.Formula), "formula", "site.Error.Formula." + result.Problem);
    }

    private async Task<DocumentLineDto> OrderLineAsync(long site, Guid line, CancellationToken ct) =>
        (await _scope.OrdersAsync(Db, [site], ct)).Where(o => o.Counts).SelectMany(o => o.Lines).FirstOrDefault(l => l.Id == line)
            ?? throw SiteScope.At(nameof(MeasurementLineInput.OrderLineId), "line_gone", "site.Error.LineNotFound");

    // ------------------------------------------------------------------------------------------------------------- the state in percent

    /// <summary>Says how far a line of an order is that nobody measures; null takes it back.</summary>
    /// <param name="siteId">The site.</param>
    /// <param name="orderLineId">The line.</param>
    /// <param name="percent">0 to 100 with two places; null for none.</param>
    /// <param name="day">The day it was that far; null for today.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>line_gone</c>, <c>line_measured</c>, <c>percent</c>, <c>day</c>, <c>site_closed</c>, <c>site_settled</c>.
    /// </exception>
    public async Task SetLineProgressAsync(Guid siteId, Guid orderLineId, decimal? percent, DateOnly? day = null, CancellationToken ct = default)
    {
        _scope.Demand(SiteModule.Read, SiteModule.Measure);
        if (percent is { } asked && !SiteRules.IsProgress(asked))
        {
            throw SiteScope.At(nameof(LineProgressInput.Percent), "percent", "site.Error.Percent");
        }

        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var site = await SiteScope.HoldAsync(Db, siteId, ct);
        await _scope.RequireOpenAsync(Db, site, ct);
        var line = await OrderLineAsync(site.Id, orderLineId, ct);
        var today = await _scope.TodayAsync(ct);
        if (!SiteRules.IsWorkDay(day ?? today, today))
        {
            throw SiteScope.At(nameof(LineProgressInput.Day), "day", "site.Error.Day");
        }

        if (percent is not null && await Db.MeasurementLine.AnyAsync(l => l.Measurement!.SiteId == site.Id && l.OrderLineId == orderLineId, ct))
        {
            throw SiteScope.At(nameof(LineProgressInput.Percent), "line_measured", "site.Error.LineMeasured", line.Name);
        }

        var state = await Db.LineProgress.FirstOrDefaultAsync(p => p.SiteId == site.Id && p.OrderLineId == orderLineId, ct);
        if (state is not null)
        {
            state.Site = site;
        }

        if (percent is null)
        {
            if (state is not null)
            {
                state.UpdateState = UpdateState.Deleted;
            }
        }
        else if (state is null)
        {
            Db.Add(new LineProgress { AppId = Guid.CreateVersion7(), Site = site, OrderLineId = orderLineId, Percent = percent.Value, Day = day ?? today });
        }
        else if (state.Percent != percent || (day is not null && day != state.Day && state.InvoiceId is null))
        {
            // the days an invoice covers stay with it: only more work has a new day
            (state.Percent, state.Day, state.InvoiceId) = (percent.Value, day ?? today, null);
        }

        if (Db.ChangeTracker.HasChanges())
        {
            Db.ShowAnew(site);
            await Db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
    }
}
