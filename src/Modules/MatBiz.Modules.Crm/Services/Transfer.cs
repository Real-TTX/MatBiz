using System.Runtime.CompilerServices;
using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Services;

/// <summary>Customers from a CSV file: one new customer per row, with the same checks as the page (the number comes from MatBiz).</summary>
public sealed class CustomerImport(CustomerService customers) : IImportTarget
{
    public string Type => "crm.customers";

    public string Label => "Kunden";

    public string ModuleId => CrmModule.ModuleId;

    public string Permission => CrmModule.Permissions.Write;

    public IReadOnlyList<ImportField> Fields { get; } =
    [
        new("name", "Name", Required: true, Aliases: ["Firma", "Kunde", "Firmenname"]),
        new("kind", "Art", Hint: ImportValue.Choices<CustomerKind>(Labels.Of)),
        new("status", "Status", Hint: ImportValue.Choices<CustomerStatus>(Labels.Of)),
        new("email", "E-Mail", Aliases: ["Mail", "E-Mail-Adresse"]),
        new("phone", "Telefon", Aliases: ["Tel", "Telefonnummer"]),
        new("website", "Webseite", Aliases: ["Web", "Homepage"]),
        new("street", "Straße", Aliases: ["Strasse", "Anschrift"]),
        new("postalCode", "PLZ", Aliases: ["Postleitzahl"]),
        new("city", "Ort", Aliases: ["Stadt"]),
        new("country", "Land", Hint: "Ländercode, z. B. DE"),
        new("vatId", "USt-IdNr.", Aliases: ["UStId", "USt-ID"]),
        new("creditLimit", "Kreditlimit"),
        new("tags", "Schlagwörter", Aliases: ["Tags"]),
        new("remarks", "Bemerkungen", Aliases: ["Notiz"]),
    ];

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        if (Read(row, out var input) is { } failure)
        {
            return Task.FromResult(failure);
        }

        var errors = customers.Validate(input!);
        return Task.FromResult(errors.Count == 0 ? ImportRowResult.Ok() : ImportRowResult.Fail(Camel(errors)));
    }

    public async Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        if (Read(row, out var input) is { } failure)
        {
            return failure;
        }

        var result = await customers.CreateAsync(input!, ct);
        return result.Succeeded ? ImportRowResult.Ok(result.Value!.Id) : ImportRowResult.Fail(Camel(result.Errors));
    }

    private static ImportRowResult? Read(IReadOnlyDictionary<string, string?> row, out CustomerInput? input)
    {
        input = null;
        if (!ImportValue.TryEnum<CustomerKind>(ImportValue.Text(row, "kind"), Labels.Of, out var kind))
        {
            return ImportRowResult.Fail("kind", "Unbekannte Art. Möglich: " + ImportValue.Choices<CustomerKind>(Labels.Of) + ".");
        }

        if (!ImportValue.TryEnum<CustomerStatus>(ImportValue.Text(row, "status"), Labels.Of, out var status))
        {
            return ImportRowResult.Fail("status", "Unbekannter Status. Möglich: " + ImportValue.Choices<CustomerStatus>(Labels.Of) + ".");
        }

        if (!ImportValue.TryDecimal(ImportValue.Text(row, "creditLimit"), out var limit))
        {
            return ImportRowResult.Fail("creditLimit", "Das ist keine Zahl.");
        }

        input = new CustomerInput
        {
            Name = ImportValue.Text(row, "name") ?? string.Empty,
            Kind = kind ?? CustomerKind.Company,
            Status = status ?? CustomerStatus.Active,
            Email = ImportValue.Text(row, "email"),
            Phone = ImportValue.Text(row, "phone"),
            Website = ImportValue.Text(row, "website"),
            Street = ImportValue.Text(row, "street"),
            PostalCode = ImportValue.Text(row, "postalCode"),
            City = ImportValue.Text(row, "city"),
            Country = ImportValue.Text(row, "country"),
            VatId = ImportValue.Text(row, "vatId"),
            CreditLimit = limit,
            Tags = ImportValue.List(ImportValue.Text(row, "tags")),
            Remarks = ImportValue.Text(row, "remarks"),
        };
        return null;
    }

    /// <summary>The field names of the input (Name, VatId) as the names of the import (name, vatId).</summary>
    private static Dictionary<string, string> Camel(IReadOnlyDictionary<string, string> errors)
        => errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => e.Value);
}

/// <summary>All customers of the tenant as a table.</summary>
public sealed class CustomerExport(CrmDbContext db) : IExportSource
{
    public string Type => "crm.customers";

    public string Label => "Kunden";

    public string ModuleId => CrmModule.ModuleId;

    public string Permission => CrmModule.Permissions.Export;

    public IReadOnlyList<string> Columns { get; } =
        ["Nummer", "Art", "Status", "Name", "E-Mail", "Telefon", "Webseite", "Straße", "PLZ", "Ort", "Land", "USt-IdNr.", "Kreditlimit", "Schlagwörter"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var c in db.Customer.AsNoTracking().OrderBy(c => c.Number).AsAsyncEnumerable().WithCancellation(ct))
        {
            yield return [c.Number, Labels.Of(c.Kind), Labels.Of(c.Status), c.Name, c.Email, c.Phone, c.Website, c.Street, c.PostalCode, c.City, c.Country, c.VatId,
                c.CreditLimit?.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("de-DE")), string.Join(", ", c.Tags)];
        }
    }
}
