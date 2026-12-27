using MatBiz.Bank;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank;

/// <summary>What the pages of the bank share: who acts, amounts as a person types them, and what a refusal of a service becomes.</summary>
public abstract class BankPage(IBizHost host) : UiPageModel
{
    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>The time zone of the person.</summary>
    protected string TimeZone => host.Actor.TimeZone;

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>Runs <paramref name="action"/>; what it refuses is shown at its field and the page comes again (<paramref name="again"/>).</summary>
    protected async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>> again)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(again);
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await again();
        }
    }

    /// <summary>Leads on to <paramref name="href"/>; what a service refused goes along and is said there.</summary>
    protected RedirectResult Leave(string href)
    {
        if (ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault() is { } error)
        {
            FlashError(error.ErrorMessage);
        }

        return Redirect(href);
    }
}

/// <summary>How the pages of the bank write movements, in the language of the page.</summary>
public static class BankView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>The month of a day in words.</summary>
    public static string Month(DateOnly day) => day.ToString("MMMM yyyy", Kernel.Home.HomeClock.CultureOf(Language));

    /// <summary>Where a movement stands, and its pill.</summary>
    public static (string Label, string Css) State(BankTransactionDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        return movement switch
        {
            { State: BankTransactionState.Matched } => (Text.T("bank.State.Matched"), DocumentFormat.Pill(DocumentTone.Success)),
            { State: BankTransactionState.Ignored } => (Text.T("bank.State.Ignored"), DocumentFormat.Pill(DocumentTone.Neutral)),
            { Assigned: > 0m } => (Text.T("bank.State.Partial"), DocumentFormat.Pill(DocumentTone.Warning)),
            _ => (Text.T("bank.State.Open"), DocumentFormat.Pill(DocumentTone.Info)),
        };
    }

    /// <summary>Who the movement is with.</summary>
    public static string Name(BankTransactionDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        return movement.CounterpartyName ?? Text.T("bank.Unnamed");
    }

    /// <summary>The number of a suggested document: that of the supplier when it has one.</summary>
    public static string Number(BankMatchDto match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return match.ExternalNumber ?? match.DocumentNumber ?? "\u2013";
    }

    /// <summary>The page of a movement.</summary>
    public static string Transaction(Guid id) => BankModule.TransactionPage + "?id=" + id.ToString("D");

    /// <summary>The page that assigns a movement, to the item <paramref name="item"/> at once.</summary>
    public static string Assign(Guid id, Guid? item = null) => BankModule.Pages + "/Assign?id=" + id.ToString("D") + (item is { } chosen ? "&item=" + chosen.ToString("D") : null);

    /// <summary>The kinds of record a document of <paramref name="kind"/> may be.</summary>
    public static IReadOnlyList<RecordRef> Records(BankItemKind kind, Guid document) => kind == BankItemKind.Invoice
        ? [new RecordRef(InvoicingDocuments.Invoice, document)]
        : [new RecordRef(PurchasingDocuments.Invoice, document), new RecordRef(PurchasingDocuments.CreditNote, document)];
}
