using System.Text.Json;
using MatBiz.Contracts.Editions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The step of an edition for one of its sections (ARCHITECTURE 4.5): the package that owns the section registers one with
/// <see cref="EditionSteps.AddEditionStep{T}"/> (K-08 <c>numbers</c>, K-18 <c>home</c>, V-07 <c>templates</c>, S-01 <c>tax</c> …). Laid out by
/// K-05; K-06 runs the steps, in the company of <c>IBizHost.Actor</c>.
/// </summary>
public interface IEditionStep
{
    /// <summary>The section of the edition file the step reads (<c>numbers</c>).</summary>
    string Section { get; }

    /// <summary>What applying <paramref name="section"/> would do, without doing it.</summary>
    Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct);

    /// <summary>Applies <paramref name="section"/>: switches on and creates, never switches off or deletes.</summary>
    Task ApplyAsync(JsonElement section, CancellationToken ct);
}

/// <summary>Registering a step of an edition.</summary>
public static class EditionSteps
{
    /// <summary>Registers <typeparamref name="T"/> as an <see cref="IEditionStep"/> (scoped, once).</summary>
    public static IServiceCollection AddEditionStep<T>(this IServiceCollection services)
        where T : class, IEditionStep
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IEditionStep, T>());
        return services;
    }
}
