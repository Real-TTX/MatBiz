using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Services;

/// <summary>The tile of the dashboard: how many active customers, and how many new ones in the last 30 days.</summary>
public sealed class CustomerTile(CrmDbContext db, TimeProvider clock) : IDashboardTile
{
    public string? Permission => CrmModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-30);
        var active = await db.Customer.CountAsync(c => c.Status == CustomerStatus.Active, ct);
        var leads = await db.Customer.CountAsync(c => c.Status == CustomerStatus.Lead, ct);
        var recent = await db.Customer.CountAsync(c => c.CreateDate >= since, ct);
        var note = $"{Fmt.Integer(leads)} Interessenten · {Fmt.Integer(recent)} neu in 30 Tagen";
        return new DashboardTileValue("Aktive Kunden", Fmt.Integer(active), note, "users", "/crm/Customers", Order: 10);
    }
}

/// <summary>The global search finds customers by name, number, e-mail and city, and contact persons by name.</summary>
public sealed class CustomerSearch(CrmDbContext db) : ISearchProvider
{
    public string Title => "Kunden";

    public string? Permission => CrmModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = "%" + Like.Escape(text.Trim()) + "%";
        var customers = await db.Customer.AsNoTracking()
            .Where(c => EF.Functions.ILike(c.Name, pattern, "\\") || EF.Functions.ILike(c.Number, pattern, "\\") || (c.CustomText != null && EF.Functions.ILike(c.CustomText, pattern, "\\"))
                || (c.Email != null && EF.Functions.ILike(c.Email, pattern, "\\")) || (c.City != null && EF.Functions.ILike(c.City, pattern, "\\")))
            .OrderBy(c => c.Name)
            .Take(max)
            .Select(c => new SearchHit(c.Name, c.Number + (c.City == null ? "" : " · " + c.City), "/crm/Customers/Details?id=" + c.Id, "users"))
            .ToListAsync(ct);

        var contacts = await db.Contact.AsNoTracking()
            .Where(c => EF.Functions.ILike(c.LastName, pattern, "\\") || EF.Functions.ILike(c.FirstName, pattern, "\\")
                || (c.Email != null && EF.Functions.ILike(c.Email, pattern, "\\")))
            .OrderBy(c => c.LastName)
            .Take(max)
            .Select(c => new SearchHit(c.FirstName + " " + c.LastName, "Ansprechpartner bei " + c.Customer!.Name, "/crm/Customers/Details?id=" + c.CustomerId + "&tab=contacts", "user"))
            .ToListAsync(ct);

        return [.. customers.Concat(contacts).Take(max)];
    }
}

/// <summary>A customer shared by a link (the role "Anonym"): the card with the address and the contact persons, never the history or the remarks.</summary>
public sealed class CustomerShare(CrmDbContext db) : IShareProvider
{
    public const string Type = "crm.customer";

    public string ResourceType => Type;

    public string Label => "Kundenkarte";

    public string Permission => CrmModule.Permissions.Read;

    public async Task<SharedResource?> LoadAsync(long resourceId, CancellationToken ct)
    {
        var c = await db.Customer.AsNoTracking().Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == resourceId, ct);
        if (c is null)
        {
            return null;
        }

        var address = string.Join(", ", new[] { c.Street, string.Join(' ', new[] { c.PostalCode, c.City }.Where(s => !string.IsNullOrWhiteSpace(s))), c.Country }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        var card = new SharedSection("Kontakt",
        [
            ("Kundennummer", c.Number),
            ("Art", Labels.Of(c.Kind)),
            ("E-Mail", c.Email),
            ("Telefon", c.Phone),
            ("Web", c.Website),
            ("Anschrift", address),
        ]);
        var contacts = new SharedSection("Ansprechpartner", [])
        {
            Columns = ["Name", "Funktion", "E-Mail", "Telefon"],
            Rows = [.. c.Contacts.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.LastName).Select(x => (IReadOnlyList<string?>)[x.FullName, x.Position, x.Email, x.Phone])],
        };
        return new SharedResource(c.Name, Labels.Of(c.Status), "users", c.Contacts.Count > 0 ? [card, contacts] : [card]);
    }
}

/// <summary>A text for a LIKE pattern: the wildcards of the text itself are escaped.</summary>
public static class Like
{
    public static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
