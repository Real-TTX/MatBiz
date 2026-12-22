using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Lists;

/// <summary>
/// The saved views of the one who acts (K-12): search, filters, sort and columns of a list under a name, one person's own in one company.
/// No right of its own: a view belongs to its person; the list itself checks the right of its module. Without a person or a company there
/// are no views.
/// </summary>
public sealed class SavedViewService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;

    internal SavedViewService(IBizHost host, KernelDbContext db)
    {
        _host = host;
        _db = db;
    }

    /// <summary>The person's views of <paramref name="listId"/>, in their order.</summary>
    public async Task<IReadOnlyList<SavedViewDto>> ListAsync(string listId, CancellationToken ct = default)
    {
        if (Owner() is not { } owner || string.IsNullOrEmpty(listId))
        {
            return [];
        }

        var rows = await _db.Set<SavedView>().AsNoTracking()
            .Where(v => v.OwnerId == owner && v.ListId == listId)
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Name).ThenBy(v => v.Id)
            .ToListAsync(ct);
        return [.. rows.Select(ToDto)];
    }

    /// <summary>All the person's views, by list and then in their order.</summary>
    public async Task<IReadOnlyList<SavedViewDto>> AllAsync(CancellationToken ct = default)
    {
        if (Owner() is not { } owner)
        {
            return [];
        }

        var rows = await _db.Set<SavedView>().AsNoTracking()
            .Where(v => v.OwnerId == owner)
            .OrderBy(v => v.ListId).ThenBy(v => v.SortOrder).ThenBy(v => v.Name).ThenBy(v => v.Id)
            .ToListAsync(ct);
        return [.. rows.Select(ToDto)];
    }

    /// <summary>One of the person's views; null when there is none with this id (or it is somebody else's).</summary>
    public async Task<SavedViewDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (Owner() is not { } owner)
        {
            return null;
        }

        var row = await _db.Set<SavedView>().AsNoTracking().FirstOrDefaultAsync(v => v.AppId == id && v.OwnerId == owner, ct);
        return row is null ? null : ToDto(row);
    }

    /// <summary>
    /// Creates a view (<see cref="SavedViewInput.Id"/> null; it goes to the end of the list's views) or changes one. As the default view the
    /// one before stops being the default, in the same transaction.
    /// </summary>
    /// <exception cref="BizException"><c>no_person</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>name_taken</c>, <c>not_found</c>.</exception>
    public async Task<SavedViewDto> SaveAsync(SavedViewInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var owner = Demand();
        var listId = input.ListId?.Trim() ?? string.Empty;
        var name = input.Name?.Trim() ?? string.Empty;
        if (listId.Length == 0)
        {
            throw new BizException("required", "lists.Error.ListRequired") { Field = nameof(SavedViewInput.ListId) };
        }

        if (listId.Length > SavedView.ListIdLength)
        {
            throw new BizException("too_long", "lists.Error.ListTooLong", SavedView.ListIdLength) { Field = nameof(SavedViewInput.ListId) };
        }

        if (name.Length == 0)
        {
            throw new BizException("required", "lists.Error.NameRequired") { Field = nameof(SavedViewInput.Name) };
        }

        if (name.Length > SavedView.NameLength)
        {
            throw new BizException("too_long", "lists.Error.NameTooLong", SavedView.NameLength) { Field = nameof(SavedViewInput.Name) };
        }

        var views = _db.Set<SavedView>();
        SavedView view;
        if (input.Id is { } id)
        {
            view = await views.FirstOrDefaultAsync(v => v.AppId == id && v.OwnerId == owner, ct)
                   ?? throw new BizException("not_found", "lists.Error.NotFound");
            listId = view.ListId;
        }
        else
        {
            var last = await views.Where(v => v.OwnerId == owner && v.ListId == listId).MaxAsync(v => (int?)v.SortOrder, ct);
            view = new SavedView { OwnerId = owner, ListId = listId, SortOrder = (last ?? 0) + 10 };
            views.Add(view);
        }

        var siblings = await views.Where(v => v.OwnerId == owner && v.ListId == listId && v.Id != view.Id).ToListAsync(ct);
        if (siblings.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BizException("name_taken", "lists.Error.NameTaken", name) { Field = nameof(SavedViewInput.Name) };
        }

        view.Name = name;
        view.Query = JsonSerializer.Serialize(Clean(input.Query), Json);
        view.Columns = [.. (input.Columns ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal)];
        await using var tx = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (input.IsDefault)
        {
            // the one before first: the index allows one default per person and list at any moment
            foreach (var before in siblings.Where(v => v.IsDefault))
            {
                before.IsDefault = false;
            }

            await _db.SaveChangesAsync(ct);
        }

        view.IsDefault = input.IsDefault;
        await _db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        return ToDto(view);
    }

    /// <summary>Deletes one of the person's views.</summary>
    /// <exception cref="BizException"><c>no_person</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var owner = Demand();
        var view = await _db.Set<SavedView>().FirstOrDefaultAsync(v => v.AppId == id && v.OwnerId == owner, ct)
                   ?? throw new BizException("not_found", "lists.Error.NotFound");
        _db.Remove(view);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Makes one of the person's views the default of its list (the one before stops being it).</summary>
    /// <exception cref="BizException"><c>no_person</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<SavedViewDto> SetDefaultAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        var view = await GetAsync(id, ct) ?? throw new BizException("not_found", "lists.Error.NotFound");
        return await SaveAsync(new SavedViewInput(view.Id, view.ListId, view.Name, view.Query, view.Columns, IsDefault: true), ct);
    }

    /// <summary>The view <paramref name="viewId"/> of the list when the person has it, without one the person's default view of the list; else null.</summary>
    public async Task<SavedViewDto?> ResolveAsync(string listId, Guid? viewId, CancellationToken ct = default)
    {
        var views = await ListAsync(listId, ct);
        return viewId is { } id ? views.FirstOrDefault(v => v.Id == id) : views.FirstOrDefault(v => v.IsDefault);
    }

    /// <summary>
    /// The request a list page shows: <paramref name="request"/> (what the address says) filled from the view it names, or from the person's
    /// default view when the address says nothing about the list. What the address says wins, name by name; a filter, sort or column the list
    /// no longer has is dropped. <see cref="ListViewState.Active"/> is the view that matches the result exactly.
    /// </summary>
    public async Task<ListViewState> ApplyAsync(ListRequest request, ListDefinitionDto definition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        var views = await ListAsync(definition.Id, ct);
        var basis = request.View is { } id
            ? views.FirstOrDefault(v => v.Id == id)
            : request.Stated ? null : views.FirstOrDefault(v => v.IsDefault);

        var effective = request;
        if (basis is not null)
        {
            var saved = Request(basis, definition);
            var filters = new Dictionary<string, string>(saved.Filters, StringComparer.Ordinal);
            foreach (var (name, value) in request.Filters)
            {
                filters[name] = value;
            }

            effective = request with
            {
                Search = request.Search ?? saved.Search,
                Filters = filters,
                Sort = request.Sort ?? saved.Sort,
                Descending = request.Sort is not null ? request.Descending : request.Descending ?? saved.Descending,
                Columns = request.Columns ?? saved.Columns,
                View = basis.Id,
            };
        }

        effective = effective with { Columns = ListAddress.KnownColumns(effective.Columns, definition) };
        var active = basis is not null && Same(effective, basis, definition) ? basis : views.FirstOrDefault(v => Same(effective, v, definition));
        return new ListViewState(effective, active, views);
    }

    /// <summary>A saved view as a request of its list: what the list no longer offers is dropped.</summary>
    public static ListRequest Request(SavedViewDto view, ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(definition);
        var read = ListAddress.Read(view.Query.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal), definition);
        return read with { Columns = ListAddress.KnownColumns(view.Columns, definition), View = view.Id, Page = 1, Stated = true };
    }

    /// <summary>Whether <paramref name="request"/> shows exactly what <paramref name="view"/> shows (search, filters, sort, direction, columns).</summary>
    private static bool Same(ListRequest request, SavedViewDto view, ListDefinitionDto definition)
    {
        var saved = Request(view, definition);
        return string.Equals(request.Search?.Trim() ?? string.Empty, saved.Search?.Trim() ?? string.Empty, StringComparison.Ordinal)
               && request.Filters.Count == saved.Filters.Count
               && request.Filters.All(f => saved.Filters.TryGetValue(f.Key, out var v) && v == f.Value)
               && ListAddress.SortOf(request, definition) == ListAddress.SortOf(saved, definition)
               && ListAddress.DescendingOf(request, definition) == ListAddress.DescendingOf(saved, definition)
               && ListAddress.ColumnsOf(request, definition).SequenceEqual(ListAddress.ColumnsOf(saved, definition), StringComparer.Ordinal);
    }

    private static Dictionary<string, string> Clean(IReadOnlyDictionary<string, string>? query) =>
        (query ?? new Dictionary<string, string>())
        .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value)
                    && p.Key is not (ListAddress.Page or ListAddress.PageSize or ListAddress.View or ListAddress.Columns))
        .ToDictionary(p => p.Key.Trim(), p => p.Value.Trim(), StringComparer.Ordinal);

    private static SavedViewDto ToDto(SavedView view) => new(
        view.AppId,
        view.ListId,
        view.Name,
        JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrEmpty(view.Query) ? "{}" : view.Query, Json) ?? [],
        [.. view.Columns],
        view.IsDefault,
        view.SortOrder);

    private long? Owner() => _host.Actor is { PersonId: { } person, CompanyId: not null } ? person : null;

    private long Demand()
    {
        if (_host.Actor.PersonId is not { } person)
        {
            throw new BizException("no_person", "lists.Error.NoPerson");
        }

        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        return person;
    }
}
