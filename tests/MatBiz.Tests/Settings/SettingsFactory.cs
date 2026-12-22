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
    /// <summary>A setting of the kernel for the company, as a package of the kernel adds one (<see cref="KernelSettings.AddKernelSetting"/>).</summary>
    public const string Region = "test.region";

    public SettingsFactory()
        : base(services => services.AddKernelSetting(
            new SettingDefinition(Region, "test.Setting.Region", SettingType.Text) { Default = "Nord", Max = 64, Scope = SettingScope.Company }))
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
}

/// <summary>The test classes that share one <see cref="SettingsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SettingsCollection : ICollectionFixture<SettingsFactory>
{
    public const string Name = "settings";
}
