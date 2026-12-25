using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Demo;

namespace MatBiz.Tax.Business;

/// <summary>
/// The export of the demo company „Klangwerk HiFi GmbH": the smallest numbers DATEV allows, the accounts of SKR03 and the few the template leaves to the company, so the last month can be exported at
/// once. None of them is confirmed by a tax adviser.
/// </summary>
public sealed class DatevDemo(DatevSettingsService settings) : IDemoData
{
    public int Order => 285;

    public string Key => "datev";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((await settings.GetAsync(ct)).Consultant is not null)
        {
            return;
        }

        await settings.SaveAsync(new DatevSettingsInput { Consultant = 1001, Client = 1, Chart = DatevChart.Skr03 }, ct: ct);
        await settings.ApplyTemplateAsync(DatevChart.Skr03, ct);

        // money that is on its way (1360 "Geldtransit" of the list the template comes from), the bank account for a payment without a method, goods for a cost without a category
        await settings.SaveAccountsAsync(
        [
            new DatevAccountInput(new DatevSlot(DatevPurpose.Money, PaymentMethod: "card").Key, "1360"),
            new DatevAccountInput(new DatevSlot(DatevPurpose.Money, PaymentMethod: "online").Key, "1360"),
            new DatevAccountInput(new DatevSlot(DatevPurpose.Money, PaymentMethod: string.Empty).Key, "1200"),
            new DatevAccountInput(new DatevSlot(DatevPurpose.Expense, CostCategory: string.Empty).Key, "3200"),
        ], ct);
    }
}
