using MatBiz.Contracts;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary>
/// The app of the client API's tests: the test modules <c>alpha</c> (core) and <c>beta</c> (extension, requires alpha) with their things, the
/// records of <c>GET changes</c> for both (<see cref="ThingRecords"/>; beta's need <see cref="BetaModule.Write"/>) and an API of alpha's things
/// under <c>/api/apps/v1/alpha/things</c> that follows the rules of every module (<see cref="ApiRevision"/>).
/// </summary>
public sealed class ClientFactory : BizFactory
{
    public ClientFactory()
        : this(new ModuleProbe(), new ThingGate())
    {
    }

    private ClientFactory(ModuleProbe probe, ThingGate gate)
        : base(services =>
        {
            services.AddSingleton(probe);
            services.AddSingleton(gate);
            services.AddBizModule(new AlphaModule());
            services.AddBizModule(new BetaModule());
            services.AddChangeRecords<AlphaThingRecords>();
            services.AddChangeRecords<BetaThingRecords>();
            services.AddScoped<ThingService>();
            services.AddSingleton<IModuleApi, AlphaThingsApi>();
        })
    {
        Probe = probe;
        Gate = gate;
    }

    /// <summary>What the test modules saw and are told.</summary>
    public ModuleProbe Probe { get; }

    /// <summary>Holds a call that makes a thing of alpha.</summary>
    public ThingGate Gate { get; }

    /// <summary>Makes things in alpha (or beta) as <paramref name="actor"/>; returns their ids.</summary>
    internal Task<List<Guid>> AddThingsAsync(BizActor actor, int count, bool inBeta = false, string title = "Ding") =>
        AsAsync(actor, async sp =>
        {
            BizDbContext db = inBeta ? sp.GetRequiredService<BetaDbContext>() : sp.GetRequiredService<AlphaDbContext>();
            var things = Enumerable.Range(1, count).Select(i => new Thing { Title = $"{title} {i}" }).ToList();
            db.AddRange(things);
            await db.SaveChangesAsync();
            return things.Select(t => t.AppId).ToList();
        });

    /// <summary>Changes the title of a thing of alpha as <paramref name="actor"/>.</summary>
    internal Task RenameAsync(BizActor actor, Guid id, string title) => AsAsync(actor, async sp =>
    {
        var db = sp.GetRequiredService<AlphaDbContext>();
        (await db.Thing.SingleAsync(t => t.AppId == id)).Title = title;
        await db.SaveChangesAsync();
    });

    /// <summary>Deletes a thing of alpha as <paramref name="actor"/>.</summary>
    internal Task DeleteAsync(BizActor actor, Guid id) => AsAsync(actor, async sp =>
    {
        var db = sp.GetRequiredService<AlphaDbContext>();
        db.Remove(await db.Thing.SingleAsync(t => t.AppId == id));
        await db.SaveChangesAsync();
    });

    /// <summary>The things of alpha with this title (deleted ones left out).</summary>
    internal Task<int> CountAsync(BizActor actor, string title) =>
        AsAsync(actor, sp => sp.GetRequiredService<AlphaDbContext>().Thing.CountAsync(t => t.Title == title));
}

/// <summary>The test classes that share one <see cref="ClientFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ClientCollection : ICollectionFixture<ClientFactory>
{
    public const string Name = "client";
}

/// <summary>
/// Holds the call that makes a thing of a certain title once the thing is saved and before it answers, until the test lets it go on: the time in
/// which a client gives up.
/// </summary>
public sealed class ThingGate
{
    private Stop? _stop;

    /// <summary>Holds the next call that makes a thing named <paramref name="title"/>.</summary>
    public Stop Hold(string title) => _stop = new Stop(title);

    internal async Task PassAsync(string title, CancellationToken ct)
    {
        if (_stop is { } stop && stop.Title == title && Interlocked.CompareExchange(ref _stop, null, stop) == stop)
        {
            stop.Reached.TrySetResult();
            await stop.Go.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            stop.Cancelled.TrySetResult(ct.IsCancellationRequested);
        }

        // as whoever reads the answer from the database now
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>One held call: it got here, it may go on, and whether it was told to stop meanwhile.</summary>
    public sealed class Stop(string title)
    {
        public string Title { get; } = title;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Go { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>A thing as the API answers it.</summary>
public sealed record ThingDto(Guid Id, string Title, long Revision);

/// <summary>A thing as a client sends it: the id it chose (create), the title, the revision it saw (change, delete).</summary>
public sealed record ThingInput(Guid? Id, string? Title, long? Revision);

/// <summary>The things of alpha for <c>GET changes</c>: for every member.</summary>
internal sealed class AlphaThingRecords(ThingService things) : IChangeRecords
{
    public string RecordType => "alpha.thing";

    public string? ReadPermission => null;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await things.ListAsync(ids, ct)).ToDictionary(t => t.Id, t => (object)t);
}

/// <summary>The things of beta for <c>GET changes</c>: only with <see cref="BetaModule.Write"/>.</summary>
internal sealed class BetaThingRecords(BetaDbContext db) : IChangeRecords
{
    public string RecordType => "beta.thing";

    public string? ReadPermission => BetaModule.Write;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        await db.Thing.AsNoTracking().Where(t => ids.Contains(t.AppId)).ToDictionaryAsync(t => t.AppId, t => (object)new ThingDto(t.AppId, t.Title, t.Revision), ct);
}

/// <summary>The service of alpha's things, as a module's service looks after K-16: a change carries the revision the client saw.</summary>
internal sealed class ThingService(AlphaDbContext db, ThingGate gate)
{
    public async Task<ThingDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Thing.AsNoTracking().Where(t => t.AppId == id).Select(t => new ThingDto(t.AppId, t.Title, t.Revision)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<ThingDto>> ListAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default) =>
        await db.Thing.AsNoTracking().Where(t => ids.Contains(t.AppId)).Select(t => new ThingDto(t.AppId, t.Title, t.Revision)).ToListAsync(ct);

    public async Task<ThingDto> CreateAsync(ThingInput input, CancellationToken ct = default)
    {
        var thing = new Thing { AppId = input.Id ?? Guid.Empty, Title = Title(input) };
        db.Thing.Add(thing);
        await db.SaveChangesAsync(ct);
        await gate.PassAsync(thing.Title, ct);
        return new ThingDto(thing.AppId, thing.Title, thing.Revision);
    }

    public async Task<ThingDto> UpdateAsync(Guid id, ThingInput input, CancellationToken ct = default)
    {
        var thing = await db.Thing.FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw new BizException("not_found", "api.Error.NotFound");
        if (input.Revision != thing.Revision)
        {
            throw new BizConflictException(thing.Revision);
        }

        thing.Title = Title(input);
        await db.SaveChangesAsync(ct);
        return new ThingDto(thing.AppId, thing.Title, thing.Revision);
    }

    public async Task DeleteAsync(Guid id, long? revision, CancellationToken ct = default)
    {
        var thing = await db.Thing.FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw new BizException("not_found", "api.Error.NotFound");
        if (revision != thing.Revision)
        {
            throw new BizConflictException(thing.Revision);
        }

        db.Thing.Remove(thing);
        await db.SaveChangesAsync(ct);
    }

    private static string Title(ThingInput input) =>
        string.IsNullOrWhiteSpace(input.Title) ? throw new BizException("required", "api.Error.InvalidJson") { Field = nameof(ThingInput.Title) } : input.Title.Trim();
}

/// <summary>Alpha's API of its things: <c>GET/PUT/DELETE things/{id}</c> and <c>POST things</c>, by the rules of every module.</summary>
internal sealed class AlphaThingsApi : IModuleApi
{
    public string ModuleId => "alpha";

    public void Map(RouteGroupBuilder module)
    {
        module.MapGet("/things/{id:guid}", async (Guid id, ThingService things, CancellationToken ct) =>
            await things.GetAsync(id, ct) is { } thing ? Results.Ok(thing) : ApiProblems.Result("not_found", "-"));

        module.MapPost("/things", (ThingInput input, ThingService things, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => things.GetAsync(id, ct), () => things.CreateAsync(input, ct), t => $"alpha/things/{t.Id}"));

        // the same for a call that reads the token of the request itself
        module.MapPost("/things/request", (ThingInput input, ThingService things, HttpContext http) =>
            ApiRevision.CreateAsync(input.Id, id => things.GetAsync(id, http.RequestAborted), () => things.CreateAsync(input, http.RequestAborted), t => $"alpha/things/{t.Id}"));

        module.MapPut("/things/{id:guid}", (Guid id, ThingInput input, ThingService things, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await things.UpdateAsync(id, input, ct)), () => things.GetAsync(id, ct)));

        module.MapDelete("/things/{id:guid}", (Guid id, [FromBody] ThingInput input, ThingService things, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await things.DeleteAsync(id, input.Revision, ct);
                    return Results.NoContent();
                },
                () => things.GetAsync(id, ct)));
    }
}
