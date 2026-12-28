using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Rental.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": what a hi-fi shop lends for parties and conferences, one contract that comes back today, one that is back and waits for its invoice,
/// one that is reserved for next week with its deposit, and a draft. No unit has an article, so the stock of the demo stays as its own data says.
/// </summary>
public sealed class RentalDemo(RentalUnitService units, RentalContractService contracts, ModuleSwitchService modules, IBizHost host) : IDemoData
{
    /// <summary>The key the contract that waits for its invoice is remembered under.</summary>
    public const string ReturnedKey = "rental.returned";

    public int Order => 300;

    public string Key => "rental";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("contacts." + DemoContext.Klangwerk.FirstCustomer) is not { } hotel)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Rental, withRequirements: true, ct);
        if ((await units.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var today = context.Today;
        var cafe = context.FindAppId("contacts.Caf\u00e9 Elbblick") ?? hotel;
        var speakers = await units.SaveAsync(new RentalUnitInput { Name = T("Speakers"), SerialNumber = "KW-PA-3310", Quantity = 1, DayPrice = 85m, WeekPrice = 390m, MonthPrice = 1150m, Deposit = 300m, Condition = T("Speakers.Condition"), IsAvailable = true }, ct: ct);
        var microphones = await units.SaveAsync(new RentalUnitInput { Name = T("Microphones"), Quantity = 6, DayPrice = 14m, WeekPrice = 59m, Deposit = 50m, IsAvailable = true }, ct: ct);
        var decks = await units.SaveAsync(new RentalUnitInput { Name = T("Decks"), Quantity = 2, DayPrice = 39m, WeekPrice = 160m, MonthPrice = 480m, Deposit = 150m, IsAvailable = true }, ct: ct);
        await units.SaveAsync(new RentalUnitInput { Name = T("Projector"), SerialNumber = "BX-7741", Quantity = 1, DayPrice = 45m, WeekPrice = 190m, Condition = T("Projector.Condition"), IsAvailable = false }, ct: ct);

        async Task<RentalContractDto> Make(Guid contact, int from, int to, bool reserve, params (RentalUnitDto Unit, int Quantity)[] lines)
        {
            var made = await contracts.SaveAsync(
                new RentalContractInput { ContactId = contact, FromDate = today.AddDays(from), ToDate = today.AddDays(to), Lines = [.. lines.Select(l => new RentalLineInput { UnitId = l.Unit.Id, Quantity = l.Quantity })] }, ct: ct);
            return reserve ? await contracts.ReserveAsync(made.Id, ct: ct) : made;
        }

        var back = await Make(cafe, -4, 0, true, (decks, 1));
        await contracts.HandOutAsync(back.Id, ct: ct);
        await contracts.ReturnAsync(back.Id, new ReturnInput(), ct);
        context.Remember(ReturnedKey, back.Id);

        var here = await Make(hotel, -2, 0, true, (speakers, 1), (microphones, 2));
        await contracts.AddDepositAsync(here.Id, new DepositInput { Kind = RentalDepositKind.Received, Amount = 400m, Method = T("Cash") }, ct);
        await contracts.HandOutAsync(here.Id, ct: ct);

        var soon = await Make(hotel, 5, 9, true, (speakers, 1), (microphones, 4), (decks, 2));
        await contracts.AddDepositAsync(soon.Id, new DepositInput { Kind = RentalDepositKind.Received, Amount = 500m, Method = T("Cash") }, ct);
        await Make(cafe, 12, 13, false, (microphones, 3));
    }

    private string T(string key) => Text.In(host.Actor.Language, "rental.Demo." + key);
}
