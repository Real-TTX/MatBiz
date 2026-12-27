using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Archive;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>How long the papers of the company are kept (S-03): year by year, how many there are and until when. It deletes nothing.</summary>
public sealed class RetentionService
{
    private readonly TaxScope _scope;

    internal RetentionService(TaxScope scope) => _scope = scope;

    /// <summary>The years with documents, the newest first, and the rules their days come from.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<RetentionDto> OverviewAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        IReadOnlyList<ArchivedYear> years;
        using (_scope.AsMatBiz())
        {
            years = await _scope.Services.GetRequiredService<IDocumentArchive>().YearsAsync(ct);
        }

        DateOnly Until(int year, RetentionRule rule) => RetentionRules.Until(year, _scope.RetentionYears(rule));
        return new RetentionDto(
            [
                .. years.GroupBy(y => y.Year).OrderByDescending(g => g.Key).Select(g => new RetentionYearDto
                {
                    Year = g.Key, Vouchers = g.Where(y => y.IsBilling).Sum(y => y.Count), VouchersUntil = Until(g.Key, RetentionRules.Vouchers), Letters = g.Where(y => !y.IsBilling).Sum(y => y.Count),
                    LettersUntil = Until(g.Key, RetentionRules.Letters), BooksUntil = Until(g.Key, RetentionRules.Books),
                }),
            ],
            Rules());
    }

    /// <summary>The rules with the years of the company.</summary>
    internal IReadOnlyList<RetentionRuleDto> Rules() =>
        [.. RetentionRules.All.Select(r => new RetentionRuleDto(r.Key, _scope.T("tax.Retention.Rule." + r.Key), _scope.RetentionYears(r), r.Years, r.Source, r.ToCheck))];
}

/// <summary><see cref="IRetention"/> while the module is on. It checks no right: whoever wants to delete something has to hear it.</summary>
internal sealed class Retention(TaxScope scope, IEnumerable<IContactUsage> usages) : IRetention
{
    /// <summary>The record of a contact; the module contacts names it.</summary>
    private const string Contact = "contacts.contact";

    public async Task<DateOnly?> RetainedUntilAsync(RecordRef record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Type == Contact)
        {
            DateOnly? last = null;
            foreach (var usage in usages)
            {
                last = await usage.LastUsedAsync(record.Id, ct) is { } day && (last is null || day > last) ? day : last;
            }

            // a contact stays as long as the voucher that names it could
            return last is { } used ? RetentionRules.Until(used, scope.RetentionYears(RetentionRules.Vouchers)) : null;
        }

        if (record.Type != DocumentRecord.Type && scope.Services.GetRequiredService<IDocumentTypes>().Find(record.Type) is null)
        {
            return null;
        }

        using (scope.AsMatBiz())
        {
            return await scope.Services.GetRequiredService<IDocumentArchive>().MomentAsync(record.Id, ct) is { } moment
                ? RetentionRules.Until(moment.Day, scope.RetentionYears(moment.IsBilling ? RetentionRules.Vouchers : RetentionRules.Letters))
                : null;
        }
    }
}
