namespace MatBiz.Contracts.Bank;

/// <summary>What a movement would settle of the items a person chose: a proposal, nothing is booked.</summary>
/// <param name="Items">The items, the oldest due first, with <see cref="BankMatchDto.SuggestedAmount"/> and <see cref="BankMatchDto.SuggestedDiscount"/>.</param>
/// <param name="Rest">What of the movement goes to none of them.</param>
/// <param name="CanCredit">Whether the rest may stay as a credit of the customer: only of money that came in for invoices to one customer.</param>
public sealed record BankProposalDto(IReadOnlyList<BankMatchDto> Items, decimal Rest, bool CanCredit)
{
    /// <summary>The day it would be booked on when the month of the movement is closed; null when that is the day of the movement.</summary>
    public DateOnly? BookedOn { get; init; }
}
