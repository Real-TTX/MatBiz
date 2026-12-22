namespace MatBiz.Kernel.Demo;

/// <summary>
/// The demo data of one module for the sample company „Klangwerk HiFi GmbH" (<see cref="DemoContext.Klangwerk"/>). Every module registers its
/// own seeder (<see cref="DemoDataServices.AddDemoData{T}"/>); <see cref="DemoSeeder"/> runs them in their <see cref="Order"/> as the system,
/// only with <c>dotnet MatBiz.dll --demo</c>, never on a normal start.
/// </summary>
/// <remarks>
/// A seeder creates only what is missing (found by its fixed numbers or names), so a second run changes nothing. It works through the public
/// services of its module, never past them on the <c>DbContext</c>: a seeder that would have to write around a service shows a gap in that
/// service. Dates and amounts hang on <see cref="DemoContext.Today"/>, so "today" is never empty, whenever the demo is made.
/// </remarks>
public interface IDemoData
{
    /// <summary>When the seeder runs: lower first (companies 10, accounts 20, contacts and articles after them …).</summary>
    int Order { get; }

    /// <summary>A name unique among all seeders (<c>sample</c>, <c>company</c> …); <see cref="DemoContext.Remember"/> keys begin with it.</summary>
    string Key { get; }

    /// <summary>Creates what is missing of this module's demo data.</summary>
    Task SeedAsync(DemoContext context, CancellationToken ct);
}
