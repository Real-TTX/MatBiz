using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Rights;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>The services of K-04 in a scope, and small helpers of its tests.</summary>
internal static class RightsKit
{
    public static RoleService Roles(IServiceProvider sp) => sp.GetRequiredService<RoleService>();

    public static PeopleService People(IServiceProvider sp) => sp.GetRequiredService<PeopleService>();

    public static ApiKeyService Keys(IServiceProvider sp) => sp.GetRequiredService<ApiKeyService>();

    public static IRightsResolver Resolver(IServiceProvider sp) => sp.GetRequiredService<IRightsResolver>();

    /// <summary>The role <paramref name="key"/> of the company, as an administrator sees it.</summary>
    public static async Task<RoleDto> RoleAsync(BizFactory app, long companyId, string key) =>
        (await app.AsAsync(TestActors.Admin(companyId), sp => Roles(sp).ListAsync())).Single(r => r.Key == key);

    /// <summary>The rights of <paramref name="personId"/> in <paramref name="companyId"/>, by key, without those of the product's modules (<see cref="ProductModules"/>).</summary>
    public static async Task<IReadOnlyList<string>> RightsAsync(BizFactory app, long personId, long companyId, bool isAdmin = false) =>
        [.. ProductModules.Without(await app.AsAsync(TestActors.System(null), sp => Resolver(sp).ResolveAsync(personId, companyId, isAdmin))).Order(StringComparer.Ordinal)];
}
