using MatBiz.Contracts.Reports;

namespace MatBiz.Web.Areas.Reports;

/// <summary>What the partial <c>_Ranking</c> draws: the best customers or items of a period.</summary>
/// <param name="Items">Items; else customers.</param>
/// <param name="Rows">The rows, the best first.</param>
/// <param name="Summary">The period with its currency.</param>
public sealed record RankingCard(bool Items, IReadOnlyList<RankingRowDto> Rows, SummaryDto Summary);
