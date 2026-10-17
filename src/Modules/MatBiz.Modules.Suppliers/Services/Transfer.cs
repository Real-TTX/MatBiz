using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Services;

/// <summary>Suppliers from a CSV file: one new supplier per row, with the checks of the page (a blocked supplier needs a reason).</summary>
public sealed class SupplierImport(SupplierService suppliers) : IImportTarget
{
    public string Type => "suppliers.suppliers";

    public string Label => "Lieferanten";

    public string ModuleId => SuppliersModule.ModuleId;

    public string Permission => SuppliersModule.Permissions.Write;

    public IReadOnlyList<ImportField> Fields { get; } =
    [
        new("name", "Name", Required: true, Aliases: ["Firma", "Lieferant", "Firmenname"]),
        new("status", "Status", Hint: ImportValue.Choices<SupplierStatus>(Labels.Of)),
        new("blockReason", "Grund der Sperre", Hint: "nur bei Status „Gesperrt“"),
        new("contactName", "Ansprechpartner", Aliases: ["Kontakt"]),
        new("email", "E-Mail", Aliases: ["Mail", "E-Mail-Adresse"]),
        new("phone", "Telefon", Aliases: ["Tel", "Telefonnummer"]),
        new("website", "Webseite", Aliases: ["Web", "Homepage"]),
        new("street", "Straße", Aliases: ["Strasse", "Anschrift"]),
        new("postalCode", "PLZ", Aliases: ["Postleitzahl"]),
        new("city", "Ort", Aliases: ["Stadt"]),
        new("country", "Land", Hint: "Ländercode, z. B. DE"),
        new("vatId", "USt-IdNr.", Aliases: ["UStId", "USt-ID"]),
        new("customerAccount", "Unsere Kundennummer", Aliases: ["Kundennummer"]),
        new("paymentTermDays", "Zahlungsziel (Tage)", Aliases: ["Zahlungsziel"]),
        new("tags", "Schlagwörter", Aliases: ["Tags"]),
        new("remarks", "Bemerkungen", Aliases: ["Notiz"]),
    ];

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        if (Read(row, out var input) is { } failure)
        {
            return Task.FromResult(failure);
        }

        var errors = suppliers.Validate(input!);
        return Task.FromResult(errors.Count == 0 ? ImportRowResult.Ok() : ImportRowResult.Fail(Camel(errors)));
    }

    public async Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        if (Read(row, out var input) is { } failure)
        {
            return failure;
        }

        var result = await suppliers.CreateAsync(input!, ct);
        return result.Succeeded ? ImportRowResult.Ok(result.Value!.Id) : ImportRowResult.Fail(Camel(result.Errors));
    }

    private static ImportRowResult? Read(IReadOnlyDictionary<string, string?> row, out SupplierInput? input)
    {
        input = null;
        if (!ImportValue.TryEnum<SupplierStatus>(ImportValue.Text(row, "status"), Labels.Of, out var status))
        {
            return ImportRowResult.Fail("status", "Unbekannter Status. Möglich: " + ImportValue.Choices<SupplierStatus>(Labels.Of) + ".");
        }

        if (!ImportValue.TryInt(ImportValue.Text(row, "paymentTermDays"), out var days))
        {
            return ImportRowResult.Fail("paymentTermDays", "Das ist keine ganze Zahl.");
        }

        input = new SupplierInput
        {
            Name = ImportValue.Text(row, "name") ?? string.Empty,
            Status = status ?? SupplierStatus.Active,
            BlockReason = ImportValue.Text(row, "blockReason"),
            ContactName = ImportValue.Text(row, "contactName"),
            Email = ImportValue.Text(row, "email"),
            Phone = ImportValue.Text(row, "phone"),
            Website = ImportValue.Text(row, "website"),
            Street = ImportValue.Text(row, "street"),
            PostalCode = ImportValue.Text(row, "postalCode"),
            City = ImportValue.Text(row, "city"),
            Country = ImportValue.Text(row, "country"),
            VatId = ImportValue.Text(row, "vatId"),
            CustomerAccount = ImportValue.Text(row, "customerAccount"),
            PaymentTermDays = days,
            Tags = ImportValue.List(ImportValue.Text(row, "tags")),
            Remarks = ImportValue.Text(row, "remarks"),
        };
        return null;
    }

    private static Dictionary<string, string> Camel(IReadOnlyDictionary<string, string> errors)
        => errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => e.Value);
}

/// <summary>All suppliers of the tenant as a table (without prices and block reasons).</summary>
public sealed class SupplierExport(SuppliersDbContext db) : IExportSource
{
    public string Type => "suppliers.suppliers";

    public string Label => "Lieferanten";

    public string ModuleId => SuppliersModule.ModuleId;

    public string Permission => SuppliersModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } =
        ["Nummer", "Status", "Name", "Ansprechpartner", "E-Mail", "Telefon", "Webseite", "Straße", "PLZ", "Ort", "Land", "USt-IdNr.", "Unsere Kundennummer", "Zahlungsziel (Tage)", "Schlagwörter"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var s in db.Supplier.AsNoTracking().OrderBy(s => s.Number).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [s.Number, Labels.Of(s.Status), s.Name, s.ContactName, s.Email, s.Phone, s.Website, s.Street, s.PostalCode, s.City, s.Country, s.VatId,
                s.CustomerAccount, s.PaymentTermDays.ToString(CultureInfo.InvariantCulture), string.Join(", ", s.Tags)];
        }
    }
}
