using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;

namespace MatBiz.Tests.Platform;

/// <summary>The DATEV booking batch (EXTF 700): header, one booking per invoice and VAT rate, credit notes the other way, margin scheme on its own account.</summary>
public sealed class DatevExportTests
{
    private static readonly DatevAccounts Accounts = new("1234567", "12345", 1, 4, "10000", "8400", "8300", "8100", "8200");

    private static Invoice Invoice(string number, InvoiceKind kind, params InvoiceLine[] lines)
        => new() { Number = number, Kind = kind, Status = InvoiceStatus.Issued, CustomerName = "Klangfreund; Bremen", InvoiceDate = new DateOnly(2026, 10, 30), Lines = [.. lines] };

    private static InvoiceLine Line(decimal net, decimal rate, bool margin = false) => new() { NetAmount = net, VatRate = rate, MarginScheme = margin };

    [Fact]
    public void Each_rate_of_an_invoice_is_one_booking_from_the_debtor_to_the_revenue_account()
    {
        var invoices = new[]
        {
            Invoice("RE-00001", InvoiceKind.Invoice, Line(100m, 19m), Line(10m, 7m), Line(449m, 0m, margin: true)),
            Invoice("GS-00001", InvoiceKind.CreditNote, Line(-100m, 19m)),
        };
        invoices[1].CancelsNumber = "RE-00001";

        var text = DatevExport.Build(invoices, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Accounts, new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            out var bookings);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(4, bookings);
        Assert.StartsWith("\"EXTF\";700;21;\"Buchungsstapel\";13;20261101080000000;;\"MB\";\"MatBiz\";\"\";1234567;12345;20260101;4;20261001;20261031;", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;", lines[1], StringComparison.Ordinal);
        Assert.Equal("119,00;\"S\";\"EUR\";;;;10000;8400;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[2]);
        Assert.Equal("10,70;\"S\";\"EUR\";;;;10000;8300;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[3]);
        Assert.Equal("449,00;\"S\";\"EUR\";;;;10000;8200;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[4]);
        Assert.Equal("119,00;\"H\";\"EUR\";;;;10000;8400;\"\";3010;\"GS-00001\";\"RE-00001\";;\"Klangfreund, Bremen\"", lines[5]);
    }

    [Fact]
    public void The_fiscal_year_starts_in_the_month_of_the_settings()
    {
        var text = DatevExport.Build([], new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), Accounts with { FiscalYearStartMonth = 7 }, DateTime.UtcNow, out var bookings);
        Assert.Equal(0, bookings);
        Assert.Contains(";20250701;4;20260301;20260331;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Spreadsheet_yes_and_no()
    {
        Assert.True(ImportValue.TryBool("Ja", out var yes) && yes == true);
        Assert.True(ImportValue.TryBool("x", out var x) && x == true);
        Assert.True(ImportValue.TryBool("nein", out var no) && no == false);
        Assert.True(ImportValue.TryBool("", out var empty) && empty is null);
        Assert.False(ImportValue.TryBool("vielleicht", out _));
    }
}
