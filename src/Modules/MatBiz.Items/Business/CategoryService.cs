using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Items.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// The categories of items of the actor's company (port of the categories of generation 2's <c>ProductService</c>): a tree over the parent,
/// the name unique among siblings, never below itself. Deleting one keeps its items (without a category) and moves its subcategories up.
/// </summary>
public sealed class CategoryService
{
    private readonly ItemContext _context;

    internal CategoryService(ItemContext context)
    {
        _context = context;
    }

    /// <summary>The categories in the order of the tree (each parent before its children, siblings by order and name), with their depth.</summary>
    public async Task<IReadOnlyList<CategoryDto>> TreeAsync(CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        _context.Demand(ItemsModule.Read);
        var rows = await _context.Db.ItemCategory.AsNoTracking().ToListAsync(ct);
        var counts = await _context.Db.Item.Where(i => i.CategoryId != null).GroupBy(i => i.CategoryId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var byId = rows.ToDictionary(r => r.Id);
        var tree = CategoryTree.Order([.. rows.Select(r => new CategoryRow(r.Id, r.AppId, r.ParentId, r.Name, r.SortOrder))]);
        return [.. tree.Select(t =>
        {
            var row = byId[t.Row.Id];
            var parent = row.ParentId is { } p && byId.TryGetValue(p, out var up) ? up.AppId : (Guid?)null;
            return new CategoryDto(row.AppId, row.Name, row.Description, parent, row.SortOrder, t.Depth, counts.GetValueOrDefault(row.Id), row.Revision);
        })];
    }

    /// <summary>One category; null when there is none.</summary>
    public async Task<CategoryDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        (await TreeAsync(ct)).FirstOrDefault(c => c.Id == id);

    /// <summary>Creates (<see cref="CategoryInput.Id"/> null or unknown to a client that chose it) or changes a category.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>name_taken</c>,
    /// <c>unknown_category</c>, <c>below_itself</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<CategoryDto> SaveAsync(CategoryInput input, long? revision = null, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(ItemsModule.Write);
        _ = _context.Company;
        var db = _context.Db;
        var name = ItemService.Clean(input.Name) ?? throw ItemService.Error("required", "items.Error.NameRequired", nameof(CategoryInput.Name));
        if (name.Length > ItemCategory.NameLength)
        {
            throw ItemService.Error("too_long", "items.Error.TooLong", nameof(CategoryInput.Name), ItemCategory.NameLength);
        }

        var description = ItemService.Clean(input.Description);
        if (description is not null && description.Length > ItemCategory.DescriptionLength)
        {
            throw ItemService.Error("too_long", "items.Error.TooLong", nameof(CategoryInput.Description), ItemCategory.DescriptionLength);
        }

        // one change of the tree at a time: two moves at once could put two categories below each other, two saves take the same name
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<ItemCategory>(ct);
        ItemCategory category;
        if (input.Id is { } id && !create)
        {
            category = await db.ItemCategory.FirstOrDefaultAsync(c => c.AppId == id, ct) ?? throw new BizException("not_found", "items.Error.CategoryNotFound");
            db.ExpectRevision(category, revision);
        }
        else
        {
            category = new ItemCategory { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
            db.ItemCategory.Add(category);
        }

        long? parentId = null;
        if (input.ParentId is { } parent)
        {
            var all = await db.ItemCategory.AsNoTracking().Select(c => new { c.Id, c.AppId, c.ParentId }).ToListAsync(ct);
            var up = all.FirstOrDefault(c => c.AppId == parent) ?? throw ItemService.Error("unknown_category", "items.Error.Category", nameof(CategoryInput.ParentId));
            var parents = all.ToDictionary(c => c.Id, c => c.ParentId);

            // walking up from the parent: meeting the category itself means it would stand below itself
            var seen = new HashSet<long>();
            for (long? current = up.Id; current is { } c && seen.Add(c); current = parents.GetValueOrDefault(c))
            {
                if (c == category.Id || up.AppId == category.AppId)
                {
                    throw ItemService.Error("below_itself", "items.Error.BelowItself", nameof(CategoryInput.ParentId));
                }
            }

            parentId = up.Id;
        }

        if (await db.ItemCategory.AnyAsync(c => c.Name == name && c.ParentId == parentId && c.AppId != category.AppId, ct))
        {
            throw ItemService.Error("name_taken", "items.Error.CategoryTaken", nameof(CategoryInput.Name));
        }

        category.Name = name;
        category.Description = description;
        category.ParentId = parentId;
        category.SortOrder = input.SortOrder;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await GetAsync(category.AppId, ct))!;
    }

    /// <summary>
    /// Deletes a category softly: its items stay without a category, its subcategories move up to its parent. When one of them has the name of
    /// a category there, nothing is deleted.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>name_taken</c>.</exception>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(ItemsModule.Delete);
        _ = _context.Company;
        var db = _context.Db;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<ItemCategory>(ct);
        var category = await db.ItemCategory.FirstOrDefaultAsync(c => c.AppId == id, ct) ?? throw new BizException("not_found", "items.Error.CategoryNotFound");
        var children = await db.ItemCategory.Where(c => c.ParentId == category.Id).ToListAsync(ct);
        var names = children.Select(c => c.Name).ToList();
        if (await db.ItemCategory.Where(c => c.ParentId == category.ParentId && c.Id != category.Id && names.Contains(c.Name)).Select(c => c.Name).FirstOrDefaultAsync(ct) is { } taken)
        {
            throw new BizException("name_taken", "items.Error.CategoryChildTaken", taken);
        }

        foreach (var item in await db.Item.Where(i => i.CategoryId == category.Id).ToListAsync(ct))
        {
            item.CategoryId = null;
            await new ItemService(_context).PublishChangedAsync(item, ct);
        }

        // first the category, then its children: one of them may have its name. The state itself, not Remove: EF would cut the children off from
        // a category it takes for gone and save them as roots first, where their names may be taken
        category.UpdateState = UpdateState.Deleted;
        await db.SaveChangesAsync(ct);
        foreach (var child in children)
        {
            child.ParentId = category.ParentId;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

/// <summary>A category as the tree needs it.</summary>
internal sealed record CategoryRow(long Id, Guid AppId, long? ParentId, string Name, int SortOrder);

/// <summary>The order of a tree of categories and what lies below each.</summary>
internal static class CategoryTree
{
    /// <summary>
    /// The categories in the order of the tree with their depth; one whose parent is gone counts as a root, and so does the first of a circle (no
    /// category is ever left out, so a wrong tree can be put right).
    /// </summary>
    public static IReadOnlyList<(CategoryRow Row, int Depth)> Order(IReadOnlyList<CategoryRow> rows)
    {
        var ids = rows.Select(r => r.Id).ToHashSet();
        var children = rows.ToLookup(r => r.ParentId is { } p && ids.Contains(p) ? p : (long?)null);
        var result = new List<(CategoryRow, int)>();
        var seen = new HashSet<long>();
        void Add(long? parent, int depth)
        {
            foreach (var row in children[parent].OrderBy(r => r.SortOrder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (seen.Add(row.Id))
                {
                    result.Add((row, depth));
                    Add(row.Id, depth + 1);
                }
            }
        }

        Add(null, 0);
        foreach (var row in rows.OrderBy(r => r.SortOrder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (seen.Add(row.Id))
            {
                result.Add((row, 0));
                Add(row.Id, 1);
            }
        }

        return result;
    }

    /// <summary>For every category (by its <c>AppId</c>) the inner ids of itself and every category below it.</summary>
    public static IReadOnlyDictionary<Guid, List<long>> Below(IReadOnlyList<CategoryRow> rows)
    {
        var children = rows.ToLookup(r => r.ParentId);
        var result = new Dictionary<Guid, List<long>>();
        foreach (var row in rows)
        {
            var ids = new List<long>();
            var stack = new Stack<long>([row.Id]);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (ids.Contains(id))
                {
                    continue;
                }

                ids.Add(id);
                foreach (var child in children[id])
                {
                    stack.Push(child.Id);
                }
            }

            result[row.AppId] = ids;
        }

        return result;
    }
}
