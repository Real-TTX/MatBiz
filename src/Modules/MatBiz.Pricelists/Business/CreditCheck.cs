using System.Globalization;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Pricing;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists.Data;
using MatBiz.Pricelists.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>A problem of an order with the credit of its customer.</summary>
/// <param name="Code">One of <see cref="CreditProblems"/>.</param>
/// <param name="TextKey">Its text.</param>
/// <param name="Blocking">Whether it stops the confirmation.</param>
/// <param name="Args">The values of the text.</param>
internal sealed record CreditProblem(string Code, string TextKey, bool Blocking, object[] Args);

/// <summary>What the credit of the customer says to an order.</summary>
/// <param name="Limit">The limit; null for none.</param>
/// <param name="Used">What is known to be open together with the order.</param>
/// <param name="IsBlocked">Nothing is delivered to the customer.</param>
/// <param name="IsOver">Whether it is more than the limit.</param>
/// <param name="IsOutside">Whether the order is in another currency than the limit: nobody can say.</param>
/// <param name="Problems">What is said about it.</param>
internal sealed record CreditVerdict(decimal? Limit, decimal Used, bool IsBlocked, bool IsOver, bool IsOutside, IReadOnlyList<CreditProblem> Problems);

/// <summary>
/// Holds an order against the credit limit and the delivery block of its customer. The setting says whether it is a hint or a refusal; whoever has the right
/// <see cref="PricelistRights.OverrideLimit"/> gets the hint. The amounts are named only to whoever may see credits.
/// </summary>
internal sealed class CreditCheck(PricelistsScope scope, CreditExposure exposure)
{
    /// <summary>The limit that applies to a customer: its own, else the one of the settings; null for none.</summary>
    public static decimal? LimitOf(CreditAccount? account, decimal? standard) => account is { IsUnlimited: true } ? null : account?.CreditLimit ?? standard;

    /// <summary>What applies to the customer of <paramref name="order"/>; null when there is nothing to check.</summary>
    public async Task<CreditVerdict?> CheckAsync(PricelistsDbContext db, DocumentDto order, CancellationToken ct)
    {
        if (order.ContactId is not { } contact)
        {
            return null;
        }

        var mode = scope.Settings.Get(PricelistsModule.LimitModeKey);
        var account = await db.CreditAccount.AsNoTracking().FirstOrDefaultAsync(a => a.ContactId == contact, ct);
        var limit = mode == CreditLimitModes.Off ? null : LimitOf(account, scope.DefaultLimit);
        var blocked = account?.IsBlocked == true;
        if (limit is null && !blocked)
        {
            return null;
        }

        var actor = scope.Actor;
        var (stops, sees) = (mode == CreditLimitModes.Block && !actor.Has(PricelistRights.OverrideLimit), actor.Has(PricelistRights.Credit));
        var problems = new List<CreditProblem>();
        if (blocked)
        {
            problems.Add(sees
                ? new CreditProblem(CreditProblems.DeliveryBlocked, "pricelists.Problem.BlockedFor", stops, [account!.BlockReason ?? string.Empty])
                : new CreditProblem(CreditProblems.DeliveryBlocked, "pricelists.Problem.Blocked", stops, []));
        }

        var (used, over, outside) = (0m, false, false);
        if (limit is { } max)
        {
            var home = await scope.CurrencyAsync(ct);
            var open = (await exposure.ReadAsync(contact, order.Id, ct)).GetValueOrDefault(contact, exposure.Nothing);
            outside = order.Currency != home;
            used = open.Used + (outside ? 0m : order.Totals.Gross);
            over = CreditRules.IsOver(limit, used);
            if (over)
            {
                problems.Add(sees
                    ? new CreditProblem(CreditProblems.LimitExceeded, "pricelists.Problem.OverBy", stops, [Money(max, home), Money(used, home)])
                    : new CreditProblem(CreditProblems.LimitExceeded, "pricelists.Problem.Over", stops, []));
            }
            else if (outside)
            {
                // nobody turns the order into the currency of the limit: with "block" somebody has to decide
                problems.Add(new CreditProblem(CreditProblems.Unknown, "pricelists.Problem.Currency", stops, [order.Currency]));
            }
            else if (!open.IsComplete)
            {
                problems.Add(new CreditProblem(CreditProblems.Unknown, "pricelists.Problem.Incomplete", false, []));
            }
        }

        return new CreditVerdict(limit, used, blocked, over, outside, problems);
    }

    private string Money(decimal amount, string currency) =>
        amount.ToString("N2", CultureInfo.GetCultureInfo(scope.Actor.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-GB" : "de-DE")) + " " + currency;
}

/// <summary>Says while an order is written, and before it is confirmed, that it goes over the limit or that its customer gets nothing.</summary>
internal sealed class CreditValidator(PricelistsScope scope, CreditCheck check) : IDocumentValidator
{
    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id != SalesDocuments.Order || await check.CheckAsync(scope.Db, context.Document, ct) is not { } verdict)
        {
            return;
        }

        foreach (var problem in verdict.Problems)
        {
            context.Add(problem.Code, problem.TextKey, nameof(DocumentInput.ContactId), blocking: problem.Blocking, args: problem.Args);
        }
    }
}

/// <summary>
/// Checks once more while the order is confirmed, with the credits of the company held: of two orders confirmed at the same moment the second one sees the first. What is
/// confirmed all the same is noted at the order, once.
/// </summary>
internal sealed class CreditIssueStep(PricelistsScope scope, CreditCheck check) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id != SalesDocuments.Order || context.Document.ContactId is not { } contact)
        {
            return;
        }

        await using var db = await scope.JoinAsync(context.Connection, context.Transaction, ct);

        // always the last lock of an issue: whoever saves a credit holds nothing else
        await db.LockAllAsync<CreditAccount>(ct);
        if (await check.CheckAsync(db, context.Document, ct) is not { } verdict)
        {
            return;
        }

        var stopped = verdict.Problems.Where(p => p.Blocking).ToList();
        if (stopped.Count > 0)
        {
            throw new DocumentProblemsException(
                [.. stopped.Select(p => new DocumentProblemDto(p.Code, nameof(DocumentInput.ContactId), null, true, Text.In(scope.Actor.Language, p.TextKey, p.Args)))]);
        }

        var overridden = scope.Settings.Get(PricelistsModule.LimitModeKey) == CreditLimitModes.Block;
        if (!verdict.IsOver && !verdict.IsBlocked && !(verdict.IsOutside && overridden))
        {
            return;
        }

        db.CreditException.Add(new CreditException
        {
            OrderAppId = context.Document.Id, ContactId = contact, CreditLimit = verdict.Limit, Used = verdict.Used, IsBlocked = verdict.IsBlocked, Overridden = overridden,
        });
        db.Publish(PricelistEvents.CreditExceeded, 1, new CreditExceededEvent
        {
            OrderId = context.Document.Id,
            OrderNumber = context.Document.Number,
            ContactId = contact,
            ContactName = context.Document.Contact?.Name,
            Currency = await scope.CurrencyAsync(ct),
            CreditLimit = verdict.Limit,
            Used = verdict.Used,
            IsBlocked = verdict.IsBlocked,
            Overridden = overridden,
        });
        await db.SaveChangesAsync(ct);
    }
}
