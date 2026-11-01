using System.Globalization;
using System.Text.Json;
using MatBiz.Modules.Invoicing.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Services;

public sealed record InvoiceInput
{
    public DateOnly? InvoiceDate { get; init; }

    public DateOnly? ServiceDate { get; init; }

    public DateOnly? DueDate { get; init; }

    public string? CustomerReference { get; init; }

    public string? Introduction { get; init; }

    public string? Terms { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record InvoiceLineInput
{
    public long? ProductId { get; init; }

    public string? Description { get; init; }

    public decimal? Quantity { get; init; }

    public decimal? UnitPrice { get; init; }

    public decimal? DiscountPercent { get; init; }

    public decimal? VatRate { get; init; }
}

public sealed record PaymentInput(decimal Amount, DateOnly? PaymentDate, string? Method, string? Reference);

/// <summary>The payload of the invoice events (version 1). Amounts of a credit note are negative.</summary>
public sealed record InvoiceEventPayload(long Id, string Kind, string Number, string Status, long CustomerId, string CustomerNumber, string CustomerName,
    string InvoiceDate, string? DueDate, decimal NetTotal, decimal VatTotal, decimal GrossTotal, decimal PaidAmount, string Currency, long? OrderId, long? CancelsId,
    IReadOnlyList<VatAmount> Vat);

/// <summary>The net amount and the tax of one VAT rate of an invoice (what accounting books).</summary>
public sealed record VatAmount(decimal Rate, decimal Net, decimal Vat, bool MarginScheme = false);

/// <summary>The payload of <c>invoicing.payment.received</c> (version 1).</summary>
public sealed record PaymentEventPayload(long PaymentId, long InvoiceId, string InvoiceNumber, long CustomerId, string CustomerName, decimal Amount, string PaymentDate,
    string? Method, decimal OpenAmount);

/// <summary>A line of a sales order as the events of sales carry it.</summary>
public sealed record OrderLine(int Position, long? ProductId, string? ProductNumber, string Description, decimal Quantity, string Unit, decimal UnitPrice,
    decimal DiscountPercent, decimal VatRate, decimal NetAmount, bool MarginScheme = false);

public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of invoices, for the pages and the REST API alike. Only a draft changes. Issuing numbers it (the next number of its kind, in
/// the order of issue, without gaps) and fixes it; a mistake after that is undone by a credit note that cancels the whole invoice. Payments settle
/// an invoice (never more than is open); its due date makes it overdue.
/// </summary>
public sealed class InvoicingService(InvoicingDbContext db, ISettings settings, TimeProvider clock, ICustomFields customFields)
{
    public static readonly decimal[] VatRates = [19m, 7m, 0m];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    public int PaymentTermDays => Math.Clamp(settings.GetInt(InvoicingModule.ModuleId, InvoicingModule.Settings.PaymentTermDays, 14), 0, 120);

    public IQueryable<Invoice> Query() => db.Invoice.AsNoTracking();

    public Task<Invoice?> FindAsync(long id, CancellationToken ct = default)
        => db.Invoice.Include(i => i.Lines.OrderBy(l => l.Position)).Include(i => i.Payments.OrderBy(p => p.PaymentDate)).FirstOrDefaultAsync(i => i.Id == id, ct);

    public Task<List<CustomerRef>> CustomersAsync(CancellationToken ct = default)
        => db.CustomerRef.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name).ToListAsync(ct);

    public Task<List<ProductRef>> ProductsAsync(CancellationToken ct = default)
        => db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted && p.Status == "Active").OrderBy(p => p.Name).ToListAsync(ct);

    /// <summary>The confirmed or completed orders that have no invoice yet (a cancelled invoice does not count).</summary>
    public async Task<List<OrderRef>> OpenOrdersAsync(CancellationToken ct = default)
    {
        var billed = await db.Invoice.Where(i => i.OrderId != null && i.Kind == InvoiceKind.Invoice && i.Status != InvoiceStatus.Cancelled).Select(i => i.OrderId!.Value).ToListAsync(ct);
        return await db.OrderRef.AsNoTracking().Where(o => (o.Status == "Confirmed" || o.Status == "Completed") && !billed.Contains(o.OrderId)).OrderBy(o => o.Number).ToListAsync(ct);
    }

    public async Task<bool> KnowsCatalogAsync(CancellationToken ct = default) => await db.CustomerRef.AnyAsync(ct);

    public static decimal Open(Invoice i) => i.GrossTotal - i.PaidAmount;

    public static bool IsOverdue(Invoice i, DateOnly today) => i is { Kind: InvoiceKind.Invoice, Status: InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid, DueDate: { } due } && due < today;

    // ------------------------------------------------------------------------------------------------ drafts

    public async Task<ChangeResult<Invoice>> CreateDraftAsync(long customerId, CancellationToken ct = default)
    {
        var customer = await db.CustomerRef.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == customerId && !c.IsDeleted, ct);
        if (customer is null)
        {
            return ChangeResult<Invoice>.Fail("CustomerId", "Bitte wähle einen Kunden.");
        }

        var invoice = NewDraft(customer);
        db.Invoice.Add(invoice);
        await db.SaveChangesAsync(ct);
        return ChangeResult<Invoice>.Ok(invoice);
    }

    /// <summary>A draft with the lines of a confirmed or completed sales order (one invoice per order, unless the last one was cancelled).</summary>
    public async Task<ChangeResult<Invoice>> CreateFromOrderAsync(long orderId, CancellationToken ct = default)
    {
        var order = await db.OrderRef.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null || order.Status is not ("Confirmed" or "Completed"))
        {
            return ChangeResult<Invoice>.Fail("OrderId", "Rechnungen gibt es für bestätigte oder abgeschlossene Aufträge.");
        }

        if (await db.Invoice.AnyAsync(i => i.OrderId == orderId && i.Kind == InvoiceKind.Invoice && i.Status != InvoiceStatus.Cancelled, ct))
        {
            return ChangeResult<Invoice>.Fail("OrderId", $"Für Auftrag {order.Number} gibt es schon eine Rechnung.");
        }

        var customer = await db.CustomerRef.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == order.CustomerId, ct)
            ?? new CustomerRef { CustomerId = order.CustomerId, Name = order.CustomerName };
        var invoice = NewDraft(customer);
        invoice.OrderId = order.OrderId;
        invoice.OrderNumber = order.Number;
        invoice.CustomerReference = order.CustomerReference;
        var lines = JsonSerializer.Deserialize<List<OrderLine>>(order.LinesJson, Json) ?? [];
        invoice.Lines = [.. lines.OrderBy(l => l.Position).Select((l, index) => new InvoiceLine
        {
            Position = index + 1, ProductId = l.ProductId, ProductNumber = l.ProductNumber, Description = l.Description, Quantity = l.Quantity, Unit = l.Unit,
            UnitPrice = l.UnitPrice, DiscountPercent = l.DiscountPercent, VatRate = l.MarginScheme ? 0m : l.VatRate, NetAmount = l.NetAmount, MarginScheme = l.MarginScheme,
        })];
        Totals(invoice);
        db.Invoice.Add(invoice);
        await db.SaveChangesAsync(ct);
        return ChangeResult<Invoice>.Ok(invoice);
    }

    public async Task<ChangeResult<Invoice>> UpdateAsync(long id, InvoiceInput input, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return ChangeResult<Invoice>.Fail(string.Empty, "Die Rechnung gibt es nicht (mehr).");
        }

        if (invoice.Status != InvoiceStatus.Draft)
        {
            return ChangeResult<Invoice>.Fail("Status", "Eine ausgestellte Rechnung wird nicht mehr geändert; storniere sie mit einer Gutschrift.");
        }

        var date = input.InvoiceDate ?? invoice.InvoiceDate;
        if (input.DueDate is { } due && due < date)
        {
            return ChangeResult<Invoice>.Fail(nameof(InvoiceInput.DueDate), "Die Fälligkeit liegt vor dem Rechnungsdatum.");
        }

        invoice.InvoiceDate = date;
        invoice.ServiceDate = input.ServiceDate;
        invoice.DueDate = input.DueDate;
        invoice.CustomerReference = Text(input.CustomerReference);
        invoice.Introduction = Text(input.Introduction);
        invoice.Terms = Text(input.Terms);
        invoice.Remarks = Text(input.Remarks);
        var custom = await customFields.ValidateAsync(InvoicingModule.Records.Invoice, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), invoice.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Invoice>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        invoice.CustomValues = custom.Json;
        await db.SaveChangesAsync(ct);
        return ChangeResult<Invoice>.Ok(invoice);
    }

    public async Task<string?> DeleteDraftAsync(long id, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return "Die Rechnung gibt es nicht (mehr).";
        }

        if (invoice.Status != InvoiceStatus.Draft)
        {
            return "Eine ausgestellte Rechnung wird nie gelöscht; storniere sie mit einer Gutschrift.";
        }

        db.InvoiceLine.RemoveRange(invoice.Lines);
        db.Invoice.Remove(invoice);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<ChangeResult<InvoiceLine>> AddLineAsync(long invoiceId, InvoiceLineInput input, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice is null)
        {
            return ChangeResult<InvoiceLine>.Fail(string.Empty, "Die Rechnung gibt es nicht (mehr).");
        }

        if (invoice.Status != InvoiceStatus.Draft)
        {
            return ChangeResult<InvoiceLine>.Fail("Status", "Eine ausgestellte Rechnung wird nicht mehr geändert.");
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        ProductRef? product = null;
        if (input.ProductId is { } productId && (product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && !p.IsDeleted, ct)) is null)
        {
            errors[nameof(InvoiceLineInput.ProductId)] = "Diesen Artikel gibt es nicht.";
        }

        var description = input.Description?.Trim() is { Length: > 0 } text ? text : product?.Name;
        if (string.IsNullOrWhiteSpace(description))
        {
            errors[nameof(InvoiceLineInput.Description)] = "Bitte wähle einen Artikel oder gib einen Text ein.";
        }

        var quantity = input.Quantity ?? 1m;
        if (quantity <= 0)
        {
            errors[nameof(InvoiceLineInput.Quantity)] = "Die Menge muss größer als 0 sein.";
        }

        var price = input.UnitPrice ?? product?.SalesPrice;
        if (price is null or < 0)
        {
            errors[nameof(InvoiceLineInput.UnitPrice)] = "Bitte gib einen Preis ab 0 ein.";
        }

        var discount = input.DiscountPercent ?? 0m;
        if (discount is < 0 or > 100)
        {
            errors[nameof(InvoiceLineInput.DiscountPercent)] = "Der Rabatt liegt zwischen 0 und 100 %.";
        }

        // An article under the margin scheme (§ 25a UStG): its price is the final price and the line shows no VAT.
        var margin = product?.MarginScheme == true;
        var vat = margin ? 0m : input.VatRate ?? product?.VatRate ?? 19m;
        if (!VatRates.Contains(vat))
        {
            errors[nameof(InvoiceLineInput.VatRate)] = "Erlaubt sind 19, 7 und 0 Prozent.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<InvoiceLine>.Fail(errors);
        }

        var line = new InvoiceLine
        {
            Position = invoice.Lines.Count == 0 ? 1 : invoice.Lines.Max(l => l.Position) + 1,
            ProductId = product?.ProductId,
            ProductNumber = product?.Number,
            Description = description!.Length > 1000 ? description[..1000] : description,
            Quantity = quantity,
            Unit = product?.Unit is { Length: > 0 } unit ? unit : "Stück",
            UnitPrice = price!.Value,
            DiscountPercent = discount,
            VatRate = vat,
            MarginScheme = margin,
        };
        line.NetAmount = LineNet(line);
        invoice.Lines.Add(line);
        Totals(invoice);
        await db.SaveChangesAsync(ct);
        return ChangeResult<InvoiceLine>.Ok(line);
    }

    public async Task<string?> RemoveLineAsync(long invoiceId, long lineId, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice?.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line)
        {
            return "Die Position gibt es nicht (mehr).";
        }

        if (invoice.Status != InvoiceStatus.Draft)
        {
            return "Eine ausgestellte Rechnung wird nicht mehr geändert.";
        }

        invoice.Lines.Remove(line);
        db.InvoiceLine.Remove(line);
        var position = 1;
        foreach (var rest in invoice.Lines.OrderBy(l => l.Position))
        {
            rest.Position = position++;
        }

        Totals(invoice);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ issuing, payments, cancelling

    /// <summary>Fixes a draft: the next number of its kind, the dates (service date and due date from the invoice date when empty).</summary>
    public async Task<ChangeResult<Invoice>> IssueAsync(long id, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return ChangeResult<Invoice>.Fail(string.Empty, "Die Rechnung gibt es nicht (mehr).");
        }

        if (invoice.Status != InvoiceStatus.Draft)
        {
            return ChangeResult<Invoice>.Fail("Status", "Diese Rechnung ist schon ausgestellt.");
        }

        if (invoice.Lines.Count == 0)
        {
            return ChangeResult<Invoice>.Fail("Lines", "Die Rechnung hat noch keine Positionen.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Fix(invoice, await NextNumberAsync(invoice.Kind, ct));
        db.Publish(InvoicingModule.Events.InvoiceIssued, 1, Payload(invoice));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Invoice>.Ok(invoice);
    }

    public async Task<ChangeResult<Payment>> AddPaymentAsync(long invoiceId, PaymentInput input, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice is null)
        {
            return ChangeResult<Payment>.Fail(string.Empty, "Die Rechnung gibt es nicht (mehr).");
        }

        if (invoice.Kind != InvoiceKind.Invoice || invoice.Status is not (InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid))
        {
            return ChangeResult<Payment>.Fail("Status", "Zahlungen gibt es für ausgestellte, nicht bezahlte Rechnungen.");
        }

        var amount = Math.Round(input.Amount, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0)
        {
            return ChangeResult<Payment>.Fail(nameof(PaymentInput.Amount), "Der Betrag muss größer als 0 sein.");
        }

        if (amount > Open(invoice))
        {
            return ChangeResult<Payment>.Fail(nameof(PaymentInput.Amount), $"Offen sind nur {Fmt.Money(Open(invoice), invoice.Currency)}.");
        }

        var payment = new Payment
        {
            InvoiceId = invoice.Id,
            Amount = amount,
            PaymentDate = input.PaymentDate ?? Today,
            Method = Text(input.Method),
            Reference = Text(input.Reference) is { Length: > 200 } r ? r[..200] : Text(input.Reference),
        };
        invoice.PaidAmount += amount;
        invoice.Status = Open(invoice) == 0 ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Payment.Add(payment);
        await db.SaveChangesAsync(ct);
        db.Publish(InvoicingModule.Events.PaymentReceived, 1, new PaymentEventPayload(payment.Id, invoice.Id, invoice.Number!, invoice.CustomerId, invoice.CustomerName,
            amount, payment.PaymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), payment.Method, Open(invoice)));
        if (invoice.Status == InvoiceStatus.Paid)
        {
            db.Publish(InvoicingModule.Events.InvoicePaid, 1, Payload(invoice));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Payment>.Ok(payment);
    }

    /// <summary>Cancels an issued, unpaid invoice with a credit note of the same lines (negative quantities), issued at once.</summary>
    public async Task<ChangeResult<Invoice>> CancelAsync(long id, CancellationToken ct = default)
    {
        var invoice = await db.Invoice.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return ChangeResult<Invoice>.Fail(string.Empty, "Die Rechnung gibt es nicht (mehr).");
        }

        if (invoice.Kind != InvoiceKind.Invoice || invoice.Status != InvoiceStatus.Issued)
        {
            return ChangeResult<Invoice>.Fail("Status", invoice.PaidAmount > 0
                ? "Auf diese Rechnung ist schon gezahlt worden; eine Gutschrift mit Erstattung ist noch nicht vorgesehen."
                : "Storniert werden ausgestellte, unbezahlte Rechnungen.");
        }

        var credit = new Invoice
        {
            Kind = InvoiceKind.CreditNote,
            Status = InvoiceStatus.Draft,
            CustomerId = invoice.CustomerId, CustomerNumber = invoice.CustomerNumber, CustomerName = invoice.CustomerName, AddressAddition = invoice.AddressAddition, Street = invoice.Street,
            PostalCode = invoice.PostalCode, City = invoice.City, Country = invoice.Country, CustomerVatId = invoice.CustomerVatId,
            InvoiceDate = Today, ServiceDate = invoice.ServiceDate, OrderId = invoice.OrderId, OrderNumber = invoice.OrderNumber, CustomerReference = invoice.CustomerReference,
            CancelsId = invoice.Id, CancelsNumber = invoice.Number, Currency = invoice.Currency,
            Introduction = $"Gutschrift zur Stornierung der Rechnung {invoice.Number} vom {Fmt.Date(invoice.InvoiceDate)}.",
            Lines = [.. invoice.Lines.OrderBy(l => l.Position).Select(l => new InvoiceLine
            {
                Position = l.Position, ProductId = l.ProductId, ProductNumber = l.ProductNumber, Description = l.Description, Quantity = -l.Quantity, Unit = l.Unit,
                UnitPrice = l.UnitPrice, DiscountPercent = l.DiscountPercent, VatRate = l.VatRate, NetAmount = -l.NetAmount, MarginScheme = l.MarginScheme,
            })],
        };
        Totals(credit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Fix(credit, await NextNumberAsync(InvoiceKind.CreditNote, ct));
        credit.DueDate = null;
        db.Invoice.Add(credit);
        invoice.Status = InvoiceStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        db.Publish(InvoicingModule.Events.InvoiceIssued, 1, Payload(credit));
        db.Publish(InvoicingModule.Events.InvoiceCancelled, 1, Payload(invoice));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Invoice>.Ok(credit);
    }

    // ------------------------------------------------------------------------------------------------ helpers

    public static decimal LineNet(InvoiceLine l) => Math.Round(l.Quantity * l.UnitPrice * (1 - l.DiscountPercent / 100m), 2, MidpointRounding.AwayFromZero);

    public static IReadOnlyList<VatAmount> VatGroups(IEnumerable<InvoiceLine> lines)
        => [.. lines.GroupBy(l => (l.VatRate, l.MarginScheme)).OrderBy(g => g.Key.MarginScheme).ThenByDescending(g => g.Key.VatRate)
            .Select(g => new VatAmount(g.Key.VatRate, g.Sum(l => l.NetAmount), Math.Round(g.Sum(l => l.NetAmount) * g.Key.VatRate / 100m, 2, MidpointRounding.AwayFromZero),
                g.Key.MarginScheme))];

    public static void Totals(Invoice i)
    {
        var groups = VatGroups(i.Lines);
        i.NetTotal = groups.Sum(g => g.Net);
        i.VatTotal = groups.Sum(g => g.Vat);
        i.GrossTotal = i.NetTotal + i.VatTotal;
    }

    public static InvoiceEventPayload Payload(Invoice i)
        => new(i.Id, i.Kind.ToString(), i.Number ?? "", i.Status.ToString(), i.CustomerId, i.CustomerNumber, i.CustomerName, i.InvoiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            i.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), i.NetTotal, i.VatTotal, i.GrossTotal, i.PaidAmount, i.Currency, i.OrderId, i.CancelsId, VatGroups(i.Lines));

    private sealed record AddressRef(string Kind, string? Name, string? Street, string? PostalCode, string City, string? Country, bool IsDefault);

    /// <summary>A new draft for a customer: to the default billing address when the customer has one, else to the main address.</summary>
    private Invoice NewDraft(CustomerRef c)
    {
        var addresses = string.IsNullOrEmpty(c.Addresses) ? []
            : System.Text.Json.JsonSerializer.Deserialize<List<AddressRef>>(c.Addresses, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) ?? [];
        var billing = addresses.FirstOrDefault(a => a.Kind == "Billing" && a.IsDefault);
        return new()
        {
            Kind = InvoiceKind.Invoice,
            Status = InvoiceStatus.Draft,
            CustomerId = c.CustomerId,
            CustomerNumber = c.Number,
            CustomerName = c.Name,
            AddressAddition = billing?.Name,
            Street = billing is null ? c.Street : billing.Street,
            PostalCode = billing is null ? c.PostalCode : billing.PostalCode,
            City = billing is null ? c.City : billing.City,
            Country = billing is null ? c.Country : billing.Country,
            CustomerVatId = c.VatId,
            InvoiceDate = Today,
            Currency = Currency,
        };
    }

    private void Fix(Invoice i, string number)
    {
        i.Number = number;
        i.Status = InvoiceStatus.Issued;
        i.IssuedDate = clock.GetUtcNow().UtcDateTime;
        i.ServiceDate ??= i.InvoiceDate;
        i.DueDate ??= i.InvoiceDate.AddDays(PaymentTermDays);
        i.Terms ??= PaymentTermDays == 0 ? "Zahlbar sofort ohne Abzug." : $"Zahlbar bis {Fmt.Date(i.DueDate)} ohne Abzug.";
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<string> NextNumberAsync(InvoiceKind kind, CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        var name = kind == InvoiceKind.Invoice ? "invoice" : "credit";
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO invoicing."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, {1}, 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant, name], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE invoicing."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = {1}
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant, name).ToListAsync(ct);
        var prefix = settings.Get(InvoicingModule.ModuleId, kind == InvoiceKind.Invoice ? InvoicingModule.Settings.InvoicePrefix : InvoicingModule.Settings.CreditPrefix)
            ?? (kind == InvoiceKind.Invoice ? "RE-" : "GS-");
        var digits = Math.Clamp(settings.GetInt(InvoicingModule.ModuleId, InvoicingModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

public static class Labels
{
    public static string Of(InvoiceKind kind) => kind == InvoiceKind.Invoice ? "Rechnung" : "Gutschrift";

    public static string Of(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "Entwurf",
        InvoiceStatus.Issued => "Offen",
        InvoiceStatus.PartiallyPaid => "Teilweise bezahlt",
        InvoiceStatus.Paid => "Bezahlt",
        _ => "Storniert",
    };

    /// <summary>The state of an invoice in words; a credit note is simply issued.</summary>
    public static string Of(Invoice i) => i.Kind == InvoiceKind.CreditNote && i.Status == InvoiceStatus.Issued ? "Ausgestellt" : Of(i.Status);

    public static string Tone(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "plain",
        InvoiceStatus.Issued => "info",
        InvoiceStatus.PartiallyPaid => "warn",
        InvoiceStatus.Paid => "ok",
        _ => "error",
    };
}
