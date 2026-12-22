using MatBiz.Contracts;

namespace MatBiz.Web.Api;

/// <summary>
/// The rules of every module's endpoint that changes a record (K-16, docs/API.md):
/// <list type="bullet">
/// <item><c>PUT</c> and <c>DELETE</c> carry the <c>revision</c> the client saw in their body; when the service finds another one stored
/// (<see cref="BizConflictException"/>), <see cref="ChangeAsync{TCurrent}"/> answers <c>409 conflict</c> with <c>current</c>, the record as its
/// <c>GET</c> answers it now, and nothing is saved.</item>
/// <item><c>POST</c> creates; its body may carry the <c>id</c> the client chose (a uuid). When that id exists already,
/// <see cref="CreateAsync{T}"/> answers the record that exists (<c>200</c>) instead of an error, so creating can be sent again even after the 24
/// hours of <c>Idempotency-Key</c>.</item>
/// <item>An action on a document is <c>POST …/{appId}/actions/{action}</c>; which actions are allowed now says the record (<c>Actions</c>).</item>
/// </list>
/// </summary>
public static class ApiRevision
{
    /// <summary>Runs <paramref name="change"/>; a conflict answers <c>409</c> with what <paramref name="current"/> reads now.</summary>
    /// <typeparam name="TCurrent">The DTO of the module's <c>GET</c>.</typeparam>
    public static async Task<IResult> ChangeAsync<TCurrent>(Func<Task<IResult>> change, Func<Task<TCurrent?>> current)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(current);
        try
        {
            return await change();
        }
        catch (BizConflictException ex)
        {
            return ApiProblems.FromException(ex, await current());
        }
    }

    /// <summary>
    /// Creates a record unless the client's <paramref name="id"/> exists already: then <c>200</c> with that record, else <c>201</c> with the new
    /// one at <paramref name="location"/>.
    /// </summary>
    /// <typeparam name="T">The DTO of the module's <c>GET</c>.</typeparam>
    /// <param name="id">The id the client chose; null to let the server choose.</param>
    /// <param name="find">Reads a record by id (null when there is none).</param>
    /// <param name="create">Creates the record (with <paramref name="id"/> when given).</param>
    /// <param name="location">The address of the new record, relative to the API.</param>
    public static async Task<IResult> CreateAsync<T>(Guid? id, Func<Guid, Task<T?>> find, Func<Task<T>> create, Func<T, string> location)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(location);
        if (id is { } given && given != Guid.Empty && await find(given) is { } existing)
        {
            return Results.Ok(existing);
        }

        try
        {
            var created = await create();
            return Results.Created(location(created), created);
        }
        catch (Exception) when (id is { } same && same != Guid.Empty)
        {
            // the same create came at the same moment and won: answer its record; any other failure stays one
            if (await find(same) is { } raced)
            {
                return Results.Ok(raced);
            }

            throw;
        }
    }
}
