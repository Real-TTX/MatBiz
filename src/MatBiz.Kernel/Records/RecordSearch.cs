using MatBiz.Contracts.Records;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Records;

/// <summary>
/// The search over every module (K-13; ARCHITECTURE 6: a search, no command palette): it asks the <see cref="IRecordSource"/> of every kind of
/// record whose module is on and which the one who acts may read, one after the other. Under two characters it finds nothing; a source that
/// fails is logged and left out, the others answer.
/// </summary>
public interface ISearch
{
    /// <summary>A group per kind with hits, at most <paramref name="perType"/> hits each, in the order of the modules.</summary>
    Task<SearchResultDto> SearchAsync(string? text, int perType = RecordSearch.PerType, CancellationToken ct = default);

    /// <summary>At most <see cref="RecordSearch.Suggestions"/> hits in all for the search field of the header bar, shared fairly among the kinds.</summary>
    Task<SearchResultDto> SuggestAsync(string? text, CancellationToken ct = default);

    /// <summary>At most <paramref name="max"/> records of one kind (the suggestions of a reference field); none when the kind is off or may not be read.</summary>
    Task<IReadOnlyList<RecordSummaryDto>> InTypeAsync(string type, string? text, int max = RecordSearch.PerType, CancellationToken ct = default);
}

/// <summary>The limits of the search (<see cref="ISearch"/>).</summary>
public static class RecordSearch
{
    /// <summary>The hits per kind of the page <c>/Search</c>.</summary>
    public const int PerType = 10;

    /// <summary>The suggestions of the header bar.</summary>
    public const int Suggestions = 8;

    /// <summary>The fewest characters that are searched.</summary>
    public const int MinLength = 2;

    /// <summary>The most characters that are searched (the rest is cut off).</summary>
    public const int MaxLength = 100;

    /// <summary>The most hits per kind anybody may ask for.</summary>
    public const int MaxPerType = 50;
}

/// <summary><see cref="ISearch"/> over <see cref="RecordSources"/>.</summary>
internal sealed class SourceSearch(RecordSources sources, ILogger<SourceSearch> logger) : ISearch
{
    private const int PerType = RecordSearch.PerType;
    private const int Suggestions = RecordSearch.Suggestions;
    private const int MinLength = RecordSearch.MinLength;
    private const int MaxLength = RecordSearch.MaxLength;
    private const int MaxPerType = RecordSearch.MaxPerType;

    public async Task<SearchResultDto> SearchAsync(string? text, int perType = PerType, CancellationToken ct = default)
    {
        if (Clean(text) is not { } searched || sources.Actor.CompanyId is null)
        {
            return SearchResultDto.Empty;
        }

        var max = Math.Clamp(perType, 1, MaxPerType);
        var groups = new List<SearchGroupDto>();
        foreach (var definition in sources.Definitions().Where(sources.MayRead))
        {
            var hits = await AskAsync(definition, searched, max, ct);
            if (hits.Count > 0)
            {
                // the group is named by its plural (search.Group.<type>, "Kontakte"); a type without one by its label
                var type = sources.Dto(definition);
                var title = TextCatalog.Find("search.Group." + type.Type, sources.Actor.Language) ?? type.Label;
                groups.Add(new SearchGroupDto(type.Type, title, type.Icon, hits));
            }
        }

        return new SearchResultDto(searched, groups);
    }

    public async Task<SearchResultDto> SuggestAsync(string? text, CancellationToken ct = default)
    {
        var all = await SearchAsync(text, Suggestions, ct);
        if (all.Count <= Suggestions)
        {
            return all;
        }

        // one of each kind in turn until there are enough, so that the first kind does not push out the others
        var taken = new int[all.Groups.Count];
        var total = 0;
        for (var round = 0; total < Suggestions; round++)
        {
            for (var g = 0; g < all.Groups.Count && total < Suggestions; g++)
            {
                if (all.Groups[g].Items.Count > round)
                {
                    taken[g]++;
                    total++;
                }
            }
        }

        return all with { Groups = [.. all.Groups.Select((g, i) => g with { Items = [.. g.Items.Take(taken[i])] }).Where(g => g.Items.Count > 0)] };
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> InTypeAsync(string type, string? text, int max = PerType, CancellationToken ct = default)
    {
        if (Clean(text) is not { } searched
            || sources.Actor.CompanyId is null
            || sources.Definition(type) is not { } definition
            || !sources.MayRead(definition))
        {
            return [];
        }

        return await AskAsync(definition, searched, Math.Clamp(max, 1, MaxPerType), ct);
    }

    /// <summary>The text to search: trimmed, at most <see cref="MaxLength"/> characters; null when it is shorter than <see cref="MinLength"/>.</summary>
    internal static string? Clean(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length > MaxLength)
        {
            trimmed = trimmed[..MaxLength].TrimEnd();
        }

        return trimmed.Length < MinLength ? null : trimmed;
    }

    private async Task<IReadOnlyList<RecordSummaryDto>> AskAsync(RecordTypeDefinition definition, string text, int max, CancellationToken ct)
    {
        try
        {
            if (sources.SourceOf(definition) is not { } source)
            {
                return [];
            }

            var hits = await source.SearchAsync(text, max, ct);
            return [.. hits.Take(max).Select(h => sources.Complete(definition, h))];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The search of {Type} failed and is left out", definition.Type);
            return [];
        }
    }
}
