using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain;
using MatBiz.Domain.Production;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Production.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Production.Business;

/// <summary>
/// The orders of the production (E-08): <c>Planned</c>, <c>Started</c>, <c>Completed</c>, or <c>Cancelled</c> with a reason. An order copies the components of the bill when
/// it is made. What is done is reported once or in parts (an output); each output is booked by <see cref="ProductionStock"/> exactly once, components and article together,
/// and can be taken back with a reason. Every change holds the row of the order, so two people never report the same pieces.
/// </summary>
public sealed class ProductionOrderService
{
    private readonly ProductionScope _scope;
    private readonly ProductionStock _stock;
    private readonly ILogger<ProductionOrderService> _logger;

    internal ProductionOrderService(ProductionScope scope, ProductionStock stock, ILogger<ProductionOrderService> logger) => (_scope, _stock, _logger) = (scope, stock, logger);

    private ProductionDbContext Db => _scope.Db;

    /// <summary>Whether the actor may make and change orders.</summary>
    public bool CanWrite => _scope.Actor.Has(ProductionModule.Write);

    /// <summary>Whether the actor sees what goods cost.</summary>
    public bool SeesCosts => _scope.Items.SeesPurchasePrices;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers; <paramref name="item"/> is the article the filter names, if any.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? item = null)
    {
        _scope.Actor.Demand(ProductionModule.Read);
        var definition = ProductionLists.Spec(DateOnly.MinValue, null).Describe(_scope.Actor.Language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Select(f => f.Name != ProductionLists.ItemFilter ? f : f with
                {
                    Options = item is { } i ? [new FilterOptionDto(i.Id.ToString("D"), i.Name)] : [], AnyValue = true,
                }),
            ],
        };
    }

    /// <summary>A page of the orders, the newest first; without their components.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<ProductionOrderDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProductionModule.Read);
        var today = await _scope.TodayAsync(ct);
        var page = await ListRunner.RunAsync(
            Db.ProductionOrder.AsNoTracking(), request, ProductionLists.Spec(today, request.Filters.GetValueOrDefault(ProductionLists.ItemFilter)), o => o, ct);
        return new PageResult<ProductionOrderDto>([.. page.Items.Select(o => Row(o, today))], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>Every order the request selects, for the export (K-21).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async IAsyncEnumerable<ProductionOrderDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProductionModule.Read);
        var today = await _scope.TodayAsync(ct);
        await foreach (var order in ListRunner.AllAsync(
                           Db.ProductionOrder.AsNoTracking(), request, ProductionLists.Spec(today, request.Filters.GetValueOrDefault(ProductionLists.ItemFilter)), o => o).WithCancellation(ct))
        {
            yield return Row(order, today);
        }
    }

    /// <summary>Whether an article was ever ordered to be made.</summary>
    internal Task<bool> AnyAsync(Guid item, CancellationToken ct) => Db.ProductionOrder.AsNoTracking().AnyAsync(o => o.ItemId == item, ct);

    /// <summary>How many orders are open; of one article when named.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ProductionSummaryDto> SummaryAsync(Guid? item = null, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Read);
        var today = await _scope.TodayAsync(ct);
        var open = await Db.ProductionOrder.AsNoTracking()
            .Where(o => (item == null || o.ItemId == item) && (o.Status == ProductionStatus.Planned || o.Status == ProductionStatus.Started))
            .GroupBy(o => o.Status).Select(g => new { g.Key, Count = g.Count(), Late = g.Count(o => o.DueDate != null && o.DueDate < today) }).ToListAsync(ct);
        return new ProductionSummaryDto(
            open.Where(o => o.Key == ProductionStatus.Planned).Sum(o => o.Count), open.Where(o => o.Key == ProductionStatus.Started).Sum(o => o.Count), open.Sum(o => o.Late));
    }

    /// <summary>An order with its components, what is in stock of them, and its outputs; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ProductionOrderDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Read);
        return (await ManyAsync([id], ct)).FirstOrDefault();
    }

    internal async Task<IReadOnlyList<ProductionOrderDto>> ManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var orders = await Db.ProductionOrder.AsNoTracking().AsSplitQuery()
            .Include(o => o.Components).Include(o => o.Outputs).ThenInclude(o => o.Consumed)
            .Where(o => ids.Contains(o.AppId)).ToListAsync(ct);
        var dtos = new List<ProductionOrderDto>();
        foreach (var order in orders)
        {
            dtos.Add(await DtoAsync(order, ct));
        }

        return dtos;
    }

    private static ProductionOrderDto Row(ProductionOrder o, DateOnly today) => new()
    {
        Id = o.AppId,
        Revision = o.Revision,
        Number = o.Number,
        ItemId = o.ItemId,
        ItemNumber = o.ItemNumber,
        ItemName = o.ItemName,
        Unit = o.Unit,
        Quantity = o.Quantity,
        CompletedQuantity = o.CompletedQuantity,
        Status = o.Status,
        PlannedStart = o.PlannedStart,
        DueDate = o.DueDate,
        CompletedDate = o.CompletedDate,
        IsOverdue = o.IsOpen && o.DueDate < today,
        Notes = o.Notes,
        CancelReason = o.CancelReason,
        Created = o.CreateDate,
        Updated = o.UpdateDate,
    };

    private async Task<ProductionOrderDto> DtoAsync(ProductionOrder order, CancellationToken ct)
    {
        var components = order.Components.OrderBy(c => c.Position).ThenBy(c => c.Id).ToList();
        var ids = components.Select(c => c.ComponentId).ToList();
        var levels = await _scope.LevelsAsync(ids, ct);
        var made = await _scope.WithBomAsync(ids, ct);
        var held = order.IsOpen ? await _scope.Stock.HeldByAsync(order.AppId, ct) : new Dictionary<Guid, decimal>();
        var costs = SeesCosts;
        var standing = order.Outputs.Where(o => o.ReversedDate is null).ToList();
        return Row(order, await _scope.TodayAsync(ct)) with
        {

            // a report without pieces says what was used up altogether
            UnitCost = costs ? BomRules.UnitCost(standing.Select(o => (o.Quantity == 0m ? 1m : o.Quantity, o.UnitCost)), standing.Sum(o => o.Quantity)) : null,
            BomChanged = order.Status == ProductionStatus.Planned && await BomChangedAsync(order, ct),
            Components =
            [
                .. components.Select(c =>
                {
                    var level = levels.GetValueOrDefault(c.ComponentId);
                    var available = level is null ? (decimal?)null : level.Available + held.GetValueOrDefault(c.ComponentId);
                    var consumed = Consumed(order, c);
                    return new OrderComponentDto
                    {
                        ComponentId = c.ComponentId,
                        ComponentNumber = c.ComponentNumber,
                        ComponentName = c.ComponentName,
                        Unit = c.Unit,
                        Quantity = c.Quantity,
                        ActualQuantity = c.ActualQuantity,
                        ConsumedQuantity = consumed,
                        OnHand = level?.OnHand,
                        Available = available,
                        IsShort = order.IsOpen && c.ActualQuantity - consumed > 0m && available < c.ActualQuantity - consumed,
                        HasBom = made.Contains(c.ComponentId),
                    };
                }),
            ],
            Outputs =
            [
                .. await SequentialAsync(order.Outputs.OrderBy(o => o.Id), async o => new ProductionOutputDto
                {
                    Id = o.AppId,
                    Quantity = o.Quantity,
                    Date = o.OutputDate,
                    IsFinal = o.IsFinal,
                    UnitCost = costs ? o.UnitCost : null,
                    BooksStock = o.BooksStock,
                    IsBooked = o.BooksStock && !o.IsWaiting,
                    ReversedDate = o.ReversedDate,
                    ReverseReason = o.ReverseReason,
                    Numbers = await PrintAsync(order, order.AppId, order.ItemId, o.Quantity, o.Extensions, ct),
                    Consumed =
                    [
                        .. await SequentialAsync(
                            from c in o.Consumed join k in components on c.OrderComponentId equals k.Id orderby k.Position select (Taken: c, Component: k),
                            async c => new ProductionConsumptionDto(c.Component.ComponentId, c.Component.ComponentNumber, c.Component.ComponentName, c.Component.Unit, c.Taken.Quantity)
                            {
                                Numbers = await PrintAsync(order, c.Component.AppId, c.Component.ComponentId, c.Taken.Quantity, c.Taken.Extensions, ct),
                            }),
                    ],
                }),
            ],
        };
    }

    private static async Task<List<TOut>> SequentialAsync<TIn, TOut>(IEnumerable<TIn> all, Func<TIn, Task<TOut>> make)
    {
        var made = new List<TOut>();
        foreach (var one in all)
        {
            made.Add(await make(one));
        }

        return made;
    }

    /// <summary>The numbers of a line in words, as the extension that keeps them prints them; null for none.</summary>
    private async Task<string?> PrintAsync(ProductionOrder order, Guid line, Guid item, decimal quantity, string extensions, CancellationToken ct)
    {
        if (extensions.Length <= 2)
        {
            return null;
        }

        var data = ProductionScope.Read(extensions);
        var context = ProductionScope.Line(order.AppId, line, item, quantity, null) with { Language = _scope.Actor.Language, Printed = data };
        var texts = new List<string>();
        foreach (var extension in _scope.Extensions.For(ProductionScope.Lines).Where(e => data.ContainsKey(e.Id)))
        {
            if (await extension.PrintTextAsync(context, data[extension.Id], ct) is { Length: > 0 } text)
            {
                texts.Add(text);
            }
        }

        return texts.Count == 0 ? null : string.Join(" \u00b7 ", texts);
    }

    /// <summary>What the outputs that stand took of a component.</summary>
    private static decimal Consumed(ProductionOrder order, OrderComponent component) =>
        order.Outputs.Where(o => o.ReversedDate is null).SelectMany(o => o.Consumed).Where(c => c.OrderComponentId == component.Id).Sum(c => c.Quantity);

    private async Task<bool> BomChangedAsync(ProductionOrder order, CancellationToken ct)
    {
        var lines = await Db.BomLine.AsNoTracking().Where(l => l.Bom!.ItemId == order.ItemId).Select(l => new { l.ComponentId, l.Quantity }).ToListAsync(ct);
        return lines.Count > 0
            && !lines.Select(l => (l.ComponentId, l.Quantity)).ToHashSet().SetEquals(order.Components.Select(c => (c.ComponentId, c.PerUnit)));
    }

    // ------------------------------------------------------------------------------------------------------------- the order

    /// <summary>Makes an order with the components of the bill as they are now. The same <see cref="ProductionOrderInput.Id"/> twice makes one.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>required</c>, <c>quantity</c> (also when it takes more of a component than the stock can book), <c>due_before_start</c>, <c>bom_missing</c>,
    /// <c>unknown_item</c>, <c>not_goods</c>, <c>not_tracked</c> (the stock keeps no count of the article), <c>too_long</c>.
    /// </exception>
    public async Task<ProductionOrderDto> CreateAsync(ProductionOrderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(ProductionModule.Write);
        if (input.ItemId is not { } item || item == Guid.Empty)
        {
            throw ProductionScope.Error("required", "production.Error.ItemRequired", nameof(input.ItemId));
        }

        var order = new ProductionOrder { AppId = input.Id is { } wanted && wanted != Guid.Empty ? wanted : Guid.CreateVersion7(), ItemId = item };
        Apply(order, input);
        Db.ChangeTracker.Clear();
        await using (var tx = await Db.Database.BeginTransactionAsync(ct))
        {
            var made = await MadeAsync(item, nameof(input.ItemId), ct);
            order.ItemNumber = ProductionScope.Cut(made.Number, ProductionOrder.ItemNumberLength);
            order.ItemName = ProductionScope.Cut(made.Name, ProductionOrder.ItemNameLength);
            order.Unit = ProductionScope.Cut(made.UnitLabel, ProductionOrder.UnitLength);
            await TakeBomAsync(order, ct);
            order.Number = await _scope.Numbers.NextAsync(Db, ProductionModule.OrderRange, await _scope.TodayAsync(ct), ct);
            if (input.Id is { } given && await Db.ProductionOrder.AsNoTracking().AnyAsync(o => o.AppId == given, ct))
            {
                // the same request a moment ago: the number is given back with this transaction
                await tx.RollbackAsync(ct);
                return (await ManyAsync([given], ct))[0];
            }

            Db.ProductionOrder.Add(order);
            Db.Publish(ProductionEvents.Created, 1, EventOf(order));
            await Db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await AfterAsync(order.AppId);
    }

    /// <summary>Changes quantity, days and note of a planned order; its components follow the quantity.</summary>
    /// <exception cref="BizException">As <see cref="CreateAsync"/>; <c>not_found</c>, <c>not_planned</c>, <c>item_fixed</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> UpdateAsync(Guid id, ProductionOrderInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(
            id,
            revision,
            order =>
            {
                RequirePlanned(order);
                if (input.ItemId is { } item && item != order.ItemId)
                {
                    throw ProductionScope.Error("item_fixed", "production.Error.ItemFixed", nameof(input.ItemId));
                }

                Apply(order, input);
                foreach (var component in order.Components)
                {
                    component.Quantity = component.ActualQuantity = Need(component, order);
                }

                return Task.FromResult<string?>(ProductionEvents.Updated);
            },
            ct);
    }

    /// <summary>Takes the components of the bill anew into a planned order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_planned</c>, <c>bom_missing</c>, <c>unknown_item</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> RefreshBomAsync(Guid id, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        async order =>
        {
            RequirePlanned(order);
            await TakeBomAsync(order, ct);
            return ProductionEvents.Updated;
        },
        ct);

    /// <summary>Begins to work on a planned order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_planned</c>, <c>unknown_item</c>, <c>not_goods</c>, <c>not_tracked</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> StartAsync(Guid id, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        async order =>
        {
            RequirePlanned(order);
            await MadeAsync(order.ItemId, null, ct);
            order.Status = ProductionStatus.Started;
            order.PlannedStart ??= await _scope.TodayAsync(ct);
            return ProductionEvents.Started;
        },
        ct);

    /// <summary>Says what a started order really takes of a component, over the whole order: more, less, nothing.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_started</c>, <c>required</c>, <c>quantity</c>, <c>already_consumed</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> SetActualAsync(Guid id, Guid componentId, decimal? quantity, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        order =>
        {
            const string field = nameof(ActualQuantityInput.Quantity);
            RequireStarted(order);
            var component = order.Components.FirstOrDefault(c => c.ComponentId == componentId) ?? throw ProductionScope.Error("not_found", "production.Error.ComponentNotFound");
            var actual = StockRules.Round(quantity ?? throw ProductionScope.Error("required", "production.Error.QuantityRequired", field));
            if (actual is < 0m or > StockRules.MaxQuantity)
            {
                throw ProductionScope.Error("quantity", "production.Error.ActualQuantity", field, StockRules.MaxQuantity);
            }

            if (Consumed(order, component) is var consumed && actual < consumed)
            {
                throw ProductionScope.Error("already_consumed", "production.Error.AlreadyConsumed", field, consumed);
            }

            component.ActualQuantity = actual;
            return Task.FromResult<string?>(ProductionEvents.Updated);
        },
        ct);

    /// <summary>Gives up an open order; nothing of it may be made, that is taken back first or the order is ended.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_open</c>, <c>reason_required</c>, <c>has_outputs</c>, <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> CancelAsync(Guid id, string? reason, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        order =>
        {
            if (!order.IsOpen)
            {
                throw ProductionScope.Error("not_open", "production.Error.NotOpen");
            }

            order.CancelReason = Reason(reason);
            if (order.Outputs.Any(o => o.ReversedDate is null))
            {
                throw ProductionScope.Error("has_outputs", "production.Error.HasOutputs");
            }

            order.Status = ProductionStatus.Cancelled;
            return Task.FromResult<string?>(ProductionEvents.Cancelled);
        },
        ct);

    /// <summary>
    /// Ends an order of which something is made, although not everything is: the rest is not made any more, and its components go back to the stock. When they were used up,
    /// <see cref="CompleteAsync"/> reports 0 pieces instead.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_started</c>, <c>nothing_made</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> CloseAsync(Guid id, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        async order =>
        {
            RequireStarted(order);
            if (order.CompletedQuantity <= 0m)
            {
                throw ProductionScope.Error("nothing_made", "production.Error.NothingMade");
            }

            (order.Status, order.CompletedDate) = (ProductionStatus.Completed, await _scope.TodayAsync(ct));
            return ProductionEvents.Completed;
        },
        ct);

    // ------------------------------------------------------------------------------------------------------------- what is done

    /// <summary>
    /// What reporting <paramref name="quantity"/> pieces (null for the rest) would take of each component, and the fields other modules want filled for it (serial numbers,
    /// batches), with what was typed so far. Nothing is saved.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_started</c>, <c>unknown_item</c>, <c>not_goods</c>, <c>not_tracked</c>.</exception>
    public async Task<CompletionForm> CompletionAsync(Guid id, decimal? quantity, bool isFinal, CompleteInput? typed = null, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Write);
        var order = await Db.ProductionOrder.AsNoTracking().AsSplitQuery().Include(o => o.Components).Include(o => o.Outputs).ThenInclude(o => o.Consumed)
            .FirstOrDefaultAsync(o => o.AppId == id, ct) ?? throw NotFound();
        RequireStarted(order);
        var rest = Math.Max(0m, order.Quantity - order.CompletedQuantity);
        var made = quantity is { } given && (BomRules.IsQuantity(given) || (given == 0m && isFinal)) ? StockRules.Round(given) : rest;
        var final = isFinal || made >= rest;
        if (made > 0m)
        {
            await MadeAsync(order.ItemId, null, ct);
        }

        var home = await _scope.HomeAsync(ct);
        var extensions = _scope.BooksStock ? _scope.Extensions.For(ProductionScope.Lines) : [];
        async Task<List<(string ExtensionId, LineFieldDto Field)>> FieldsAsync(LineContext line, IReadOnlyDictionary<string, JsonElement>? kept)
        {
            var fields = new List<(string, LineFieldDto)>();
            foreach (var extension in extensions)
            {
                JsonElement? data = kept is not null && kept.TryGetValue(extension.Id, out var own) ? own : null;
                fields.AddRange((await extension.FieldsAsync(line, data, ct)).Select(f => (extension.Id, f)));
            }

            return fields;
        }

        var parts = new List<CompletionPart>();
        foreach (var component in order.Components.OrderBy(c => c.Position))
        {
            var take = await ShareAsync(order, component, made, final, ct);
            if (take > 0m)
            {
                parts.Add(new CompletionPart(
                    component.ComponentId,
                    component.ComponentName,
                    component.Unit,
                    take,
                    await FieldsAsync(ProductionScope.Line(order.AppId, component.AppId, component.ComponentId, take, home), typed?.Components.FirstOrDefault(c => c.ComponentId == component.ComponentId)?.Extensions)));
            }
        }

        var own = made > 0m ? await FieldsAsync(ProductionScope.Line(order.AppId, order.AppId, order.ItemId, -made, home), typed?.Extensions) : [];
        return new CompletionForm(made, rest, final, own, parts);
    }

    /// <summary>
    /// Reports pieces of a started order as done, all in one step: what they took of the components, their numbers, the state of the order. The stock follows right after,
    /// exactly once. The same <see cref="CompleteInput.RequestId"/> twice is one report. Nothing made and the order done with it: what is left of the components was used up.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>not_started</c>, <c>quantity</c>, <c>unknown_item</c>, <c>not_goods</c>, <c>not_tracked</c>; <c>component_missing</c> with the setting <c>production.requireComponents</c>; what an extension
    /// of the line refuses (<c>tracking_incomplete</c>), at <c>ext.…</c> of the article or <c>components[id].ext.…</c>.
    /// </exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> CompleteAsync(Guid id, CompleteInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(
            id,
            revision,
            async order =>
            {
                RequireStarted(order);
                var rest = order.Quantity - order.CompletedQuantity;
                var made = input.Quantity ?? rest;
                if (!BomRules.IsQuantity(made) && !(made == 0m && input.IsFinal))
                {
                    throw ProductionScope.Error("quantity", "production.Error.Quantity", nameof(input.Quantity), BomRules.MaxQuantity);
                }

                made = StockRules.Round(made);
                if (made > 0m)
                {
                    await MadeAsync(order.ItemId, null, ct);
                }

                var final = input.IsFinal || made >= rest;
                var output = new ProductionOutput
                {
                    AppId = input.RequestId is { } request && request != Guid.Empty ? request : Guid.CreateVersion7(),
                    Quantity = made,
                    OutputDate = await _scope.TodayAsync(ct),
                    IsFinal = final,
                    BooksStock = _scope.BooksStock,
                };
                if (await Db.ProductionOutput.AsNoTracking().AnyAsync(o => o.AppId == output.AppId, ct))
                {
                    throw ProductionScope.Error("request_used", "production.Error.RequestUsed");
                }

                var home = await _scope.HomeAsync(ct);
                if (made > 0m)
                {
                    output.Extensions = await NumbersAsync(ProductionScope.Line(order.AppId, order.AppId, order.ItemId, -made, home), input.Extensions, output.BooksStock, string.Empty, ct);
                }

                foreach (var component in order.Components.OrderBy(c => c.Position))
                {
                    var take = await ShareAsync(order, component, made, final, ct);
                    if (take > 0m)
                    {
                        output.Consumed.Add(new OutputComponent
                        {
                            OrderComponent = component,
                            Quantity = take,
                            Extensions = await NumbersAsync(
                                ProductionScope.Line(order.AppId, component.AppId, component.ComponentId, take, home),
                                input.Components.FirstOrDefault(c => c.ComponentId == component.ComponentId)?.Extensions,
                                output.BooksStock,
                                $"components[{component.ComponentId:D}].",
                                ct),
                        });
                    }
                }

                await RequireComponentsAsync(output, home, ct);
                if (made > 0m || output.Consumed.Count > 0)
                {
                    order.Outputs.Add(output);
                }

                order.CompletedQuantity += made;
                if (final)
                {
                    (order.Status, order.CompletedDate) = (ProductionStatus.Completed, output.OutputDate);
                }

                return final ? ProductionEvents.Completed : ProductionEvents.Produced;
            },
            ct,
            again: order => input.RequestId is { } request && order.Outputs.Any(o => o.AppId == request),
            before: () => _scope.OneReportAsync(ct));
    }

    /// <summary>
    /// Takes back pieces that were reported: the components come back, the pieces leave the stock and the average cost, exactly once. The order is open again. Taking back what
    /// was taken back changes nothing.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>reason_required</c>, <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<ProductionOrderDto> ReverseAsync(Guid id, Guid outputId, string? reason, long? revision = null, CancellationToken ct = default) => ChangeAsync(
        id,
        revision,
        async order =>
        {
            var output = order.Outputs.FirstOrDefault(o => o.AppId == outputId) ?? throw ProductionScope.Error("not_found", "production.Error.OutputNotFound");
            output.ReverseReason = Reason(reason);
            output.ReversedDate = await _scope.TodayAsync(ct);
            order.CompletedQuantity -= output.Quantity;
            (order.Status, order.CompletedDate) = (ProductionStatus.Started, null);
            return ProductionEvents.Reversed;
        },
        ct,
        again: order => order.Outputs.Any(o => o.AppId == outputId && o.ReversedDate is not null),
        about: outputId);

    private async Task<decimal> ShareAsync(ProductionOrder order, OrderComponent component, decimal made, bool isFinal, CancellationToken ct) => Bookable(component, BomRules.Share(
        component.ActualQuantity,
        Consumed(order, component),
        order.Quantity,
        order.CompletedQuantity,
        made,
        isFinal,
        whole: await _scope.Tracking.ModeAsync(component.ComponentId, ct) == TrackingMode.Serial,
        isSet: component.ActualQuantity != component.Quantity));

    /// <summary>The numbers of a line as the extensions keep them; every piece has to have its number.</summary>
    private async Task<string> NumbersAsync(LineContext line, IReadOnlyDictionary<string, JsonElement>? given, bool books, string prefix, CancellationToken ct)
    {
        if (!books)
        {
            // nothing moves, so nobody asks for numbers; what came along is kept
            return ProductionScope.Write(given ?? new Dictionary<string, JsonElement>());
        }

        var result = await _scope.Extensions.ValidateAllAsync(ProductionScope.Lines, line, given, LineStage.Commit, ct);
        if (result.Errors.FirstOrDefault() is { Key: { } field, Value: { } error })
        {
            throw new BizException(error.Code ?? "invalid", error.TextKey, [.. error.Args]) { Field = prefix + field };
        }

        return ProductionScope.Write(result.Data);
    }

    /// <summary>
    /// With <see cref="ProductionModule.RequireComponents"/>: what the output takes has to lie at the location it is taken from, less what other outputs took that the stock
    /// did not book yet. Only one report at a time runs in the company then, so two never take the same last piece.
    /// </summary>
    private async Task RequireComponentsAsync(ProductionOutput output, Guid? home, CancellationToken ct)
    {
        if (!output.BooksStock || !_scope.Settings.GetBool(ProductionModule.RequireComponents))
        {
            return;
        }

        var levels = await _scope.LevelsAsync(output.Consumed.Select(c => c.OrderComponent!.ComponentId), ct);
        var waiting = await Db.OutputComponent.AsNoTracking()
            .Where(c => c.Output!.BooksStock && c.Output.BookedDate == null && c.Output.ReversedDate == null)
            .GroupBy(c => c.OrderComponent!.ComponentId).Select(g => new { g.Key, Sum = g.Sum(c => c.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);
        foreach (var part in output.Consumed)
        {
            var component = part.OrderComponent!;
            if (!levels.TryGetValue(component.ComponentId, out var level))
            {
                // the stock keeps no count of it
                continue;
            }

            var there = (level.Locations.FirstOrDefault(l => l.LocationId == home)?.OnHand ?? 0m) - waiting.GetValueOrDefault(component.ComponentId);
            if (there < part.Quantity)
            {
                throw ProductionScope.Error("component_missing", "production.Error.ComponentMissing", null, component.ComponentName, part.Quantity - there, component.Unit);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- shared

    private static BizException NotFound() => new("not_found", "production.Error.NotFound");

    private static void RequirePlanned(ProductionOrder order)
    {
        if (order.Status != ProductionStatus.Planned)
        {
            throw ProductionScope.Error("not_planned", order.IsOpen ? "production.Error.NotPlanned" : "production.Error.NotOpen");
        }
    }

    private static void RequireStarted(ProductionOrder order)
    {
        if (order.Status != ProductionStatus.Started)
        {
            throw ProductionScope.Error("not_started", order.IsOpen ? "production.Error.NotStarted" : "production.Error.NotOpen");
        }
    }

    private static string Reason(string? reason) =>
        ProductionScope.Clean(reason, ProductionOrder.ReasonLength, nameof(ProductionReasonInput.Reason))
        ?? throw ProductionScope.Error("reason_required", "production.Error.ReasonRequired", nameof(ProductionReasonInput.Reason));

    private static void Apply(ProductionOrder order, ProductionOrderInput input)
    {
        if (input.Quantity is not { } quantity || !BomRules.IsQuantity(quantity))
        {
            throw ProductionScope.Error("quantity", "production.Error.Quantity", nameof(input.Quantity), BomRules.MaxQuantity);
        }

        if (input.DueDate < input.PlannedStart)
        {
            throw ProductionScope.Error("due_before_start", "production.Error.DueBeforeStart", nameof(input.DueDate));
        }

        order.Quantity = StockRules.Round(quantity);
        (order.PlannedStart, order.DueDate) = (input.PlannedStart, input.DueDate);
        order.Notes = ProductionScope.Clean(input.Notes, ProductionOrder.NotesLength, nameof(input.Notes));
    }

    /// <summary>What the order needs of a component; refused when the stock could never book it.</summary>
    private static decimal Need(OrderComponent component, ProductionOrder order) => Bookable(component, BomRules.Need(component.PerUnit, order.Quantity));

    private static decimal Bookable(OrderComponent component, decimal quantity) => quantity <= StockRules.MaxQuantity
        ? quantity
        : throw ProductionScope.Error("quantity", "production.Error.NeedTooLarge", nameof(ProductionOrderInput.Quantity), component.ComponentName, StockRules.MaxQuantity);

    /// <summary>The article that is made: it has to be there, and the stock has to keep count of it while it books, or the components would leave alone.</summary>
    /// <exception cref="BizException"><c>unknown_item</c>, <c>not_goods</c>, <c>not_tracked</c>.</exception>
    private async Task<ItemRef> MadeAsync(Guid item, string? field, CancellationToken ct)
    {
        var made = (await _scope.ItemsAsync([item], ct)).GetValueOrDefault(item) ?? throw ProductionScope.Error("unknown_item", "production.Error.ItemUnknown", field);
        if (made.Kind != ItemKind.Goods)
        {
            throw ProductionScope.Error("not_goods", "production.Error.ServiceNotMade", field, made.Name);
        }

        return made.TracksStock || !_scope.BooksStock ? made : throw ProductionScope.Error("not_tracked", "production.Error.NotCounted", field, made.Name);
    }

    /// <summary>The components of the bill as they are now, for the quantity of the order.</summary>
    private async Task TakeBomAsync(ProductionOrder order, CancellationToken ct)
    {
        var lines = await Db.BomLine.AsNoTracking().Where(l => l.Bom!.ItemId == order.ItemId).OrderBy(l => l.Id).Select(l => new { l.ComponentId, l.Quantity }).ToListAsync(ct);
        if (lines.Count == 0)
        {
            throw ProductionScope.Error("bom_missing", "production.Error.BomMissing", nameof(ProductionOrderInput.ItemId));
        }

        var items = await _scope.ItemsAsync(lines.Select(l => l.ComponentId), ct);
        if (lines.Any(l => !items.ContainsKey(l.ComponentId)))
        {
            throw ProductionScope.Error("unknown_item", "production.Error.ComponentGone", nameof(ProductionOrderInput.ItemId));
        }

        foreach (var gone in order.Components.Where(c => lines.All(l => l.ComponentId != c.ComponentId)).ToList())
        {
            Db.OrderComponent.Remove(gone);
        }

        for (var place = 0; place < lines.Count; place++)
        {
            var line = lines[place];
            var item = items[line.ComponentId];
            if (order.Components.FirstOrDefault(c => c.ComponentId == line.ComponentId) is not { } component)
            {
                component = new OrderComponent { ComponentId = line.ComponentId };
                order.Components.Add(component);
            }

            component.Position = place + 1;
            component.ComponentNumber = ProductionScope.Cut(item.Number, ProductionOrder.ItemNumberLength);
            component.ComponentName = ProductionScope.Cut(item.Name, ProductionOrder.ItemNameLength);
            component.Unit = ProductionScope.Cut(item.UnitLabel, ProductionOrder.UnitLength);
            component.PerUnit = line.Quantity;
            component.Quantity = component.ActualQuantity = Need(component, order);
        }
    }

    /// <summary>
    /// Changes an order that is held until it is saved, tells the others and lets the stock follow. <paramref name="again"/> says that the same was done already: then nothing
    /// happens, whatever revision the caller saw.
    /// </summary>
    private async Task<ProductionOrderDto> ChangeAsync(
        Guid id, long? revision, Func<ProductionOrder, Task<string?>> change, CancellationToken ct, Func<ProductionOrder, bool>? again = null, Func<Task>? before = null, Guid? about = null)
    {
        _scope.Demand(ProductionModule.Write);
        try
        {
            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            if (before is not null)
            {
                await before();
            }

            var order = await _scope.HoldAsync(id, ct) ?? throw NotFound();
            if (again?.Invoke(order) != true)
            {
                Db.ExpectRevision(order, revision);
                var known = order.Outputs.Select(o => o.AppId).ToHashSet();
                var happened = await change(order);

                // a change of a component or an output is a change of the order: an old revision of another page is a conflict
                Db.Entry(order).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
                if (happened is not null)
                {
                    Db.Publish(happened, 1, EventOf(order, order.Outputs.FirstOrDefault(o => about is { } named ? o.AppId == named : !known.Contains(o.AppId))));
                }

                await Db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        }
        finally
        {
            Db.ChangeTracker.Clear();
        }

        return await AfterAsync(id);
    }

    /// <summary>
    /// Lets the stock follow at once, so whoever looks sees it. When that fails nothing is lost: the event of the change does the same again until it worked. What is saved is
    /// saved, so a caller that has gone stops nothing any more.
    /// </summary>
    private async Task<ProductionOrderDto> AfterAsync(Guid id)
    {
        try
        {
            await _stock.SyncAsync(id, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The stock could not follow the production order {Order} at once; its event tries again.", id);
        }

        Db.ChangeTracker.Clear();
        return (await ManyAsync([id], CancellationToken.None))[0];
    }

    private static ProductionOrderEvent EventOf(ProductionOrder order, ProductionOutput? output = null) => new()
    {
        Id = order.AppId,
        Number = order.Number,
        ItemId = order.ItemId,
        ItemNumber = order.ItemNumber,
        ItemName = order.ItemName,
        Quantity = order.Quantity,
        CompletedQuantity = order.CompletedQuantity,
        Status = order.Status,
        DueDate = order.DueDate,
        OutputId = output?.AppId,
        OutputQuantity = output?.Quantity ?? 0m,
        Consumed =
        [
            .. (output?.Consumed ?? []).Select(c => (Taken: c, Component: c.OrderComponent ?? order.Components.First(k => k.Id == c.OrderComponentId))).OrderBy(c => c.Component.Position)
                .Select(c => new ProductionConsumptionDto(c.Component.ComponentId, c.Component.ComponentNumber, c.Component.ComponentName, c.Component.Unit, c.Taken.Quantity)),
        ],
    };
}

/// <summary>What a report would take, and the fields other modules want filled for it (<see cref="ProductionOrderService.CompletionAsync"/>).</summary>
/// <param name="Quantity">The pieces.</param>
/// <param name="Rest">What is still open of the order.</param>
/// <param name="IsFinal">Whether the order is done with it.</param>
/// <param name="Fields">The fields of the article, by the id of the extension.</param>
/// <param name="Parts">The components it takes something of.</param>
public sealed record CompletionForm(decimal Quantity, decimal Rest, bool IsFinal, IReadOnlyList<(string ExtensionId, LineFieldDto Field)> Fields, IReadOnlyList<CompletionPart> Parts);

/// <summary>A component in <see cref="CompletionForm"/>.</summary>
/// <param name="ComponentId">The article.</param>
/// <param name="Name">Its name.</param>
/// <param name="Unit">Its unit.</param>
/// <param name="Take">How much is taken.</param>
/// <param name="Fields">Its fields, by the id of the extension.</param>
public sealed record CompletionPart(Guid ComponentId, string Name, string Unit, decimal Take, IReadOnlyList<(string ExtensionId, LineFieldDto Field)> Fields);

/// <summary>The orders for <c>GET changes</c> (K-16): the DTO of <c>GET production/orders/{id}</c>.</summary>
internal sealed class ProductionOrderChangeRecords(ProductionOrderService orders) : IChangeRecords
{
    public string RecordType => ProductionNames.OrderRecord;

    public string? ReadPermission => ProductionModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => (await orders.ManyAsync(ids, ct)).ToDictionary(o => o.Id, o => (object)o);
}
