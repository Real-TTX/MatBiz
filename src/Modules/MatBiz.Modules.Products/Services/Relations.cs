using MatBiz.Modules.Products.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

public sealed record RelationInput(long RelatedId, RelationKind Kind);

/// <summary>Accessories, alternatives and spare parts of an article: another article, never the article itself, each pair once per kind.</summary>
public sealed class RelationService(ProductsDbContext db)
{
    public Task<List<ProductRelation>> OfAsync(long productId, CancellationToken ct = default)
        => db.ProductRelation.AsNoTracking().Include(r => r.Related).Where(r => r.ProductId == productId).OrderBy(r => r.Kind).ThenBy(r => r.Related!.Name).ToListAsync(ct);

    /// <summary>The articles this one is an accessory, alternative or spare part of.</summary>
    public Task<List<ProductRelation>> UsedByAsync(long productId, CancellationToken ct = default)
        => db.ProductRelation.AsNoTracking().Include(r => r.Product).Where(r => r.RelatedId == productId).OrderBy(r => r.Kind).ThenBy(r => r.Product!.Name).ToListAsync(ct);

    public async Task<ChangeResult<ProductRelation>> AddAsync(long productId, RelationInput input, CancellationToken ct = default)
    {
        if (!await db.Product.AnyAsync(p => p.Id == productId, ct))
        {
            return ChangeResult<ProductRelation>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        if (input.RelatedId == productId)
        {
            return ChangeResult<ProductRelation>.Fail(nameof(RelationInput.RelatedId), "Ein Artikel gehört nicht zu sich selbst.");
        }

        if (!await db.Product.AnyAsync(p => p.Id == input.RelatedId, ct))
        {
            return ChangeResult<ProductRelation>.Fail(nameof(RelationInput.RelatedId), "Bitte wähle einen Artikel aus der Liste.");
        }

        if (await db.ProductRelation.AnyAsync(r => r.ProductId == productId && r.RelatedId == input.RelatedId && r.Kind == input.Kind, ct))
        {
            return ChangeResult<ProductRelation>.Fail(nameof(RelationInput.RelatedId), "Diese Beziehung gibt es schon.");
        }

        var relation = new ProductRelation { ProductId = productId, RelatedId = input.RelatedId, Kind = input.Kind };
        db.ProductRelation.Add(relation);
        await db.SaveChangesAsync(ct);
        return ChangeResult<ProductRelation>.Ok(relation);
    }

    public async Task<bool> RemoveAsync(long productId, long relationId, CancellationToken ct = default)
    {
        var relation = await db.ProductRelation.FirstOrDefaultAsync(r => r.Id == relationId && r.ProductId == productId, ct);
        if (relation is null)
        {
            return false;
        }

        db.ProductRelation.Remove(relation);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
