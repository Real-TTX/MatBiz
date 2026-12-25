using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Domain.Transfer;

namespace MatBiz.Tax.Business;

/// <summary>What else the tax office wants to know, over the same entries as the VAT return (<see cref="TaxReader"/>): recapitulative statement, one-stop shop, limits of the small business, and the counts beside the return.</summary>
public sealed class TaxReportService
{
    private readonly TaxScope _scope;
    private readonly TaxReader _reader;

    internal TaxReportService(TaxScope scope, TaxReader reader)
    {
        _scope = scope;
        _reader = reader;
    }

    /// <summary>The recapitulative statement of <paramref name="period"/>: a line per VAT ID, goods apart from services.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<RecapitulativeDto> RecapitulativeAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Read);
        var data = await _reader.ReadAsync(period.First, period.Last, ct: ct);
        var profile = await _scope.ProfileAsync(ct);
        var lines = TaxStatements.Recapitulative(data.Entries, profile);

        // the VAT ID is the statement itself, the name beside it belongs to whoever may read invoices
        var names = await _scope.NamesAsync(InvoicingDocuments.Invoice, ct);
        return new RecapitulativeDto
        {
            Period = period.ToString(),
            From = period.First,
            To = period.Last,
            Currency = await _scope.CurrencyAsync(ct),
            Rows = [.. lines.Select(l => new RecapitulativeRowDto(l.VatId, l.Kind, names ? l.Partner : null, l.Documents, l.Net, l.Plausible))],
            Goods = lines.Where(l => l.Kind == RecapitulativeKind.Goods).Sum(l => l.Net),
            Services = lines.Where(l => l.Kind == RecapitulativeKind.Service).Sum(l => l.Net),
            OtherCurrency = Count(data.OtherCurrency.Where(e => profile.Case(e.TaxCase) is { RecapitulativeStatement: true })),
        };
    }

    /// <summary>The recapitulative statement as a CSV file. Needs <see cref="TaxModule.Export"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(string Name, byte[] Content)> RecapitulativeCsvAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Export);
        var dto = await RecapitulativeAsync(period, ct);
        var rows = dto.Rows.Select(r => (IReadOnlyList<string?>)
        [
            r.VatId.Length >= 2 ? r.VatId[..2] : r.VatId, r.VatId.Length > 2 ? r.VatId[2..] : null, r.Partner, _scope.T("tax.Recapitulative.Kind." + r.Kind), Number(r.Net),
        ]);
        return (_scope.T("tax.File.Recapitulative") + "-" + period + ".csv",
            Csv.Write([_scope.T("tax.Column.Country"), _scope.T("tax.Column.VatId"), _scope.T("tax.Column.Partner"), _scope.T("tax.Column.Kind"), _scope.T("tax.Column.Base")], rows));
    }

    /// <summary>
    /// The one-stop shop of a quarter: the sales with the case <c>oss</c> per country and rate, and the distance sales of its year and the year before against the threshold, those still taxed
    /// at home counted too.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<OssDto> OssAsync(int year, int quarter, CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        var period = new TaxPeriod(year, TaxPeriodKind.Quarter, quarter);
        var profile = await _scope.ProfileAsync(ct);

        // the quarter is a part of its year: one reading, the same entries
        var (thisYear, lastYear) = (await YearAsync(year, ct), await YearAsync(year - 1, ct));
        var (current, before) = (thisYear.Entries, lastYear.Entries);
        var lines = TaxStatements.Oss(current.Where(e => e.Date >= period.First && e.Date <= period.Last), profile);
        return new OssDto
        {
            Period = period.ToString(),
            From = period.First,
            To = period.Last,
            Currency = await _scope.CurrencyAsync(ct),
            Enabled = _scope.OssEnabled,
            Rows = [.. lines.Select(l => new OssRowDto(l.Country, _scope.CountryName(l.Country), l.Percent, l.Documents, l.Net, l.Tax))],
            Net = lines.Sum(l => l.Net),
            Tax = lines.Sum(l => l.Tax),
            CurrentYear = Limit(year, TaxStatements.DistanceSales(current, profile), _scope.OssThreshold),
            PreviousYear = Limit(year - 1, TaxStatements.DistanceSales(before, profile), _scope.OssThreshold),
            OtherCurrency = Count(thisYear.OtherCurrency.Concat(lastYear.OtherCurrency).Where(e => TaxStatements.IsDistanceSale(e, profile))),
        };
    }

    /// <summary>The turnover of the last and of this year against the limits of the small business; without figures for a company that is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<SmallBusinessDto> SmallBusinessAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        return LimitsAsync(ct);
    }

    /// <summary>How many documents of <paramref name="period"/> have which tax case at which rate, sales before purchases, with the numbers of the fields they go to.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<TaxCaseCountDto>> CaseCountsAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Read);
        var data = await _reader.ReadAsync(period.First, period.Last, ct: ct);
        var profile = await _scope.ProfileAsync(ct);
        var form = await _scope.FormAsync(period.Year, ct);

        // under the margin scheme the rate is that of the margin; a document without a margin in the figures has none
        var margins = data.Entries.Where(e => e.TaxCase == TaxCaseKeys.Margin).Select(e => e.DocumentId).ToHashSet();
        return
        [
            .. data.Entries.Concat(data.MarginSales.Where(e => !margins.Contains(e.DocumentId))).Concat(data.OtherCurrency).Where(e => e.IsDocument)
                .GroupBy(e => (e.Direction, e.TaxCase, e.Percent))
                .Select(g => (g.Key, Case: profile.Case(g.Key.TaxCase), Count: g.Select(e => e.DocumentId).Distinct().Count()))
                .OrderBy(g => g.Key.Direction).ThenBy(g => g.Case?.Sort ?? int.MaxValue).ThenBy(g => g.Key.TaxCase, StringComparer.Ordinal).ThenByDescending(g => g.Key.Percent)
                .Select(g => new TaxCaseCountDto(
                    g.Key.TaxCase,
                    _scope.CaseName(profile, g.Key.TaxCase),
                    g.Key.Direction,
                    g.Case is { Category: TaxCategory.S } && g.Key.Percent == 0m ? TaxCategory.Z : g.Case?.Category ?? TaxCategory.O,
                    g.Case is { RateRule: TaxRateRule.None } && g.Key.Percent == 0m ? null : g.Key.Percent,
                    g.Count,
                    NumbersOf(form, g.Key is { TaxCase: TaxCaseKeys.Margin, Percent: 0m } ? null : g.Case?.ReportFields(g.Key.Percent)))),
        ];
    }

    /// <summary>How many of the documents of <paramref name="period"/> are e-invoices.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<EInvoiceShareDto> EInvoiceShareAsync(TaxPeriod period, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        _scope.Demand(TaxModule.Read);
        var data = await _reader.ReadAsync(period.First, period.Last, ct: ct);
        return new EInvoiceShareDto(data.Outgoing, data.EInvoices, data.Incoming, (await _scope.FormAsync(period.Year, ct))?.EInvoiceDuty);
    }

    /// <summary>
    /// The limits of today for whoever acts, with no question for a right: for the to-dos. A company that is no small business costs nothing.
    /// </summary>
    internal async Task<SmallBusinessDto> LimitsAsync(CancellationToken ct)
    {
        var currency = await _scope.CurrencyAsync(ct);
        var year = (await _scope.TodayAsync(ct)).Year;
        if (await LimitOfAsync(year, ct) is not { } limit)
        {
            return new SmallBusinessDto(false, currency, false, null, null);
        }

        var (current, before) = (await YearAsync(year, ct), await YearAsync(year - 1, ct));
        TaxLimitDto Of(int of, TaxData data, decimal most) => Limit(of, TaxStatements.SmallBusinessTurnover(data.Sales, limit.Gross), most, TaxStatements.ExemptTurnover(data.Entries));
        return new SmallBusinessDto(true, currency, limit.Gross, Of(year - 1, before, limit.PreviousYear), Of(year, current, limit.CurrentYear))
        {
            OtherCurrency = Count(current.OtherCurrency.Concat(before.OtherCurrency).Where(TaxStatements.CountsForSmallBusiness)),
        };
    }

    /// <summary>
    /// The turnover of <paramref name="year"/> against its limit for the hint at a draft: the same figure as <see cref="SmallBusinessAsync"/> from the sums of the documents
    /// (<see cref="TaxReader.SalesAsync"/>), read each time. Null for a company that is no small business.
    /// </summary>
    internal async Task<(decimal Amount, decimal Limit, bool Gross, string Currency)?> TurnoverAsync(int year, CancellationToken ct) =>
        await LimitOfAsync(year, ct) is { } limit
            ? (TaxStatements.SmallBusinessTurnover(await _reader.SalesAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), ct), limit.Gross), limit.CurrentYear, limit.Gross, await _scope.CurrencyAsync(ct))
            : null;

    private async Task<SmallBusinessLimit?> LimitOfAsync(int year, CancellationToken ct) =>
        await _scope.CompanyAsync(ct) is { SmallBusiness: true } company && TaxProfiles.Find(company.Country) is { } profile ? TaxStatements.LimitOn(profile, new DateOnly(year, 12, 31)) : null;

    private Task<TaxData> YearAsync(int year, CancellationToken ct) => _reader.ReadAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), ct: ct);

    private static int Count(IEnumerable<VatEntry> entries) => entries.Select(e => e.DocumentId).Distinct().Count();

    private static TaxLimitDto Limit(int year, decimal turnover, decimal limit, decimal exempt = 0m)
    {
        var level = TaxStatements.LevelOf(turnover, limit);
        return new TaxLimitDto(year, turnover, limit, level)
        {
            Exempt = exempt, ExceededWithExempt = level != TaxLimitLevel.Exceeded && TaxStatements.LevelOf(turnover + exempt, limit) == TaxLimitLevel.Exceeded,
        };
    }

    private static IReadOnlyList<string> NumbersOf(VatReturnForm? form, TaxReportRule? rule) =>
        form is null || rule is null ? [] : [.. new[] { rule.BaseField, rule.TaxField, rule.InputTaxField }.Select(f => form.Field(f)?.Number).OfType<string>().Distinct()];

    private static string Number(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
