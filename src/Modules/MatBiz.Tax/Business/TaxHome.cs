using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Todos;

namespace MatBiz.Tax.Business;

/// <summary>"Zu erledigen": every return there is to do (<see cref="DueReturns"/>), until it went to the tax office.</summary>
internal sealed class ReturnTodoSource(TaxScope scope, DueReturns due) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "tax.return.due";

    /// <summary>The key of the point of a period.</summary>
    public static string KeyOf(TaxPeriod period) => Kind + ":" + period;

    public string Module => ModuleIds.Tax;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var live = new List<string>();
        foreach (var period in await due.ListAsync(ct))
        {
            live.Add(KeyOf(period));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(period), Module, Kind, "tax.Todo.Due")
                {
                    // read in every language: a number, not a name
                    Args = [period.Kind == TaxPeriodKind.Month ? period.First.ToString("MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture) : "Q" + period.Number + "/" + period.Year],
                    ActionKey = "tax.Todo.Due.Open",
                    ActionHref = TaxModule.Pages + "?period=" + period,
                    Icon = TaxModule.TaxIcon,
                    Severity = TodoSeverity.Warn,
                    DueDate = period.DueDate(scope.DueDay, scope.Extension),
                    Permission = TaxModule.Returns,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}

/// <summary>"Zu erledigen": the turnover of a small business comes near to its limit (80 %) or is over it.</summary>
internal sealed class SmallBusinessTodoSource(TaxReportService reports) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "tax.smallbusiness";

    /// <summary>The key of the point of a year.</summary>
    public static string KeyOf(int year, TaxLimitLevel level) => Kind + ":" + year + ":" + level;

    public string Module => ModuleIds.Tax;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var limits = await reports.LimitsAsync(ct);
        var live = new List<string>();

        // the last year is over: near to its limit is nothing to do any more
        if (limits.PreviousYear is { Level: TaxLimitLevel.Exceeded } before)
        {
            await RaiseAsync(before);
        }

        if (limits.CurrentYear is { Level: not TaxLimitLevel.Below } current)
        {
            await RaiseAsync(current);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);

        async Task RaiseAsync(TaxLimitDto limit)
        {
            var key = KeyOf(limit.Year, limit.Level);
            live.Add(key);
            await sink.RaiseAsync(
                new TodoSignal(key, Module, Kind, limit.Level == TaxLimitLevel.Exceeded ? "tax.Todo.Limit.Exceeded" : "tax.Todo.Limit.Near")
                {
                    Args = [limit.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                    ActionKey = "tax.Todo.Limit.Open",
                    ActionHref = TaxModule.Pages,
                    Icon = TaxModule.TaxIcon,
                    Severity = limit.Level == TaxLimitLevel.Exceeded ? TodoSeverity.Urgent : TodoSeverity.Warn,
                    Permission = TaxModule.Read,
                },
                ct);
        }
    }
}

/// <summary>
/// A notice at an invoice that takes a small business over the limit of the year. It stops nothing and says no figure: whoever writes invoices need not know the turnover. A company that is no
/// small business costs one look at its data, and a small business the sums of one year (<see cref="TaxReportService.TurnoverAsync"/>), not its documents.
/// </summary>
internal sealed class SmallBusinessValidator(ICompanyReader companies, TaxReportService reports) : IDocumentValidator
{
    /// <summary>The code of the notice.</summary>
    public const string Code = "tax_small_business_limit";

    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var document = context.Document;
        if (context.Type.Id != InvoicingDocuments.Invoice || document.Kind != DocumentKind.Regular || !(await companies.CurrentAsync(ct)).SmallBusiness)
        {
            return;
        }

        var year = TaxDay.OfSale(document.Kind, document.DocumentDate, document.SupplyDate, document.SupplyDateTo).Year;
        if (await reports.TurnoverAsync(year, ct) is not { } turnover || !string.Equals(document.Currency, turnover.Currency, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var added = TaxStatements.SmallBusinessTurnover(
            document.Totals.TaxLines.Select(t => new VatEntry { DocumentId = document.Id, Direction = TaxDirection.Output, TaxCase = t.TaxCase, Percent = t.Percent, Net = t.Net, Tax = t.Tax }), turnover.Gross);
        if (added > 0m && TaxStatements.LevelOf(turnover.Amount + added, turnover.Limit) == TaxLimitLevel.Exceeded)
        {
            context.Add(Code, "tax.Problem.SmallBusinessLimit", blocking: false);
        }
    }
}
