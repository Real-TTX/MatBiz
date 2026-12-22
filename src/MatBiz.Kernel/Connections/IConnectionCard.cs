using MatBiz.Contracts.Connections;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// A card of the page "Verbindungen" (C-04): one connection to something outside of MatBiz. A package brings its own with
/// <see cref="ConnectionServices.AddConnectionCard{TCard}"/>; the page finds it, nobody edits the page. Scoped: a card may take any service. Only
/// administrators of the installation see the page, so a card asks no right of its own.
/// </summary>
public interface IConnectionCard
{
    /// <summary>The id of the connection, lower case (<c>matcloud</c>); a later card with the same id replaces an earlier one.</summary>
    string Id { get; }

    /// <summary>Its place on the page: MatCloud is 10.</summary>
    int Order { get; }

    /// <summary>How the connection stands, from what MatBiz knows. Never a call to the outside: the page is drawn with it.</summary>
    Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default);

    /// <summary>
    /// Checks the connection now (may ask the outside), keeps the result (<see cref="ConnectionChecks"/>) and describes it. Called only while
    /// <see cref="ConnectionCardDto.CanCheck"/> is true. A card without a check leaves it as it is.
    /// </summary>
    Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default) => DescribeAsync(ct);
}
