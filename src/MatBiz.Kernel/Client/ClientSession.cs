using System.Reflection;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Client;

/// <summary>What a client learns about itself (<c>GET me</c>, K-16).</summary>
public interface IClientSession
{
    /// <summary>
    /// Person, device, server, the companies of the key and, for the company of the actor, its rights, the modules that are on and that the
    /// person may use (it has a right of the module, or the module declares none) and their features (those with a condition only when it says yes).
    /// </summary>
    Task<MeDto> MeAsync(CancellationToken ct = default);
}

/// <summary><see cref="IClientSession"/> over the accounts, the companies, the register of the modules and the rights of the actor.</summary>
internal sealed class ClientSession(
    IBizHost host,
    IAccounts accounts,
    CompanyMemberService members,
    ICompanyReader companies,
    IModules modules,
    IRightCatalog rights,
    IEnumerable<IDevices> devices) : IClientSession
{
    /// <summary>The name of the server.</summary>
    public const string ServerName = "MatBiz";

    private static readonly string ServerVersion =
        typeof(ClientSession).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "local";

    public async Task<MeDto> MeAsync(CancellationToken ct = default)
    {
        var actor = host.Actor;
        var language = actor.Language;

        MePersonDto? person = null;
        IReadOnlyList<MeCompanyChoiceDto> choices = [];
        if (actor.PersonId is { } personId)
        {
            if ((await accounts.FindAsync([personId], ct)).FirstOrDefault() is { } found)
            {
                person = new MePersonDto(found.AppId, found.Name, found.Email, language, actor.TimeZone);
            }

            choices = [.. (await members.ChoicesAsync(personId, actor.IsAdmin, ct)).Select(c => new MeCompanyChoiceDto(c.Id, c.Name))];
        }

        MeCompanyDto? company = null;
        if (actor.CompanyId is not null)
        {
            var current = await companies.CurrentAsync(ct);
            company = new MeCompanyDto(current.Id, current.Name, current.Country, current.Currency) { SmallBusiness = current.SmallBusiness };
            if (actor.PersonId is null)
            {
                // a key of another program works in its one company
                choices = [new MeCompanyChoiceDto(current.Id, current.Name)];
            }
        }

        var device = devices.FirstOrDefault()?.Current is { } d ? new MeDeviceDto(d.Id, d.Client, d.DeviceName) : null;

        var companyId = actor.CompanyId;
        var granted = (actor.IsAdmin ? rights.KeysOf(companyId) : actor.Rights.Where(r => rights.KeysOf(companyId).Contains(r)))
            .Order(StringComparer.Ordinal)
            .ToList();
        var visible = modules.On(companyId)
            .Where(m => !m.Of<RightDefinition>().Any() || m.Of<RightDefinition>().Any(r => actor.Has(r.Key)))
            .ToList();
        var ids = visible.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var available = (await modules.FeaturesAsync(companyId, ct)).ToHashSet(StringComparer.Ordinal);
        var features = modules.Contributions<FeatureDefinition>(companyId)
            .Where(f => ids.Contains(f.ModuleId) && available.Contains(f.Name))
            .Select(f => f.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return new MeDto(
            person,
            device,
            new MeServerDto(ServerName, ServerVersion, host.Clock.GetUtcNow()),
            choices,
            company,
            granted,
            [.. visible.Select(m => new MeModuleDto(m.Id, Text.In(language, m.Module.NameKey), m.Module.Area.ToString().ToLowerInvariant(), m.Module.Icon, m.Module.Order))],
            features);
    }
}
