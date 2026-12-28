using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IDatevAccounts"/> while the module <c>tax</c> is off in the company (or not installed): nobody assigned an account.</summary>
public sealed class NullDatevAccounts : IDatevAccounts
{
    public bool Available => false;

    public Task<DatevChart> ChartAsync(CancellationToken ct = default) => Task.FromResult(DatevChart.None);

    public Task<DatevTarget?> RevenueAsync(string caseKey, decimal percent, CancellationToken ct = default) => Task.FromResult<DatevTarget?>(null);

    public Task<DatevTarget?> ExpenseAsync(string? costCategory, string caseKey, decimal percent, DateOnly taxDay, CancellationToken ct = default) => Task.FromResult<DatevTarget?>(null);

    public Task<string?> MoneyAsync(string? paymentMethod, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<string?> PartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<DatevAccountSet?> SetAsync(CancellationToken ct = default) => Task.FromResult<DatevAccountSet?>(null);

    public Task<bool> TakeTemplateAsync(DatevChart chart, CancellationToken ct = default) => Task.FromResult(false);

    public Task<string?> AssignPartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default) => Task.FromResult<string?>(null);
}
