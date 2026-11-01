using System.Globalization;
using MatBiz.Modules.Sales.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Sales.Services;

/// <summary>The head of a document as a person or the API sends it.</summary>
public sealed record DocumentInput
{
    public long CustomerId { get; init; }

    public DateOnly? DocumentDate { get; init; }

    public DateOnly? ValidUntil { get; init; }

    public DateOnly? DeliveryDate { get; init; }

    public string? CustomerReference { get; init; }

    public string? Introduction { get; init; }

    public string? Terms { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The contact person ("z. Hd."): one of the customer's contacts by name; empty removes it; left out, it stays.</summary>
    public string? ContactName { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>A line as a person or the API sends it. With an article, what is left out comes from the article (text, unit, price, VAT).</summary>
public sealed record LineInput
{
    public long? ProductId { get; init; }

    public string? Description { get; init; }

    public decimal? Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal? UnitPrice { get; init; }

    public decimal? DiscountPercent { get; init; }

    public decimal? VatRate { get; init; }
}

/// <summary>An article line of a document in the events (free lines without an article are left out).</summary>
public sealed record SalesItem(long ProductId, string? ProductNumber, decimal Quantity, string Unit,
    string? Description = null, decimal? UnitPrice = null, decimal? DiscountPercent = null, decimal? VatRate = null, bool MarginScheme = false);

/// <summary>Every line of a document in the events, free lines too (for invoicing).</summary>
public sealed record SalesLineItem(int Position, long? ProductId, string? ProductNumber, string Description, decimal Quantity, string Unit, decimal UnitPrice,
    decimal DiscountPercent, decimal VatRate, decimal NetAmount, bool MarginScheme = false);

/// <summary>The payload of the sales events (version 1); <c>Items</c> are the article lines (added later, compatible).</summary>
public sealed record SalesEventPayload(long Id, string Kind, string Number, string Status, long CustomerId, string CustomerNumber, string CustomerName,
    decimal NetTotal, decimal VatTotal, decimal GrossTotal, string Currency, long? SourceId, IReadOnlyList<SalesItem>? Items = null,
    IReadOnlyList<SalesLineItem>? Lines = null, string? CustomerReference = null);

/// <summary>The VAT of one rate on a document: the net sum of its lines and the tax on it.</summary>
public sealed record VatGroup(decimal Rate, decimal Net, decimal Vat, bool MarginScheme = false);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of quotes and orders, for the pages and the REST API alike: numbering per kind, the customer copied into the document, lines
/// with prices from the articles, totals per VAT rate (rounded per rate, as on an invoice), the states and their order, the events.
/// </summary>
public sealed class SalesService(SalesDbContext db, ISettings settings, TimeProvider clock, ICustomFields customFields)
{
    public static readonly decimal[] VatRates = [19m, 7m, 0m];

    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    public IQueryable<SalesDocument> Query() => db.SalesDocument.AsNoTracking();

    public Task<SalesDocument?> FindAsync(long id, CancellationToken ct = default)
        => db.SalesDocument.Include(d => d.Lines.OrderBy(l => l.Position)).FirstOrDefaultAsync(d => d.Id == id, ct);

    public Task<List<CustomerRef>> CustomersAsync(CancellationToken ct = default)
        => db.CustomerRef.AsNoTracking().Where(c => !c.IsDeleted && c.Status != "Inactive").OrderBy(c => c.Name).ToListAsync(ct);

    public Task<List<ProductRef>> ProductsAsync(CancellationToken ct = default)
        => db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted && p.Status == "Active").OrderBy(p => p.Name).ToListAsync(ct);

    public async Task<bool> KnowsCatalogAsync(CancellationToken ct = default) => await db.CustomerRef.AnyAsync(ct) && await db.ProductRef.AnyAsync(ct);

    /// <summary>Whether the lines and the head can still be changed: a quote as a draft, an order while open.</summary>
    public static bool IsEditable(SalesDocument d) => d.Status is SalesStatus.Draft or SalesStatus.Open;

    /// <summary>The steps a document can take from its state (the buttons of the page).</summary>
    public static IReadOnlyList<SalesStatus> NextSteps(SalesDocument d) => (d.Kind, d.Status) switch
    {
        (SalesKind.Quote, SalesStatus.Draft) => [SalesStatus.Sent],
        (SalesKind.Quote, SalesStatus.Sent) => [SalesStatus.Accepted, SalesStatus.Rejected],
        (SalesKind.Order, SalesStatus.Open) => [SalesStatus.Confirmed, SalesStatus.Cancelled],
        (SalesKind.Order, SalesStatus.Confirmed) => [SalesStatus.Completed, SalesStatus.Cancelled],
        _ => [],
    };

    // ------------------------------------------------------------------------------------------------ documents

    public async Task<ChangeResult<SalesDocument>> CreateAsync(SalesKind kind, DocumentInput input, CancellationToken ct = default)
    {
        var customer = await db.CustomerRef.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == input.CustomerId && !c.IsDeleted, ct);
        var errors = Validate(kind, input);
        if (customer is null)
        {
            errors[nameof(DocumentInput.CustomerId)] = "Bitte wähle einen Kunden.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<SalesDocument>.Fail(errors);
        }

        var document = new SalesDocument
        {
            Kind = kind,
            Status = kind == SalesKind.Quote ? SalesStatus.Draft : SalesStatus.Open,
            Number = await NextNumberAsync(kind, ct),
            Currency = Currency,
            StatusDate = clock.GetUtcNow().UtcDateTime,
        };
        var custom = await customFields.ValidateAsync(SalesModule.Records.Document, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<SalesDocument>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        document.CustomValues = custom.Json;
        Copy(document, customer!);
        Apply(document, input);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SalesDocument.Add(document);
        await db.SaveChangesAsync(ct);
        db.Publish(kind == SalesKind.Quote ? SalesModule.Events.QuoteCreated : SalesModule.Events.OrderCreated, 1, Payload(document));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<SalesDocument>.Ok(document);
    }

    /// <summary>Changes the head; a new customer is copied in again. Only while the document can be changed.</summary>
    public async Task<ChangeResult<SalesDocument>> UpdateAsync(long id, DocumentInput input, CancellationToken ct = default)
    {
        var document = await db.SalesDocument.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return ChangeResult<SalesDocument>.Fail(string.Empty, "Den Beleg gibt es nicht (mehr).");
        }

        if (!IsEditable(document))
        {
            return ChangeResult<SalesDocument>.Fail("Status", "Dieser Beleg kann nicht mehr geändert werden.");
        }

        var errors = Validate(document.Kind, input);
        if (input.CustomerId != document.CustomerId)
        {
            if (await db.CustomerRef.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == input.CustomerId && !c.IsDeleted, ct) is { } customer)
            {
                Copy(document, customer);
            }
            else
            {
                errors[nameof(DocumentInput.CustomerId)] = "Bitte wähle einen Kunden.";
            }
        }

        if (errors.Count > 0)
        {
            return ChangeResult<SalesDocument>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(SalesModule.Records.Document, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), document.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<SalesDocument>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        document.CustomValues = custom.Json;
        Apply(document, input);
        await db.SaveChangesAsync(ct);
        return ChangeResult<SalesDocument>.Ok(document);
    }

    /// <summary>Deletes a quote that is still a draft or an order that is still open (with its lines).</summary>
    public async Task<string?> DeleteAsync(long id, CancellationToken ct = default)
    {
        var document = await db.SalesDocument.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return "Den Beleg gibt es nicht (mehr).";
        }

        if (!IsEditable(document))
        {
            return "Nur Entwürfe und offene Aufträge können gelöscht werden; storniere einen Auftrag stattdessen.";
        }

        db.SalesLine.RemoveRange(document.Lines);
        db.SalesDocument.Remove(document);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ lines

    private sealed record PriceTier(decimal MinQuantity, decimal Price, string? CustomerGroup, string? ValidFrom, string? ValidTo);

    private static readonly System.Text.Json.JsonSerializerOptions TierJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>The lowest price of an article that fits: a further price whose quantity is reached, whose group is the customer's or none, whose period holds the day; else the sales price.</summary>
    public static decimal? PriceOf(ProductRef product, decimal quantity, string? group, DateOnly day)
    {
        var tiers = string.IsNullOrEmpty(product.Prices) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<PriceTier>>(product.Prices, TierJson) ?? [];
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return tiers.Where(t => t.MinQuantity <= quantity && (t.CustomerGroup is null || t.CustomerGroup == group)
                && (t.ValidFrom is null || string.CompareOrdinal(t.ValidFrom, date) <= 0) && (t.ValidTo is null || string.CompareOrdinal(t.ValidTo, date) >= 0))
            .Select(t => (decimal?)t.Price).Append(product.SalesPrice).Where(p => p is not null).Min();
    }

    public async Task<ChangeResult<SalesLine>> SaveLineAsync(long documentId, long? lineId, LineInput input, CancellationToken ct = default)
    {
        var document = await db.SalesDocument.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return ChangeResult<SalesLine>.Fail(string.Empty, "Den Beleg gibt es nicht (mehr).");
        }

        if (!IsEditable(document))
        {
            return ChangeResult<SalesLine>.Fail("Status", "Dieser Beleg kann nicht mehr geändert werden.");
        }

        var line = lineId is { } existing ? document.Lines.FirstOrDefault(l => l.Id == existing) : new SalesLine { Position = document.Lines.Count == 0 ? 1 : document.Lines.Max(l => l.Position) + 1 };
        if (line is null)
        {
            return ChangeResult<SalesLine>.Fail(string.Empty, "Die Position gibt es nicht (mehr).");
        }

        ProductRef? product = null;
        if (input.ProductId is { } productId && productId != line.ProductId)
        {
            product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && !p.IsDeleted, ct);
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (input.ProductId is not null && input.ProductId != line.ProductId && product is null)
        {
            errors[nameof(LineInput.ProductId)] = "Diesen Artikel gibt es nicht.";
        }

        var description = input.Description?.Trim() is { Length: > 0 } text ? text : product?.Name ?? (input.ProductId == line.ProductId ? line.Description : null);
        if (string.IsNullOrWhiteSpace(description))
        {
            errors[nameof(LineInput.Description)] = "Bitte wähle einen Artikel oder gib einen Text ein.";
        }
        else if (description.Length > 1000)
        {
            errors[nameof(LineInput.Description)] = "Der Text ist zu lang (höchstens 1000 Zeichen).";
        }

        var quantity = input.Quantity ?? 1m;
        if (quantity <= 0 || quantity > 1_000_000)
        {
            errors[nameof(LineInput.Quantity)] = "Die Menge muss größer als 0 sein.";
        }

        // The price of the article for this quantity, the group of the customer and the day of the document (Staffel- und Gruppenpreise).
        var group = product is null ? null : await db.CustomerRef.AsNoTracking().Where(c => c.CustomerId == document.CustomerId).Select(c => c.Group).FirstOrDefaultAsync(ct);
        var price = input.UnitPrice ?? (product is null ? null : PriceOf(product, quantity, group, document.DocumentDate))
            ?? (input.ProductId == line.ProductId && lineId is not null ? line.UnitPrice : null);
        if (price is null)
        {
            errors[nameof(LineInput.UnitPrice)] = "Bitte gib einen Preis ein (der Artikel hat keinen).";
        }
        else if (price < 0)
        {
            errors[nameof(LineInput.UnitPrice)] = "Der Preis kann nicht negativ sein.";
        }

        var discount = input.DiscountPercent ?? 0m;
        if (discount is < 0 or > 100)
        {
            errors[nameof(LineInput.DiscountPercent)] = "Der Rabatt liegt zwischen 0 und 100 %.";
        }

        // An article under the margin scheme (§ 25a UStG): its price is the final price and the line shows no VAT.
        var margin = product?.MarginScheme ?? (input.ProductId is not null && input.ProductId == line.ProductId && line.MarginScheme);
        var vat = margin ? 0m : input.VatRate ?? product?.VatRate ?? (lineId is not null ? line.VatRate : 19m);
        if (!VatRates.Contains(vat))
        {
            errors[nameof(LineInput.VatRate)] = "Erlaubt sind 19, 7 und 0 Prozent.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<SalesLine>.Fail(errors);
        }

        if (product is not null)
        {
            line.ProductId = product.ProductId;
            line.ProductNumber = product.Number;
        }
        else if (input.ProductId is null)
        {
            line.ProductId = null;
            line.ProductNumber = null;
        }

        line.Description = description!;
        line.Quantity = quantity;
        line.Unit = input.Unit?.Trim() is { Length: > 0 } unit ? unit[..Math.Min(30, unit.Length)] : product?.Unit is { Length: > 0 } u ? u : line.Unit;
        line.UnitPrice = price!.Value;
        line.DiscountPercent = discount;
        line.VatRate = vat;
        line.MarginScheme = margin;
        line.NetAmount = LineNet(line);
        if (lineId is null)
        {
            document.Lines.Add(line);
        }

        Totals(document);
        await db.SaveChangesAsync(ct);
        return ChangeResult<SalesLine>.Ok(line);
    }

    public async Task<string?> RemoveLineAsync(long documentId, long lineId, CancellationToken ct = default)
    {
        var document = await db.SalesDocument.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document?.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line)
        {
            return "Die Position gibt es nicht (mehr).";
        }

        if (!IsEditable(document))
        {
            return "Dieser Beleg kann nicht mehr geändert werden.";
        }

        document.Lines.Remove(line);
        db.SalesLine.Remove(line);
        var position = 1;
        foreach (var rest in document.Lines.OrderBy(l => l.Position))
        {
            rest.Position = position++;
        }

        Totals(document);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ states

    /// <summary>Takes the document to its next state (see <see cref="NextSteps"/>). Sending and confirming need at least one line; cancelling needs a reason.</summary>
    public async Task<ChangeResult<SalesDocument>> SetStatusAsync(long id, SalesStatus target, string? reason = null, CancellationToken ct = default)
    {
        var document = await db.SalesDocument.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return ChangeResult<SalesDocument>.Fail(string.Empty, "Den Beleg gibt es nicht (mehr).");
        }

        if (!NextSteps(document).Contains(target))
        {
            return ChangeResult<SalesDocument>.Fail("Status", $"Von „{Labels.Of(document.Status)}“ geht es nicht nach „{Labels.Of(target)}“.");
        }

        if (target is SalesStatus.Sent or SalesStatus.Confirmed && document.Lines.Count == 0)
        {
            return ChangeResult<SalesDocument>.Fail("Lines", "Der Beleg hat noch keine Positionen.");
        }

        if (target == SalesStatus.Cancelled && string.IsNullOrWhiteSpace(reason))
        {
            return ChangeResult<SalesDocument>.Fail("CancelReason", "Bitte gib an, warum der Auftrag storniert wird.");
        }

        document.Status = target;
        document.StatusDate = clock.GetUtcNow().UtcDateTime;
        document.CancelReason = target == SalesStatus.Cancelled ? reason!.Trim() : null;
        var type = target switch
        {
            SalesStatus.Sent => SalesModule.Events.QuoteSent,
            SalesStatus.Accepted => SalesModule.Events.QuoteAccepted,
            SalesStatus.Rejected => SalesModule.Events.QuoteRejected,
            SalesStatus.Confirmed => SalesModule.Events.OrderConfirmed,
            SalesStatus.Completed => SalesModule.Events.OrderCompleted,
            _ => SalesModule.Events.OrderCancelled,
        };
        db.Publish(type, 1, Payload(document));
        await db.SaveChangesAsync(ct);
        return ChangeResult<SalesDocument>.Ok(document);
    }

    /// <summary>Makes an order from a sent or accepted quote (the quote is then accepted): the same customer, the same lines.</summary>
    public async Task<ChangeResult<SalesDocument>> CreateOrderAsync(long quoteId, CancellationToken ct = default)
    {
        var quote = await db.SalesDocument.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == quoteId && d.Kind == SalesKind.Quote, ct);
        if (quote is null)
        {
            return ChangeResult<SalesDocument>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        if (quote.Status is not (SalesStatus.Sent or SalesStatus.Accepted))
        {
            return ChangeResult<SalesDocument>.Fail("Status", "Aus einem Angebot wird ein Auftrag, wenn es versendet oder angenommen ist.");
        }

        if (await db.SalesDocument.AnyAsync(d => d.SourceId == quoteId && d.Kind == SalesKind.Order && d.Status != SalesStatus.Cancelled, ct))
        {
            return ChangeResult<SalesDocument>.Fail("Status", "Aus diesem Angebot ist schon ein Auftrag geworden.");
        }

        var order = new SalesDocument
        {
            Kind = SalesKind.Order,
            Status = SalesStatus.Open,
            Number = await NextNumberAsync(SalesKind.Order, ct),
            CustomerId = quote.CustomerId,
            CustomerNumber = quote.CustomerNumber,
            CustomerName = quote.CustomerName,
            Street = quote.Street,
            PostalCode = quote.PostalCode,
            City = quote.City,
            Country = quote.Country,
            AddressAddition = quote.AddressAddition,
            ContactName = quote.ContactName,
            ContactEmail = quote.ContactEmail,
            ShippingName = quote.ShippingName,
            ShippingStreet = quote.ShippingStreet,
            ShippingPostalCode = quote.ShippingPostalCode,
            ShippingCity = quote.ShippingCity,
            ShippingCountry = quote.ShippingCountry,
            CustomerVatId = quote.CustomerVatId,
            DocumentDate = Today,
            CustomerReference = quote.CustomerReference,
            Terms = quote.Terms,
            Currency = quote.Currency,
            SourceId = quote.Id,
            StatusDate = clock.GetUtcNow().UtcDateTime,
            Lines = [.. quote.Lines.OrderBy(l => l.Position).Select(l => new SalesLine
            {
                Position = l.Position, ProductId = l.ProductId, ProductNumber = l.ProductNumber, Description = l.Description, Quantity = l.Quantity, Unit = l.Unit,
                UnitPrice = l.UnitPrice, DiscountPercent = l.DiscountPercent, VatRate = l.VatRate, NetAmount = l.NetAmount, MarginScheme = l.MarginScheme,
            })],
        };
        Totals(order);
        var accepted = quote.Status != SalesStatus.Accepted;
        quote.Status = SalesStatus.Accepted;
        quote.StatusDate = clock.GetUtcNow().UtcDateTime;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SalesDocument.Add(order);
        await db.SaveChangesAsync(ct);
        if (accepted)
        {
            db.Publish(SalesModule.Events.QuoteAccepted, 1, Payload(quote));
        }

        db.Publish(SalesModule.Events.OrderCreated, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<SalesDocument>.Ok(order);
    }

    // ------------------------------------------------------------------------------------------------ helpers

    public static decimal LineNet(SalesLine l) => Math.Round(l.Quantity * l.UnitPrice * (1 - l.DiscountPercent / 100m), 2, MidpointRounding.AwayFromZero);

    /// <summary>The VAT per rate: the net sum of the lines of a rate, the tax rounded once per rate.</summary>
    public static IReadOnlyList<VatGroup> VatGroups(IEnumerable<SalesLine> lines)
        => [.. lines.GroupBy(l => (l.VatRate, l.MarginScheme)).OrderBy(g => g.Key.MarginScheme).ThenByDescending(g => g.Key.VatRate)
            .Select(g => new VatGroup(g.Key.VatRate, g.Sum(l => l.NetAmount), Math.Round(g.Sum(l => l.NetAmount) * g.Key.VatRate / 100m, 2, MidpointRounding.AwayFromZero),
                g.Key.MarginScheme))];

    public static void Totals(SalesDocument d)
    {
        var groups = VatGroups(d.Lines);
        d.NetTotal = groups.Sum(g => g.Net);
        d.VatTotal = groups.Sum(g => g.Vat);
        d.GrossTotal = d.NetTotal + d.VatTotal;
    }

    public static SalesEventPayload Payload(SalesDocument d)
        => new(d.Id, d.Kind.ToString(), d.Number, d.Status.ToString(), d.CustomerId, d.CustomerNumber, d.CustomerName, d.NetTotal, d.VatTotal, d.GrossTotal, d.Currency, d.SourceId,
            [.. d.Lines.Where(l => l.ProductId is not null).OrderBy(l => l.Position)
                .Select(l => new SalesItem(l.ProductId!.Value, l.ProductNumber, l.Quantity, l.Unit, l.Description, l.UnitPrice, l.DiscountPercent, l.VatRate, l.MarginScheme))],
            [.. d.Lines.OrderBy(l => l.Position).Select(l => new SalesLineItem(l.Position, l.ProductId, l.ProductNumber, l.Description, l.Quantity, l.Unit, l.UnitPrice,
                l.DiscountPercent, l.VatRate, l.NetAmount, l.MarginScheme))],
            d.CustomerReference);

    private Dictionary<string, string> Validate(SalesKind kind, DocumentInput input)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var date = input.DocumentDate ?? Today;
        if (kind == SalesKind.Quote && input.ValidUntil is { } until && until < date)
        {
            errors[nameof(DocumentInput.ValidUntil)] = "Gültig bis liegt vor dem Belegdatum.";
        }

        if (input.CustomerReference?.Trim().Length > 100)
        {
            errors[nameof(DocumentInput.CustomerReference)] = "Höchstens 100 Zeichen.";
        }

        return errors;
    }

    private void Apply(SalesDocument d, DocumentInput input)
    {
        d.DocumentDate = input.DocumentDate ?? (d.DocumentDate == default ? Today : d.DocumentDate);
        var validDays = Math.Clamp(settings.GetInt(SalesModule.ModuleId, SalesModule.Settings.QuoteValidDays, 30), 1, 365);
        d.ValidUntil = d.Kind == SalesKind.Quote ? input.ValidUntil ?? d.ValidUntil ?? d.DocumentDate.AddDays(validDays) : null;
        d.DeliveryDate = d.Kind == SalesKind.Order ? input.DeliveryDate : null;
        d.CustomerReference = Text(input.CustomerReference);
        d.Introduction = Text(input.Introduction);
        d.Terms = Text(input.Terms) ?? (d.Id == 0 ? settings.Get(SalesModule.ModuleId, SalesModule.Settings.Terms) : null);
        d.Remarks = Text(input.Remarks);
        if (input.ContactName is not null)
        {
            d.ContactName = Text(input.ContactName);
        }
    }

public sealed record ContactRef(long Id, long? PersonId, string Name, string? Position, string? Email, string? Phone, bool IsPrimary);

    /// <summary>The contact persons of a customer as sales knows them (main contact first).</summary>
    public static IReadOnlyList<ContactRef> ContactsOf(CustomerRef? c)
        => c is null || string.IsNullOrEmpty(c.Contacts) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<ContactRef>>(c.Contacts, TierJson) ?? [];

    private sealed record AddressRef(string Kind, string? Name, string? Street, string? PostalCode, string City, string? Country, bool IsDefault);

    /// <summary>
    /// The customer into the document: the default billing address when the customer has one (else the main address), the default shipping address
    /// apart (none: the goods go to the billing address).
    /// </summary>
    private static void Copy(SalesDocument d, CustomerRef c)
    {
        d.CustomerId = c.CustomerId;
        d.CustomerNumber = c.Number;
        d.CustomerName = c.Name;
        d.CustomerVatId = c.VatId;
        var addresses = string.IsNullOrEmpty(c.Addresses) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<AddressRef>>(c.Addresses, TierJson) ?? [];
        var billing = addresses.FirstOrDefault(a => a.Kind == "Billing" && a.IsDefault);
        d.AddressAddition = billing?.Name;
        d.Street = billing is null ? c.Street : billing.Street;
        d.PostalCode = billing is null ? c.PostalCode : billing.PostalCode;
        d.City = billing is null ? c.City : billing.City;
        d.Country = billing is null ? c.Country : billing.Country;
        var shipping = addresses.FirstOrDefault(a => a.Kind == "Shipping" && a.IsDefault);
        d.ShippingName = shipping?.Name;
        d.ShippingStreet = shipping?.Street;
        d.ShippingPostalCode = shipping?.PostalCode;
        d.ShippingCity = shipping?.City;
        d.ShippingCountry = shipping?.Country;
        var contact = ContactsOf(c).FirstOrDefault(x => x.IsPrimary);
        d.ContactName = contact?.Name;
        d.ContactEmail = contact?.Email;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<string> NextNumberAsync(SalesKind kind, CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        var name = kind == SalesKind.Quote ? "quote" : "order";
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO sales."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, {1}, 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant, name], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE sales."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = {1}
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant, name).ToListAsync(ct);
        var prefix = settings.Get(SalesModule.ModuleId, kind == SalesKind.Quote ? SalesModule.Settings.QuotePrefix : SalesModule.Settings.OrderPrefix)
            ?? (kind == SalesKind.Quote ? "AN-" : "AU-");
        var digits = Math.Clamp(settings.GetInt(SalesModule.ModuleId, SalesModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

/// <summary>The German words of the module.</summary>
public static class Labels
{
    public static string Of(SalesKind kind) => kind == SalesKind.Quote ? "Angebot" : "Auftrag";

    public static string Of(SalesStatus status) => status switch
    {
        SalesStatus.Draft => "Entwurf",
        SalesStatus.Sent => "Versendet",
        SalesStatus.Accepted => "Angenommen",
        SalesStatus.Rejected => "Abgelehnt",
        SalesStatus.Open => "Offen",
        SalesStatus.Confirmed => "Bestätigt",
        SalesStatus.Completed => "Abgeschlossen",
        _ => "Storniert",
    };

    public static string Tone(SalesStatus status) => status switch
    {
        SalesStatus.Draft or SalesStatus.Open => "plain",
        SalesStatus.Sent or SalesStatus.Confirmed => "info",
        SalesStatus.Accepted or SalesStatus.Completed => "ok",
        SalesStatus.Rejected => "warn",
        _ => "error",
    };

    /// <summary>The button that takes a document to a state.</summary>
    public static (string Text, string Icon) Step(SalesStatus target) => target switch
    {
        SalesStatus.Sent => ("Als versendet markieren", "send"),
        SalesStatus.Accepted => ("Angenommen", "check"),
        SalesStatus.Rejected => ("Abgelehnt", "x"),
        SalesStatus.Confirmed => ("Auftrag bestätigen", "check"),
        SalesStatus.Completed => ("Abschließen", "check-square"),
        _ => ("Stornieren", "x"),
    };
}
