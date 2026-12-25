using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Lists;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>Serial numbers: their list and where each one is. They change only with the stock.</summary>
public sealed class SerialService
{
    private readonly TrackingScope _scope;

    internal SerialService(TrackingScope scope) => _scope = scope;

    private TrackingDbContext Db => _scope.Db;

    /// <summary>The list as it can be asked for, in the language of the reader.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(Guid? itemAppId = null, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return TrackingLists.WithItem(TrackingLists.Serials([]).Describe(_scope.Actor.Language), itemAppId is { } id ? await _scope.Items.FindAsync(id, ct) : null, _scope.Actor.Language);
    }

    /// <summary>A page of the list.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<SerialDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(TrackingRights.Read);
        var spec = TrackingLists.Serials(await TrackingLists.ItemsOfAsync(_scope, request.Search, ct), request);
        var rows = await ListRunner.RunAsync(Db.Serial.AsNoTracking(), request, spec, s => s, ct);
        return new PageResult<SerialDto>(await DtosAsync(rows.Items, ct), rows.Total, rows.Matching, rows.Page, rows.PageSize);
    }

    /// <summary>A serial number; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<SerialDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await Db.Serial.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == appId, ct) is { } serial ? (await DtosAsync([serial], ct))[0] : null;
    }

    /// <summary>The serial numbers written exactly so, of an item or of all: two makers may use the same one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<SerialDto>> FindAsync(string number, Guid? itemAppId = null, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return TrackingRules.Clean(number) is { } clean && TrackingRules.IsReadable(clean)
            ? await DtosAsync(await Db.Serial.AsNoTracking().Where(s => s.Number == clean && (itemAppId == null || s.ItemAppId == itemAppId)).OrderBy(s => s.Id).Take(TrackingLists.PageSize).ToListAsync(ct), ct)
            : [];
    }

    private async Task<IReadOnlyList<SerialDto>> DtosAsync(IReadOnlyList<Serial> serials, CancellationToken ct)
    {
        if (serials.Count == 0)
        {
            return [];
        }

        var items = await _scope.ItemsAsync(serials.Select(s => s.ItemAppId), ct);
        var places = await _scope.PlacesAsync(ct);
        return
        [
            .. serials.Select(s => new SerialDto
            {
                Id = s.AppId,
                Revision = s.Revision,
                ItemId = s.ItemAppId,
                ItemNumber = items.GetValueOrDefault(s.ItemAppId)?.Number,
                ItemName = items.GetValueOrDefault(s.ItemAppId)?.Name,
                Number = s.Number,
                Status = s.Status,
                LocationId = s.LocationAppId,
                LocationName = s.LocationAppId is { } at ? places.GetValueOrDefault(at) : null,
                Created = s.CreateDate,
            }),
        ];
    }
}
