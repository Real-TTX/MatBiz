using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Demo;

namespace MatBiz.Tax.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the return of the period before the last one is finalized and handed in; the last one waits to be checked. The documents are those of the
/// other modules.
/// </summary>
public sealed class TaxDemo(VatReturnService returns) : IDemoData
{
    public int Order => 280;

    public string Key => "tax";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var period = (await returns.LastPeriodAsync(ct)).Previous;
        if ((await returns.ListAsync(period.Year, ct)).Count > 0)
        {
            return;
        }

        var kept = await returns.FinalizeAsync(period, new VatFinalizeInput(AcceptOpen: true), ct);
        await returns.MarkSubmittedAsync(kept.ReturnId!.Value, new VatSubmittedInput(period.Last.AddDays(8), "DE-" + period.Last.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)), ct);
    }
}
