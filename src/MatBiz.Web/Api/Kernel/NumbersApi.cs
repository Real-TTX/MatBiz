using MatBiz.Contracts;
using MatBiz.Contracts.Numbers;
using MatBiz.Kernel.Numbers;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The number ranges of the actor's company in the client API (K-08), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts
/// every file of <c>Api/Kernel</c> on: the same service as <c>/Settings/Numbers</c>. Every member reads; a change needs
/// <c>kernel.numbers.manage</c> and takes the revision of the company's pattern the client saw as <c>?revision=</c>. No endpoint hands out a
/// number: only the action of a module does.
/// </summary>
public static class NumbersApi
{
    /// <summary>
    /// Maps <c>GET numbers</c>, <c>GET numbers/{key}</c> and <c>PUT numbers/{key}</c> (body <see cref="NumberRangeInput"/>: pattern and the
    /// counter to go on at). Problems: 403 <c>forbidden</c>, 404 <c>not_found</c> or <c>no_company</c>, 409 <c>conflict</c> (with the current
    /// revision), 422 <c>invalid</c> (field <c>Pattern</c> or <c>Next</c>), <c>numbers_back</c> or
    /// <c>numbers_gap</c> (the jump would leave numbers out after a document was issued: send <c>skipTo</c> with the same value to do it).
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/numbers", (NumberRangeService numbers, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await numbers.ListAsync(ct))));

        api.MapGet("/numbers/{key}", (string key, NumberRangeService numbers, CancellationToken ct) => CompanyApi.Run(async () =>
            await numbers.GetAsync(key, ct) is { } range ? Results.Ok(range) : throw NotFound(key)));

        api.MapPut("/numbers/{key}", (string key, NumberRangeInput input, long? revision, NumberRangeService numbers, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await numbers.SaveAsync(key, input, revision, ct))));

        return api;
    }

    private static BizException NotFound(string key) => new("not_found", "numbers.Error.Unknown", key);
}
