using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Settings;

/// <summary>The app of the settings tests: the API of the settings under <c>/api/apps/v1</c> (K-16 mounts it in the product).</summary>
public sealed class SettingsFactory : BizFactory
{
    public SettingsFactory()
        : base(services => services.AddSingleton<IStartupFilter, SettingsApiEndpoints>())
    {
    }

    /// <summary>A new company with a person of its own who may change its settings (<see cref="KernelRights.SettingsManage"/>).</summary>
    public async Task<(TestCompany Company, BizActor Manager)> CompanyAsync(string name, params string[] rights)
    {
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var company = await CreateCompanyAsync($"{name} {Guid.NewGuid().ToString("N")[..8]}", person);
        return (company, TestActors.Person(company.Id, rights.Length == 0 ? [KernelRights.SettingsManage] : rights) with { PersonId = person });
    }

    /// <summary>Saves <paramref name="values"/> of <paramref name="moduleId"/> on <paramref name="level"/> as <paramref name="actor"/> and asserts that it worked.</summary>
    public Task<SettingsFormDto> SaveAsync(BizActor actor, string moduleId, SettingScope level, Dictionary<string, string?> values, params string[] clear) =>
        AsAsync(actor, async sp =>
        {
            var result = await sp.GetRequiredService<SettingsService>().SaveAsync(moduleId, level, new SettingsInput(values, clear));
            Assert.True(result.Saved, string.Join(", ", result.Errors.Select(e => $"{e.Key}: {e.Value.TextKey}")));
            return result.Form!;
        });

    /// <summary>The rows of <c>kernel.Setting</c> of <paramref name="moduleId"/>, straight from the table.</summary>
    internal Task<List<Setting>> RowsAsync(string moduleId) =>
        AsAsync(TestActors.System(null), sp => sp.GetRequiredService<KernelDbContext>().Set<Setting>().AsNoTracking().Where(s => s.ModuleId == moduleId).ToListAsync());

    /// <summary>Mounts <see cref="SettingsApi"/> under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class SettingsApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/settings", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => SettingsApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The test classes that share one <see cref="SettingsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SettingsCollection : ICollectionFixture<SettingsFactory>
{
    public const string Name = "settings";
}
