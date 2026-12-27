using System.Collections.Concurrent;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The terms of the actor's company (K-06): the industry the company chose renames texts of the interface (<c>"contacts.Title": "Gäste"</c>),
/// per language, for as long as it is the company's. It lies over the text catalogue: in a request (the host's pipeline,
/// <see cref="PrepareAsync"/> and <see cref="Use"/>) and in every <see cref="IBizHost.RunAs"/>, so <c>Text.T</c>, <c>Text.In</c> and the
/// localizer <c>L</c> say the company's word. Keys of the API, rights and events never change.
/// </summary>
public interface IEditionTerms
{
    /// <summary>The term of <paramref name="key"/> in <paramref name="language"/> for the actor's company; null when its industry has none.</summary>
    string? Find(string key, string language);

    /// <summary>Reads the industry of the actor's company into memory (once per company), so <see cref="Use"/> asks no database.</summary>
    Task PrepareAsync(CancellationToken ct = default);

    /// <summary>Lays the terms of the actor's company over the text catalogue for the flow of the caller until the result is disposed.</summary>
    IDisposable Use();
}

/// <summary>
/// The industry of every company the process has seen (company → id; empty for "own choice", null for none chosen): read once per company,
/// replaced when an industry is applied; one process (one container) is the only writer. A restore forgets everything (K-19).
/// </summary>
internal sealed class EditionState(IServiceScopeFactory scopes) : IDatabaseCache
{
    private readonly ConcurrentDictionary<long, string?> _byCompany = new();

    /// <summary>The industry of <paramref name="companyId"/>, read from the database the first time (synchronously, for the text overlay).</summary>
    public string? EditionOf(long companyId)
    {
        if (_byCompany.TryGetValue(companyId, out var id))
        {
            return id;
        }

        using var scope = scopes.CreateScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId)))
        {
            id = scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<CompanyEdition>().AsNoTracking().Select(e => e.EditionId).FirstOrDefault();
        }

        return _byCompany.GetOrAdd(companyId, id);
    }

    /// <summary>The industry of <paramref name="companyId"/>, read from the database the first time.</summary>
    public async Task<string?> EditionOfAsync(long companyId, CancellationToken ct)
    {
        if (_byCompany.TryGetValue(companyId, out var id))
        {
            return id;
        }

        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId)))
        {
            id = await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<CompanyEdition>().AsNoTracking().Select(e => e.EditionId).FirstOrDefaultAsync(ct);
        }

        return _byCompany.GetOrAdd(companyId, id);
    }

    /// <summary>The company <paramref name="companyId"/> chose <paramref name="editionId"/> (empty: own choice).</summary>
    public void Set(long companyId, string editionId) => _byCompany[companyId] = editionId;

    /// <summary>The industry of <paramref name="companyId"/> is read again: another process may have applied one.</summary>
    public void Forget(long companyId) => _byCompany.TryRemove(companyId, out _);

    public void Clear() => _byCompany.Clear();
}

/// <summary>The terms of one company, asked lazily: the overlay of the text catalogue while the flow acts in that company.</summary>
internal sealed class CompanyTerms(EditionState state, EditionCatalog catalog, long companyId) : ITextOverlay
{
    public string? Find(string key, string language) =>
        state.EditionOf(companyId) is { Length: > 0 } id ? catalog.Find(id)?.Term(key, language) : null;
}

/// <summary>Lays the terms of the actor's company over the text catalogue whenever a host acts as someone (<see cref="ActorScope"/>).</summary>
internal sealed class EditionTermsListener(EditionState state, EditionCatalog catalog) : IActorScopeListener
{
    public IDisposable? Enter(BizActor actor) =>
        TextCatalog.UseOverlay(actor.CompanyId is { } company ? new CompanyTerms(state, catalog, company) : null);
}

/// <summary><see cref="IEditionTerms"/> for the actor of <see cref="IBizHost"/>.</summary>
internal sealed class EditionTermsService(IBizHost host, EditionState state, EditionCatalog catalog) : IEditionTerms
{
    public string? Find(string key, string language) =>
        host.Actor.CompanyId is { } company ? new CompanyTerms(state, catalog, company).Find(key, BizLanguages.Normalize(language)) : null;

    public async Task PrepareAsync(CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is { } company)
        {
            await state.EditionOfAsync(company, ct);
        }
    }

    public IDisposable Use() =>
        TextCatalog.UseOverlay(host.Actor.CompanyId is { } company ? new CompanyTerms(state, catalog, company) : null);
}
