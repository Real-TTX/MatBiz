using MatBiz.Domain.Accounting;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Datev;

/// <summary>An account of a template.</summary>
/// <param name="Slot">What it is for.</param>
/// <param name="Account">Its number with four digits (a personal account five).</param>
/// <param name="Automatic">DATEV works the tax out from the account itself.</param>
/// <param name="Source">Where the number was read.</param>
public sealed record DatevChartAccount(DatevSlot Slot, string Account, bool Automatic, string Source)
{
    /// <summary>No tax adviser has confirmed it yet (package S-04).</summary>
    public bool ToCheck { get; init; } = true;

    /// <summary>What the account is called in the catalogue: <c>accounting.Account.&lt;name&gt;</c> (E-11).</summary>
    public string Name { get; init; } = string.Empty;
}

/// <summary>An account of a template that only the journal needs (E-11): DATEV works the taxes out itself, and equity, wages and the like come from no record.</summary>
/// <param name="Name">What it is called in the catalogue: <c>accounting.Account.&lt;name&gt;</c>.</param>
/// <param name="Account">Its number with four digits.</param>
/// <param name="Type">What it is.</param>
/// <param name="Tax">The tax it takes; null for none.</param>
/// <param name="Source">Where the number was read.</param>
public sealed record LedgerChartAccount(string Name, string Account, LedgerAccountType Type, LedgerTax? Tax, string Source)
{
    /// <summary>No tax adviser has confirmed it yet (package S-04).</summary>
    public bool ToCheck { get; init; } = true;
}

/// <summary>
/// The templates of the assignment. A template names only accounts somebody could read somewhere; every one of them is to be checked by a tax adviser (<see cref="DatevChartAccount.ToCheck"/>, package
/// S-04). What has no source or could mean several accounts is left out on purpose, and the preview says that it is missing: reverse charge at purchases (goods, building work and services from
/// abroad have accounts of their own), card and online payments, freight, equipment, taxable sales at 0 %, rounding, write-offs and dunning fees.
/// </summary>
public static class DatevCharts
{
    /// <summary>The accounts of generation 2 of MatBiz.</summary>
    private const string Generation2 = "MatBiz gen2, DatevExport.cs";

    /// <summary>SKR03 in the legal state of 30 June 2026, read on 25 December 2026.</summary>
    private const string List03 = "https://www.steuerschroeder.de/Kontenrahmen-SKR03-Prozessgliederungsprinzip.html";

    /// <summary>SKR04 in the legal state of 30 June 2026, read on 25 December 2026.</summary>
    private const string List04 = "https://www.steuerschroeder.de/Kontenrahmen-SKR04-Bilanzgliederungsprinzip.html";

    /// <summary>The accounts of a small business from 2026 on, read on 25 December 2026.</summary>
    private const string SmallBusiness2026 = "https://help.lexware.de/de-form/articles/590365-anderungen-des-kontenrahmens-2026";

    /// <summary>The ranges of customers and suppliers, read on 25 December 2026.</summary>
    private const string Ranges = "https://help.lexware.de/de-form/articles/548155-warum-sind-die-bereiche-fur-kunden-und-lieferantennummern-fest-definiert";

    /// <summary>The first personal account of a customer with accounts of four digits.</summary>
    public const int FirstDebtor = 10_000;

    /// <summary>The first personal account of a supplier with accounts of four digits.</summary>
    public const int FirstCreditor = 70_000;

    /// <summary>The accounts of <paramref name="chart"/>; none for <see cref="DatevChart.None"/>.</summary>
    public static IReadOnlyList<DatevChartAccount> Of(DatevChart chart) => chart switch
    {
        DatevChart.Skr03 => Skr03,
        DatevChart.Skr04 => Skr04,
        _ => [],
    };

    /// <summary>
    /// The accounts of <paramref name="chart"/> only the journal needs: the taxes per case and rate (a case without a rate takes every rate without an account of its own), equity, wages, bank charges.
    /// None for <see cref="DatevChart.None"/>.
    /// </summary>
    public static IReadOnlyList<LedgerChartAccount> LedgerOf(DatevChart chart) => chart switch
    {
        DatevChart.Skr03 => Ledger03,
        DatevChart.Skr04 => Ledger04,
        _ => [],
    };

    /// <summary>The first and the last account customers or suppliers can have with accounts of <paramref name="length"/> digits.</summary>
    public static (int First, int Last) RangeOf(DatevRole role, int length)
    {
        var factor = 1;
        for (var i = 4; i < length; i++)
        {
            factor *= 10;
        }

        return role == DatevRole.Debtor ? (FirstDebtor * factor, (FirstCreditor * factor) - 1) : (FirstCreditor * factor, (100_000 * factor) - 1);
    }

    private static IReadOnlyList<DatevChartAccount> Skr03 { get; } = Build(
        List03,
        new Dictionary<string, string>
        {
            ["taxable19"] = "8400", ["taxable7"] = "8300", ["exempt"] = "8100", ["small"] = "8192", ["reverse"] = "8337", ["service"] = "8336", ["supply"] = "8125", ["export"] = "8120",
            ["outside"] = "8338", ["margin"] = "8200", ["oss"] = "8320",
            ["granted"] = "8730", ["granted19"] = "8736", ["granted7"] = "8731", ["grantedSmall"] = "8707", ["grantedReverse"] = "8741", ["grantedService"] = "8742", ["grantedSupply"] = "8743",
            ["received"] = "3730", ["received19"] = "3736", ["received7"] = "3731", ["receivedEu19"] = "3748", ["receivedEu7"] = "3746", ["receivedReverse19"] = "3151",
            ["goods"] = "3200", ["goods19"] = "3400", ["goods7"] = "3300", ["eu19"] = "3425", ["eu7"] = "3420", ["services"] = "3100", ["rent"] = "4210", ["energy"] = "4240", ["office"] = "4930",
            ["telecom"] = "4920", ["vehicles"] = "4530", ["travel"] = "4660", ["marketing"] = "4600", ["insurance"] = "4360", ["other"] = "4900",
            ["cash"] = "1000", ["bank"] = "1200",
        },
        ["taxable19", "taxable7", "exempt", "margin"]);

    private static IReadOnlyList<DatevChartAccount> Skr04 { get; } = Build(
        List04,
        new Dictionary<string, string>
        {
            ["taxable19"] = "4400", ["taxable7"] = "4300", ["exempt"] = "4100", ["small"] = "4184", ["reverse"] = "4337", ["service"] = "4336", ["supply"] = "4125", ["export"] = "4120",
            ["outside"] = "4338", ["margin"] = "4200", ["oss"] = "4320",
            ["granted"] = "4730", ["granted19"] = "4736", ["granted7"] = "4731", ["grantedSmall"] = "4707", ["grantedReverse"] = "4741", ["grantedService"] = "4742", ["grantedSupply"] = "4743",
            ["received"] = "5730", ["received19"] = "5736", ["received7"] = "5731", ["receivedEu19"] = "5748", ["receivedEu7"] = "5746", ["receivedReverse19"] = "5951",
            ["goods"] = "5200", ["goods19"] = "5400", ["goods7"] = "5300", ["eu19"] = "5425", ["eu7"] = "5420", ["services"] = "5900", ["rent"] = "6310", ["energy"] = "6325", ["office"] = "6815",
            ["telecom"] = "6805", ["vehicles"] = "6530", ["travel"] = "6650", ["marketing"] = "6600", ["insurance"] = "6400", ["other"] = "6300",
            ["cash"] = "1600", ["bank"] = "1800",
        },
        []);

    /// <summary>Read on 28 December 2026.</summary>
    private static IReadOnlyList<LedgerChartAccount> Ledger03 { get; } = BuildLedger(
        List03,
        new Dictionary<string, string>
        {
            ["vat19"] = "1776", ["vat7"] = "1771", ["vatEu19"] = "1774", ["vatEu"] = "1772", ["vatReverse19"] = "1787", ["vatReverse"] = "1785", ["vatOss"] = "1767",
            ["input19"] = "1576", ["input7"] = "1571", ["inputEu19"] = "1574", ["inputEu"] = "1572", ["inputReverse19"] = "1577", ["inputReverse"] = "1578",
            ["vatPaid"] = "1780", ["capital"] = "0800", ["profit"] = "0860", ["drawings"] = "1800", ["deposits"] = "1890", ["opening"] = "9000",
            ["wages"] = "4100", ["depreciation"] = "4830", ["bankFees"] = "4970",
        });

    /// <summary>Read on 28 December 2026.</summary>
    private static IReadOnlyList<LedgerChartAccount> Ledger04 { get; } = BuildLedger(
        List04,
        new Dictionary<string, string>
        {
            ["vat19"] = "3806", ["vat7"] = "3801", ["vatEu19"] = "3804", ["vatEu"] = "3802", ["vatReverse19"] = "3837", ["vatReverse"] = "3835", ["vatOss"] = "3817",
            ["input19"] = "1406", ["input7"] = "1401", ["inputEu19"] = "1404", ["inputEu"] = "1402", ["inputReverse19"] = "1407", ["inputReverse"] = "1408",
            ["vatPaid"] = "3820", ["capital"] = "2900", ["profit"] = "2970", ["drawings"] = "2100", ["deposits"] = "2180", ["opening"] = "9000",
            ["wages"] = "6000", ["depreciation"] = "6220", ["bankFees"] = "6855",
        });

    private static IReadOnlyList<LedgerChartAccount> BuildLedger(string list, Dictionary<string, string> numbers)
    {
        LedgerChartAccount Of(string name, LedgerAccountType type, LedgerTax? tax = null) => new(name, numbers[name], type, tax, list);
        LedgerChartAccount Owed(string name, string taxCase, decimal? percent = null) => Of(name, LedgerAccountType.Liability, new LedgerTax(LedgerTaxRole.SaleTax, taxCase, percent));
        LedgerChartAccount TakenOff(string name, string taxCase, decimal? percent = null) => Of(name, LedgerAccountType.Asset, new LedgerTax(LedgerTaxRole.PurchaseTax, taxCase, percent));
        return
        [
            Owed("vat19", TaxCaseKeys.Taxable, 19m), Owed("vat7", TaxCaseKeys.Taxable, 7m), Owed("vatOss", TaxCaseKeys.Oss),
            Owed("vatEu19", TaxCaseKeys.InputIntraEu, 19m), Owed("vatEu", TaxCaseKeys.InputIntraEu),
            Owed("vatReverse19", TaxCaseKeys.InputReverseCharge, 19m), Owed("vatReverse", TaxCaseKeys.InputReverseCharge),
            TakenOff("input19", TaxCaseKeys.Input, 19m), TakenOff("input7", TaxCaseKeys.Input, 7m),
            TakenOff("inputEu19", TaxCaseKeys.InputIntraEu, 19m), TakenOff("inputEu", TaxCaseKeys.InputIntraEu),
            TakenOff("inputReverse19", TaxCaseKeys.InputReverseCharge, 19m), TakenOff("inputReverse", TaxCaseKeys.InputReverseCharge),
            Of("vatPaid", LedgerAccountType.Liability), Of("capital", LedgerAccountType.Equity), Of("profit", LedgerAccountType.Equity),
            Of("drawings", LedgerAccountType.Equity), Of("deposits", LedgerAccountType.Equity), Of("opening", LedgerAccountType.Equity),
            Of("wages", LedgerAccountType.Expense), Of("depreciation", LedgerAccountType.Expense), Of("bankFees", LedgerAccountType.Expense),
        ];
    }

    private static IReadOnlyList<DatevChartAccount> Build(string list, Dictionary<string, string> numbers, string[] ofGeneration2)
    {
        var accounts = new List<DatevChartAccount>();
        void Add(string name, DatevSlot slot, bool automatic = false) => accounts.Add(new DatevChartAccount(
            slot, numbers[name], automatic, ofGeneration2.Contains(name, StringComparer.Ordinal) ? Generation2 : name is "small" or "grantedSmall" ? SmallBusiness2026 : list) { Name = name });

        Add("taxable19", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Taxable, 19m), true);
        Add("taxable7", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Taxable, 7m), true);
        Add("exempt", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Exempt));
        Add("small", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.SmallBusiness));
        Add("reverse", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.ReverseCharge));
        Add("service", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.EuService));
        Add("supply", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.IntraEuSupply));
        Add("export", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Export));
        Add("outside", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.OutsideScope));
        Add("margin", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Margin));
        Add("oss", new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Oss), true);

        Add("granted", new DatevSlot(DatevPurpose.DiscountGranted));
        Add("granted19", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.Taxable, 19m), true);
        Add("granted7", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.Taxable, 7m), true);
        Add("grantedSmall", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.SmallBusiness));
        Add("grantedReverse", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.ReverseCharge));
        Add("grantedService", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.EuService));
        Add("grantedSupply", new DatevSlot(DatevPurpose.DiscountGranted, TaxCaseKeys.IntraEuSupply));

        Add("received", new DatevSlot(DatevPurpose.DiscountReceived));
        Add("received19", new DatevSlot(DatevPurpose.DiscountReceived, TaxCaseKeys.Input, 19m), true);
        Add("received7", new DatevSlot(DatevPurpose.DiscountReceived, TaxCaseKeys.Input, 7m), true);
        Add("receivedEu19", new DatevSlot(DatevPurpose.DiscountReceived, TaxCaseKeys.InputIntraEu, 19m), true);
        Add("receivedEu7", new DatevSlot(DatevPurpose.DiscountReceived, TaxCaseKeys.InputIntraEu, 7m), true);
        Add("receivedReverse19", new DatevSlot(DatevPurpose.DiscountReceived, TaxCaseKeys.InputReverseCharge, 19m), true);

        Add("goods", new DatevSlot(DatevPurpose.Expense, CostCategory: "goods"));
        Add("goods19", new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.Input, 19m, "goods"), true);
        Add("goods7", new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.Input, 7m, "goods"), true);
        Add("eu19", new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.InputIntraEu, 19m), true);
        Add("eu7", new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.InputIntraEu, 7m), true);
        foreach (var category in (string[])["services", "rent", "energy", "office", "telecom", "vehicles", "travel", "marketing", "insurance", "other"])
        {
            Add(category, new DatevSlot(DatevPurpose.Expense, CostCategory: category));
        }

        Add("cash", new DatevSlot(DatevPurpose.Money, PaymentMethod: "cash"));
        Add("bank", new DatevSlot(DatevPurpose.Money, PaymentMethod: "transfer"));
        Add("bank", new DatevSlot(DatevPurpose.Money, PaymentMethod: "direct-debit"));

        accounts.Add(new DatevChartAccount(new DatevSlot(DatevPurpose.DebtorCollective), "10000", false, Generation2) { Name = "debtors" });
        accounts.Add(new DatevChartAccount(new DatevSlot(DatevPurpose.CreditorCollective), "70000", false, Ranges) { Name = "creditors" });
        return accounts;
    }
}
