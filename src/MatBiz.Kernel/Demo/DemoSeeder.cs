using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Demo;

/// <summary>
/// Runs every registered <see cref="IDemoData"/> in its <see cref="IDemoData.Order"/> (then by <see cref="IDemoData.Key"/>), each in a scope
/// of its own and as the system (<see cref="BizActor.System"/>) in the company of the demo (<see cref="DemoContext.CompanyId"/>), with one
/// <see cref="DemoContext"/> for the whole run. Called by
/// <c>dotnet MatBiz.dll --demo</c> and by the tests; a normal start never makes demo data.
/// </summary>
public sealed class DemoSeeder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<DemoSeeder> logger)
{
    /// <summary>Runs all seeders and returns the context they shared (the ids they remembered).</summary>
    /// <exception cref="InvalidOperationException">Two seeders share a key.</exception>
    public async Task<DemoContext> RunAsync(CancellationToken ct = default)
    {
        var context = new DemoContext(Today(clock));

        IReadOnlyList<(int Order, string Key)> plan;
        using (var scope = scopes.CreateScope())
        {
            var seeders = scope.ServiceProvider.GetServices<IDemoData>().ToList();
            var twice = seeders.GroupBy(s => s.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
            if (twice is not null)
            {
                throw new InvalidOperationException($"Two demo seeders have the key '{twice.Key}'.");
            }

            plan = [.. seeders.Select(s => (s.Order, s.Key)).OrderBy(s => s.Order).ThenBy(s => s.Key, StringComparer.Ordinal)];
        }

        foreach (var (order, key) in plan)
        {
            // a scope of its own per seeder: a module's DbContext starts empty, as in a request
            using var scope = scopes.CreateScope();
            var host = scope.ServiceProvider.GetRequiredService<IBizHost>();
            using (host.RunAs(BizActor.System(context.CompanyId)))
            {
                // made for the company: a contract of another module (IContactReader) is chosen when it is made and is the empty one without a company
                var seeder = scope.ServiceProvider.GetServices<IDemoData>().Single(s => s.Key == key);
                logger.LogInformation("Demo data {Order} {Key} ...", order, key);
                await seeder.SeedAsync(context, ct);
            }
        }

        logger.LogInformation("Demo data done: {Count} seeder(s), today is {Today}.", plan.Count, context.Today);
        return context;
    }

    /// <summary>The day of <paramref name="clock"/> in the time zone of the sample company.</summary>
    public static DateOnly Today(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(DemoContext.Klangwerk.TimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
    }
}

/// <summary>Registering demo data.</summary>
public static class DemoDataServices
{
    /// <summary>Registers the seeder of a module (scoped, so it can take the module's scoped services).</summary>
    public static IServiceCollection AddDemoData<T>(this IServiceCollection services)
        where T : class, IDemoData
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDemoData, T>());
        return services;
    }
}
