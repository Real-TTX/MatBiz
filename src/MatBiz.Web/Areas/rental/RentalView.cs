using MatBiz.Contracts.Rental;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Rental;

/// <summary>How the pages of the module write units and contracts, in the language of the page.</summary>
public static class RentalView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>An amount; a dash for one nobody said.</summary>
    public static string Money(decimal? amount, string currency) => amount is { } known ? Money(known, currency) : "\u2013";

    /// <summary>An amount as a form field takes it.</summary>
    public static string PriceField(decimal? price) => DocumentFormat.Price(price, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A day with its weekday (<c>Mo, 02.11.2026</c>).</summary>
    public static string DayLong(DateOnly day) => day.ToString("ddd", DocumentFormat.Culture(Language)) + ", " + Day(day);

    /// <summary>From the first to the last day; one day alone only once.</summary>
    public static string Span(DateOnly from, DateOnly to) => from == to ? Day(from) : Day(from) + " \u2013 " + Day(to);

    /// <summary>How many of a unit; nothing for one.</summary>
    public static string? Times(int quantity) => quantity == 1 ? null : quantity.ToString(DocumentFormat.Culture(Language)) + "\u00a0\u00d7";

    /// <summary>Where a contract stands, and its pill: one with something late says so.</summary>
    public static (string Label, string Css) Status(RentalContractDto contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var label = Text.T("rental.Status." + contract.Status);
        return contract.IsLate
            ? (label + " \u00b7 " + Text.T("rental.Late"), DocumentFormat.Pill(DocumentTone.Danger))
            : (label, DocumentFormat.Pill(contract.Status switch
            {
                RentalStatus.Reserved => DocumentTone.Info,
                RentalStatus.Out => DocumentTone.Info,
                RentalStatus.Returned => DocumentTone.Warning,
                RentalStatus.Closed => DocumentTone.Success,
                _ => DocumentTone.Neutral,
            }));
    }

    /// <summary>Where a line stands, and its pill; null while nothing happened to it.</summary>
    public static (string Label, string Css)? Line(RentalLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line switch
        {
            { ReturnState: RentalReturnState.Damaged } => (State(line), DocumentFormat.Pill(DocumentTone.Warning)),
            { ReturnState: RentalReturnState.Missing } => (State(line), DocumentFormat.Pill(DocumentTone.Danger)),
            { ReturnedOn: { } } => (Text.T("rental.Line.Back"), DocumentFormat.Pill(DocumentTone.Success)),
            { IsLate: true } => (Text.T("rental.Late"), DocumentFormat.Pill(DocumentTone.Danger)),
            { HandedOutOn: { } } => (Text.T("rental.Line.Out"), DocumentFormat.Pill(DocumentTone.Info)),
            _ => null,
        };
    }

    private static string State(RentalLineDto line) =>
        Text.T("rental.State." + line.ReturnState) + (line.Quantity == 1 ? string.Empty : " \u00b7 " + Text.T("rental.Of", line.AffectedQuantity, line.Quantity));

    /// <summary>Whether nobody can rent a unit: it is blocked, or all of its pieces are out of service.</summary>
    public static bool IsBlocked(bool isAvailable, int outOfService, int quantity) => !isAvailable || outOfService >= quantity;

    /// <summary>How many pieces of a unit are free, and its pill.</summary>
    public static (string Label, string Css) Free(RentalUnitDto unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return unit switch
        {
            _ when IsBlocked(unit.IsAvailable, unit.OutOfService, unit.Quantity) => (Text.T("rental.Unit.Blocked"), DocumentFormat.Pill(DocumentTone.Danger)),
            { FreeToday: 0 } => (Text.T("rental.Unit.Taken"), DocumentFormat.Pill(DocumentTone.Neutral)),
            { Quantity: 1 } => (Text.T("rental.Unit.Free"), DocumentFormat.Pill(DocumentTone.Success)),
            _ => (Text.T("rental.Unit.Free.Of", unit.FreeToday, unit.Quantity), DocumentFormat.Pill(DocumentTone.Success)),
        };
    }

    /// <summary>The page of a contract.</summary>
    public static string Contract(Guid id) => Page("Details", id);

    /// <summary>The form of a contract.</summary>
    public static string EditContract(Guid id) => Page("Edit", id);

    /// <summary>The form of a new contract, for a customer.</summary>
    public static string NewContract(Guid? contact = null) => RentalModule.ContractPages + "/Edit" + (contact is { } c ? "?contact=" + c.ToString("D") : string.Empty);

    /// <summary>The page of a line of a contract; of a new one without <paramref name="line"/>.</summary>
    public static string LinePage(Guid contract, Guid? line = null) => Page("Line", contract) + (line is { } l ? "&line=" + l.ToString("D") : string.Empty);

    /// <summary>The page of a new line that starts with the days that were agreed: the lines before it may have fewer.</summary>
    public static string NextLine(Guid contract, DateOnly from, DateOnly to) => LinePage(contract) + "&from=" + DocumentFormat.Iso(from) + "&to=" + DocumentFormat.Iso(to);

    /// <summary>The page that hands out.</summary>
    public static string HandOut(Guid id) => Page("HandOut", id);

    /// <summary>The page that takes back.</summary>
    public static string Return(Guid id) => Page("Return", id);

    /// <summary>The page that bills, up to a day somebody chose.</summary>
    public static string Bill(Guid id, DateOnly? until = null) => Page("Bill", id) + (until is { } day ? "&until=" + DocumentFormat.Iso(day) : string.Empty);

    /// <summary>The page that gives a contract up.</summary>
    public static string Cancel(Guid id) => Page("Cancel", id);

    /// <summary>The page that books money of the deposit.</summary>
    public static string Deposit(Guid contract, RentalDepositKind kind) => Page("Deposit", contract) + "&kind=" + kind;

    /// <summary>The page of an entry of the deposit.</summary>
    public static string Deposit(Guid contract, Guid entry) => Page("Deposit", contract) + "&entry=" + entry.ToString("D");

    private static string Page(string name, Guid contract) => RentalModule.ContractPages + "/" + name + "?id=" + contract.ToString("D");

    /// <summary>The page of a unit.</summary>
    public static string Unit(Guid id) => RentalModule.UnitPages + "/Details?id=" + id.ToString("D");

    /// <summary>The form of a unit; of a new one without <paramref name="id"/>.</summary>
    public static string EditUnit(Guid? id = null) => RentalModule.UnitPages + "/Edit" + (id is { } u ? "?id=" + u.ToString("D") : string.Empty);

    /// <summary>The page of an invoice or its draft.</summary>
    public static string Invoice(Guid id) => "/Open/invoicing.invoice/" + id.ToString("D");
}
