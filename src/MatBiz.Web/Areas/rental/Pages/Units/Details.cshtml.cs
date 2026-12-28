using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Units;

/// <summary>A unit (<c>/rental/Units/Details?id=</c>): its prices, whether it is free, and its contracts.</summary>
[RequireRight(RentalModule.Read)]
public sealed class DetailsModel(RentalUnitService units, RentalContractService contracts, AuditTrail audit, IRecordContributions contributions, IBizHost host) : RentalPageModel(host)
{
    /// <summary>How many contracts the page shows.</summary>
    public const int Rows = 20;

    private const string UnitTab = "unit";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RentalUnitDto Unit { get; private set; } = null!;

    /// <summary>What the stock says about its article; null for none, and for who may not read it.</summary>
    public StockLevelDto? Level { get; private set; }

    public PageResult<RentalContractDto> Contracts { get; private set; } = null!;

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await units.FindAsync(Id, ct) is not { } unit)
        {
            return NotFound();
        }

        (Unit, Level) = (unit, await units.StockAsync(unit, ct));
        Contracts = await contracts.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [ContractList.UnitFilter] = Id.ToString("D") } }, ct);
        var record = new RecordRef(RentalNames.UnitRecord, Id);
        History = await audit.HistoryAsync(record, ct: ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(UnitTab, Text.T("rental.Record.Unit"), RentalModule.UnitIcon, RentalView.Unit(Id), null)], UnitTab, ct);
        return Page();
    }
}
