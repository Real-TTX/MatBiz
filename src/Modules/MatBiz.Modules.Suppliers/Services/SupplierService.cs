using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Services;

/// <summary>What a person or the API sends to create or change a supplier.</summary>
public sealed record SupplierInput
{
    public SupplierStatus Status { get; init; } = SupplierStatus.Active;

    public string Name { get; init; } = "";

    public string? ContactName { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? VatId { get; init; }

    public string? CustomerAccount { get; init; }

    public int? PaymentTermDays { get; init; }

    /// <summary>Only taken when the status is "Blocked".</summary>
    public string? BlockReason { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The same company in the CRM (its id) and its name; a supplier that is also a customer is one company.</summary>
    public long? CompanyId { get; init; }

    public string? CompanyName { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>A purchase price of a supplier for one article.</summary>
public sealed record PriceInput
{
    public long ProductId { get; init; }

    public string? SupplierSku { get; init; }

    public decimal? Price { get; init; }

    public decimal? MinQuantity { get; init; }

    public int? LeadTimeDays { get; init; }

    public bool IsPreferred { get; init; }
}

/// <summary>The payload of the supplier events (version 1). Adding a field is compatible; renaming or removing one needs version 2.</summary>
public sealed record SupplierEventPayload(long Id, string Number, string Name, string Status, string? Email, string? City, string? Country, int PaymentTermDays,
    string? Street = null, string? PostalCode = null, string? CustomerAccount = null, string? ContactName = null, long? CompanyId = null,
    System.Text.Json.JsonElement? CustomFields = null);

/// <summary>The payload of <c>suppliers.price.changed</c> (version 1); <c>Price</c> is null when the price was removed.</summary>
public sealed record PriceEventPayload(long SupplierId, string SupplierNumber, long ProductId, string? ProductNumber, decimal? Price, decimal MinQuantity, bool IsPreferred,
    string? SupplierSku = null, int? LeadTimeDays = null);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of suppliers, for the pages and the REST API alike: checks, numbering, purchase prices per article (one preferred supplier per
/// article), the events. Everything happens in the active tenant.
/// </summary>
public sealed partial class SupplierService(SuppliersDbContext db, ISettings settings, ICustomFields customFields)
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryPattern();

    public string DefaultCountry => settings.Get(SuppliersModule.ModuleId, SuppliersModule.Settings.DefaultCountry) ?? "DE";

    public int DefaultPaymentTermDays => settings.GetInt(SuppliersModule.ModuleId, SuppliersModule.Settings.DefaultPaymentTermDays, 30);

    public IQueryable<Supplier> Query() => db.Supplier.AsNoTracking();

    public Task<Supplier?> FindAsync(long id, CancellationToken ct = default) => db.Supplier.FirstOrDefaultAsync(s => s.Id == id, ct);

    /// <summary>The prices of a supplier with the articles they are for (from the read model), by article number.</summary>
    public async Task<List<(SupplierPrice Price, ProductRef? Product)>> PricesAsync(long supplierId, CancellationToken ct = default)
    {
        var prices = await db.SupplierPrice.AsNoTracking().Where(p => p.SupplierId == supplierId).ToListAsync(ct);
        var products = await ProductsAsync(prices.Select(p => p.ProductId), ct);
        return [.. prices.Select(p => (p, products.GetValueOrDefault(p.ProductId))).OrderBy(x => x.Item2?.Number ?? "~").ThenBy(x => x.p.Id)];
    }

    /// <summary>Who supplies an article, cheapest first.</summary>
    public async Task<List<(SupplierPrice Price, Supplier Supplier)>> SourcesAsync(long productId, CancellationToken ct = default)
    {
        var rows = await db.SupplierPrice.AsNoTracking().Include(p => p.Supplier).Where(p => p.ProductId == productId).OrderBy(p => p.Price).ToListAsync(ct);
        return [.. rows.Select(p => (p, p.Supplier!))];
    }

    public async Task<Dictionary<long, ProductRef>> ProductsAsync(IEnumerable<long> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        return await db.ProductRef.AsNoTracking().Where(p => list.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId, ct);
    }

    /// <summary>The articles that can get a price: known from the events, not deleted, not discontinued.</summary>
    public Task<List<ProductRef>> OrderableProductsAsync(CancellationToken ct = default)
        => db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted && p.Status != "Discontinued").OrderBy(p => p.Name).ToListAsync(ct);

    public Dictionary<string, string> Validate(SupplierInput input)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors[nameof(SupplierInput.Name)] = "Bitte gib einen Namen ein.";
        }
        else if (input.Name.Trim().Length > 200)
        {
            errors[nameof(SupplierInput.Name)] = "Der Name ist zu lang (höchstens 200 Zeichen).";
        }

        if (!string.IsNullOrWhiteSpace(input.Email) && !EmailPattern().IsMatch(input.Email.Trim()))
        {
            errors[nameof(SupplierInput.Email)] = "Das ist keine gültige E-Mail-Adresse.";
        }

        if (!string.IsNullOrWhiteSpace(input.Website)
            && !(Uri.TryCreate(Normalize.Website(input.Website), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
        {
            errors[nameof(SupplierInput.Website)] = "Das ist keine gültige Webadresse.";
        }

        if (!string.IsNullOrWhiteSpace(input.Country) && !CountryPattern().IsMatch(input.Country.Trim().ToUpperInvariant()))
        {
            errors[nameof(SupplierInput.Country)] = "Bitte den Ländercode mit zwei Buchstaben (DE, AT, CH …).";
        }

        if (input.PaymentTermDays is < 0 or > 365)
        {
            errors[nameof(SupplierInput.PaymentTermDays)] = "Das Zahlungsziel liegt zwischen 0 und 365 Tagen.";
        }

        if (input.Status == SupplierStatus.Blocked && string.IsNullOrWhiteSpace(input.BlockReason))
        {
            errors[nameof(SupplierInput.BlockReason)] = "Bitte gib an, warum der Lieferant gesperrt ist.";
        }

        return errors;
    }

    public async Task<ChangeResult<Supplier>> CreateAsync(SupplierInput input, CancellationToken ct = default)
    {
        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return ChangeResult<Supplier>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(SuppliersModule.Records.Supplier, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Supplier>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        var supplier = new Supplier { Number = await NextNumberAsync(ct), CustomValues = custom.Json };
        Apply(supplier, input);
        supplier.Country ??= DefaultCountry;

        // The id is known only after the insert: the supplier and its event are one transaction.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Supplier.Add(supplier);
        await db.SaveChangesAsync(ct);
        db.Publish(SuppliersModule.Events.SupplierCreated, 1, Payload(supplier));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Supplier>.Ok(supplier);
    }

    public async Task<ChangeResult<Supplier>> UpdateAsync(long id, SupplierInput input, CancellationToken ct = default)
    {
        var supplier = await db.Supplier.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null)
        {
            return ChangeResult<Supplier>.Fail(string.Empty, "Den Lieferanten gibt es nicht (mehr).");
        }

        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return ChangeResult<Supplier>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(SuppliersModule.Records.Supplier, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), supplier.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Supplier>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        supplier.CustomValues = custom.Json;
        Apply(supplier, input);
        db.Publish(SuppliersModule.Events.SupplierUpdated, 1, Payload(supplier));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Supplier>.Ok(supplier);
    }

    /// <summary>Deletes softly; its prices go with it.</summary>
    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var supplier = await db.Supplier.Include(s => s.Prices).FirstOrDefaultAsync(s => s.Id == id, ct);
        if (supplier is null)
        {
            return false;
        }

        db.SupplierPrice.RemoveRange(supplier.Prices);
        db.Supplier.Remove(supplier);
        db.Publish(SuppliersModule.Events.SupplierDeleted, 1, Payload(supplier));
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ prices

    public Task<SupplierPrice?> FindPriceAsync(long priceId, CancellationToken ct = default) => db.SupplierPrice.FirstOrDefaultAsync(p => p.Id == priceId, ct);

    /// <summary>Creates (<paramref name="priceId"/> null) or changes a price. A preferred price makes the other suppliers of the article not preferred.</summary>
    public async Task<ChangeResult<SupplierPrice>> SavePriceAsync(long supplierId, long? priceId, PriceInput input, CancellationToken ct = default)
    {
        var supplier = await db.Supplier.FirstOrDefaultAsync(s => s.Id == supplierId, ct);
        if (supplier is null)
        {
            return ChangeResult<SupplierPrice>.Fail(string.Empty, "Den Lieferanten gibt es nicht (mehr).");
        }

        var price = priceId is { } existing ? await db.SupplierPrice.FirstOrDefaultAsync(p => p.Id == existing && p.SupplierId == supplierId, ct) : new SupplierPrice { SupplierId = supplierId };
        if (price is null)
        {
            return ChangeResult<SupplierPrice>.Fail(string.Empty, "Den Preis gibt es nicht (mehr).");
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == input.ProductId && !p.IsDeleted, ct);
        if (product is null)
        {
            errors[nameof(PriceInput.ProductId)] = "Bitte wähle einen Artikel.";
        }
        else if (await db.SupplierPrice.AnyAsync(p => p.SupplierId == supplierId && p.ProductId == input.ProductId && p.Id != price.Id, ct))
        {
            errors[nameof(PriceInput.ProductId)] = "Für diesen Artikel hat der Lieferant schon einen Preis.";
        }

        if (input.Price is null or < 0)
        {
            errors[nameof(PriceInput.Price)] = "Bitte gib einen Preis ab 0 ein.";
        }

        if (input.MinQuantity is <= 0)
        {
            errors[nameof(PriceInput.MinQuantity)] = "Die Mindestmenge ist größer als 0.";
        }

        if (input.LeadTimeDays is < 0 or > 365)
        {
            errors[nameof(PriceInput.LeadTimeDays)] = "Die Lieferzeit liegt zwischen 0 und 365 Tagen.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<SupplierPrice>.Fail(errors);
        }

        price.ProductId = input.ProductId;
        price.SupplierSku = Normalize.Text(input.SupplierSku);
        price.Price = input.Price!.Value;
        price.MinQuantity = input.MinQuantity ?? 1m;
        price.LeadTimeDays = input.LeadTimeDays;
        price.IsPreferred = input.IsPreferred;
        if (price.IsPreferred)
        {
            var others = await db.SupplierPrice.Where(p => p.ProductId == input.ProductId && p.IsPreferred && p.Id != price.Id).ToListAsync(ct);
            others.ForEach(p => p.IsPreferred = false);
        }

        if (priceId is null)
        {
            db.SupplierPrice.Add(price);
        }

        db.Publish(SuppliersModule.Events.PriceChanged, 1, new PriceEventPayload(supplier.Id, supplier.Number, price.ProductId, product!.Number, price.Price, price.MinQuantity, price.IsPreferred, price.SupplierSku, price.LeadTimeDays));
        await db.SaveChangesAsync(ct);
        return ChangeResult<SupplierPrice>.Ok(price);
    }

    public async Task<bool> DeletePriceAsync(long supplierId, long priceId, CancellationToken ct = default)
    {
        var price = await db.SupplierPrice.Include(p => p.Supplier).FirstOrDefaultAsync(p => p.Id == priceId && p.SupplierId == supplierId, ct);
        if (price is null)
        {
            return false;
        }

        var product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == price.ProductId, ct);
        db.SupplierPrice.Remove(price);
        db.Publish(SuppliersModule.Events.PriceChanged, 1, new PriceEventPayload(supplierId, price.Supplier!.Number, price.ProductId, product?.Number, null, price.MinQuantity, false));
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>The suppliers as CSV (semicolon, UTF-8 with BOM); cells that start with = + - @ are made harmless.</summary>
    public static string ToCsv(IEnumerable<Supplier> suppliers)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Nummer;Status;Name;Ansprechpartner;E-Mail;Telefon;Straße;PLZ;Ort;Land;USt-IdNr.;Unsere Kundennummer;Zahlungsziel (Tage);Schlagwörter");
        foreach (var s in suppliers)
        {
            string[] cells =
            [
                s.Number, Labels.Of(s.Status), s.Name, s.ContactName ?? "", s.Email ?? "", s.Phone ?? "", s.Street ?? "", s.PostalCode ?? "", s.City ?? "",
                s.Country ?? "", s.VatId ?? "", s.CustomerAccount ?? "", s.PaymentTermDays.ToString(CultureInfo.InvariantCulture), string.Join(", ", s.Tags),
            ];
            sb.AppendLine(string.Join(';', cells.Select(Cell)));
        }

        return sb.ToString();

        static string Cell(string value)
        {
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
            {
                value = "'" + value;
            }

            return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        }
    }

    public static SupplierEventPayload Payload(Supplier s)
        => new(s.Id, s.Number, s.Name, s.Status.ToString(), s.Email, s.City, s.Country, s.PaymentTermDays, s.Street, s.PostalCode, s.CustomerAccount, s.ContactName, s.CompanyId,
            CustomFieldPost.Element(s.CustomValues));

    private void Apply(Supplier supplier, SupplierInput input)
    {
        supplier.Status = input.Status;
        supplier.Name = input.Name.Trim();
        supplier.ContactName = Normalize.Text(input.ContactName);
        supplier.Email = Normalize.Text(input.Email)?.ToLowerInvariant();
        supplier.Phone = Normalize.Text(input.Phone);
        supplier.Website = string.IsNullOrWhiteSpace(input.Website) ? null : Normalize.Website(input.Website);
        supplier.Street = Normalize.Text(input.Street);
        supplier.PostalCode = Normalize.Text(input.PostalCode);
        supplier.City = Normalize.Text(input.City);
        supplier.Country = Normalize.Text(input.Country)?.ToUpperInvariant();
        supplier.VatId = Normalize.Text(input.VatId)?.ToUpperInvariant();
        supplier.CustomerAccount = Normalize.Text(input.CustomerAccount);
        supplier.PaymentTermDays = input.PaymentTermDays ?? DefaultPaymentTermDays;

        // Dependent field: a reason only while blocked.
        supplier.BlockReason = input.Status == SupplierStatus.Blocked ? Normalize.Text(input.BlockReason) : null;
        supplier.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
        supplier.Remarks = Normalize.Text(input.Remarks);
        supplier.CompanyId = input.CompanyId;
        supplier.CompanyName = input.CompanyId is null ? null : string.IsNullOrWhiteSpace(input.CompanyName) ? supplier.CompanyName : input.CompanyName.Trim() is { Length: > 200 } n ? n[..200] : input.CompanyName.Trim();
    }

    /// <summary>The next supplier number of the tenant: prefix and running number, taken with one atomic statement.</summary>
    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO suppliers."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'supplier', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE suppliers."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'supplier'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        var prefix = settings.Get(SuppliersModule.ModuleId, SuppliersModule.Settings.NumberPrefix) ?? "L-";
        var digits = Math.Clamp(settings.GetInt(SuppliersModule.ModuleId, SuppliersModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

/// <summary>Trims what people type; empty becomes null.</summary>
public static class Normalize
{
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>"example.com" becomes "https://example.com".</summary>
    public static string Website(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? trimmed : "https://" + trimmed;
    }
}

/// <summary>The German words for the enums of the module.</summary>
public static class Labels
{
    public static string Of(SupplierStatus status) => status switch
    {
        SupplierStatus.Active => "Aktiv",
        SupplierStatus.Blocked => "Gesperrt",
        _ => "Inaktiv",
    };

    public static string Tone(SupplierStatus status) => status switch
    {
        SupplierStatus.Active => "ok",
        SupplierStatus.Blocked => "error",
        _ => "plain",
    };
}
