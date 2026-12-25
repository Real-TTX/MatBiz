using System.Globalization;
using System.Text;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;

namespace MatBiz.Bank.Business;

/// <summary>
/// The bank of "Klangwerk": one statement file of the business account. One transfer names its invoice and is assigned by itself, one has only the right amount, the rent is
/// set aside, the rest waits.
/// </summary>
internal sealed class BankDemo(ModuleSwitchService modules, BankAccountService accounts, StatementImportService imports, MatchingService matching, IReceivablesReader receivables) : IDemoData
{
    /// <summary>After the supplier invoices (265).</summary>
    public int Order => 270;

    public string Key => "bank";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await modules.EnableAsync(ModuleIds.Bank, withRequirements: true, ct);
        if ((await accounts.ListAsync(ct)).FirstOrDefault() is not { } account || account.LastBooking is not null)
        {
            return;
        }

        var today = context.Today;
        var kept = new[] { "due", "mockup" }.Select(n => context.FindAppId("invoicing.invoice." + n)).ToHashSet();
        var open = (await receivables.OpenAsync(ct: ct)).Where(i => i.Open > 0m && i.Currency == account.Currency).ToList();
        var lines = new List<string> { "Buchungstag;Valutadatum;Beguenstigter/Zahlungspflichtiger;Kontonummer/IBAN;Verwendungszweck;Betrag;Waehrung" };
        void Add(int ago, string name, string iban, string purpose, decimal amount)
        {
            var day = today.AddDays(-ago).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            lines.Add(string.Join(';', day, day, name, iban, purpose, amount.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ','), account.Currency));
        }

        // the newest invoice the other parts of the demo do not need
        if (open.Where(i => !kept.Contains(i.DocumentAppId) && i.Paid == 0m && i.DocumentDate < today).OrderByDescending(i => i.DocumentDate).ThenByDescending(i => i.DocumentNumber, StringComparer.Ordinal).FirstOrDefault() is { } paid)
        {
            Add(1, paid.ContactName ?? "Kunde", "DE02500105170137075030", "Rechnung " + paid.DocumentNumber, paid.Open);
        }

        if (open.Find(i => i.DocumentAppId == context.FindAppId("invoicing.invoice.mockup")) is { } guess)
        {
            Add(1, "HB Betriebsgesellschaft mbH", "DE75512108001245126199", "Lieferung Lobby", guess.Open);
        }

        const string rent = "Miete Speicherstrasse 12";
        Add(2, "Kontor Immobilien GmbH", "DE89370400440532013000", rent, -2380m);
        Add(3, "Kartenabrechnung", string.Empty, "Terminal 4711 Umsatz Vortag", 412.60m);
        Add(5, "Hamburger Sparkasse", string.Empty, "Entgelt Kontofuehrung", -14.90m);

        var file = Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\r\n");
        await imports.ImportAsync(account.Id, file, "umsaetze-klangwerk.csv", ct: ct);
        foreach (var movement in await matching.SearchAsync(rent, 5, ct))
        {
            await matching.IgnoreAsync(movement.Id, "Miete, kein Beleg im System", ct);
        }
    }
}
