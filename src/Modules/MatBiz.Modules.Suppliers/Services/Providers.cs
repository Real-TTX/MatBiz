using MatBiz.Modules.Suppliers.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Services;

/// <summary>The tile of the dashboard: how many active suppliers, and how many are blocked.</summary>
public sealed class SupplierTile(SuppliersDbContext db) : IDashboardTile
{
    public string? Permission => SuppliersModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var active = await db.Supplier.CountAsync(s => s.Status == SupplierStatus.Active, ct);
        var blocked = await db.Supplier.CountAsync(s => s.Status == SupplierStatus.Blocked, ct);
        var note = blocked == 0 ? "keiner gesperrt" : $"{Fmt.Integer(blocked)} gesperrt";
        return new DashboardTileValue("Aktive Lieferanten", Fmt.Integer(active), note, "building", "/suppliers", blocked > 0 ? "warn" : null, Order: 30);
    }
}

/// <summary>The global search finds suppliers by name, number, e-mail, city and our customer number there.</summary>
public sealed class SupplierSearch(SuppliersDbContext db) : ISearchProvider
{
    public string Title => "Lieferanten";

    public string? Permission => SuppliersModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        return await db.Supplier.AsNoTracking()
            .Where(s => EF.Functions.ILike(s.Name, pattern, "\\") || EF.Functions.ILike(s.Number, pattern, "\\") || (s.CustomText != null && EF.Functions.ILike(s.CustomText, pattern, "\\"))
                || (s.Email != null && EF.Functions.ILike(s.Email, pattern, "\\")) || (s.City != null && EF.Functions.ILike(s.City, pattern, "\\"))
                || (s.CustomerAccount != null && EF.Functions.ILike(s.CustomerAccount, pattern, "\\")))
            .OrderBy(s => s.Name)
            .Take(max)
            .Select(s => new SearchHit(s.Name, s.Number + (s.City == null ? "" : " · " + s.City), "/suppliers/Details?id=" + s.Id, "building"))
            .ToListAsync(ct);
    }
}

/// <summary>A supplier shared by a link (the role "Anonym"): the contact card, never the prices, the block reason or the remarks.</summary>
public sealed class SupplierShare(SuppliersDbContext db) : IShareProvider
{
    public const string Type = "suppliers.supplier";

    public string ResourceType => Type;

    public string Label => "Lieferantenkarte";

    public string Permission => SuppliersModule.Permissions.Read;

    public async Task<SharedResource?> LoadAsync(long resourceId, CancellationToken ct)
    {
        var s = await db.Supplier.AsNoTracking().FirstOrDefaultAsync(x => x.Id == resourceId, ct);
        if (s is null)
        {
            return null;
        }

        var card = new SharedSection("Kontakt",
        [
            ("Lieferantennummer", s.Number),
            ("Ansprechpartner", s.ContactName),
            ("E-Mail", s.Email),
            ("Telefon", s.Phone),
            ("Web", s.Website),
            ("Anschrift", Address(s)),
            ("USt-IdNr.", s.VatId),
        ]);
        return new SharedResource(s.Name, Labels.Of(s.Status), "building", [card]);
    }

    public static string Address(Supplier s)
        => string.Join(", ", new[] { s.Street, string.Join(' ', new[] { s.PostalCode, s.City }.Where(x => !string.IsNullOrWhiteSpace(x))), s.Country }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
}
