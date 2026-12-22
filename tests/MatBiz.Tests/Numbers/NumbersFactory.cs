using System.Collections.Concurrent;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Numbers;

/// <summary>
/// The app of the number tests: the test module <c>tally</c> (a core module with three ranges and an <see cref="INumberUsage"/> for two of
/// them), a range of the kernel (<see cref="KernelRange"/>) and <see cref="NumbersApi"/> mounted in front of the app, as K-16 will.
/// Numbers are taken with the sample module's context, as a module takes them with its own.
/// </summary>
public sealed class NumbersFactory : BizFactory
{
    /// <summary>A range of the kernel itself (<c>AddNumberRange</c>).</summary>
    public const string KernelRange = "kernel.tally";

    public NumbersFactory()
        : base(services =>
        {
            services.AddBizModule(new TallyModule());
            services.AddNumberRange(KernelRange, "numbers.Title", "K-{NNN}");
            services.AddSingleton<IStartupFilter, NumbersApiEndpoints>();
        })
    {
    }

    /// <summary>
    /// Takes the next number of <paramref name="range"/> for <paramref name="date"/> as <paramref name="actor"/> in a transaction of the
    /// sample module's context, and commits it (or rolls it back with <paramref name="commit"/> false).
    /// </summary>
    public Task<string> TakeAsync(BizActor actor, string range, DateOnly date, bool commit = true) => AsAsync(actor, async sp =>
    {
        var db = sp.GetRequiredService<SampleDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var number = await sp.GetRequiredService<INumbers>().NextAsync(db, range, date);
        if (commit)
        {
            await transaction.CommitAsync();
        }

        return number;
    });

    /// <summary>The range service as <paramref name="actor"/>.</summary>
    public Task<T> RangesAsync<T>(BizActor actor, Func<NumberRangeService, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<NumberRangeService>()));

    /// <summary>A company of its own for a test: no other test sees its rows or counters.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Mounts <see cref="NumbersApi"/> in front of the app.</summary>
    private sealed class NumbersApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/numbers", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => NumbersApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The test classes that share one <see cref="NumbersFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class NumbersCollection : ICollectionFixture<NumbersFactory>
{
    public const string Name = "numbers";
}

/// <summary>A core module with three ranges: by year (<see cref="Slip"/>), by month (<see cref="Monthly"/>, no usage) and without a period (<see cref="Plain"/>).</summary>
public sealed class TallyModule : BizModule
{
    public const string Slip = "tally.slip";

    public const string Monthly = "tally.monthly";

    public const string Plain = "tally.plain";

    public override string Id => "tally";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override void Describe(ModuleBuilder module) => module
        .NumberRange(Slip, "numbers.Column.Name", "T-{YYYY}-{NNNN}")
        .NumberRange(Monthly, "numbers.Column.Module", "M-{YY}{MM}-{NNN}")
        .NumberRange(Plain, "numbers.Column.Pattern", "P-{NNNNN}");

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddNumberUsage<SlipUsage>();
        services.AddNumberUsage<PlainUsage>();
    }
}

/// <summary>The numbers "records" carry, per company and range: what a test puts in (a number typed by hand, a deleted record).</summary>
public static class UsedNumbers
{
    private static readonly ConcurrentDictionary<(long Company, string Range, string Number), bool> Numbers = new();

    /// <summary>A record of <paramref name="company"/> carries <paramref name="numbers"/> of <paramref name="range"/>.</summary>
    public static void Add(long company, string range, params string[] numbers)
    {
        foreach (var number in numbers)
        {
            Numbers[(company, range, number)] = true;
        }
    }

    /// <summary>Whether a record of <paramref name="company"/> carries one of <paramref name="numbers"/>.</summary>
    public static bool Any(long company, string range, IEnumerable<string> numbers) => numbers.Any(n => Numbers.ContainsKey((company, range, n)));
}

/// <summary>The usage of a range of tally: <see cref="UsedNumbers"/> in the actor's company.</summary>
public abstract class TallyUsage(IBizHost host, string range) : INumberUsage
{
    public string Range => range;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) =>
        Task.FromResult(UsedNumbers.Any(host.Actor.CompanyId ?? -1, range, numbers));
}

public sealed class SlipUsage(IBizHost host) : TallyUsage(host, TallyModule.Slip);

public sealed class PlainUsage(IBizHost host) : TallyUsage(host, TallyModule.Plain);
