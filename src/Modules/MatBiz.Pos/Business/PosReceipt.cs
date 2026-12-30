using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;

namespace MatBiz.Pos.Business;

/// <summary>
/// The sale that is being written in this call. A receipt is made only within one, so that none exists without its sale; and what the paper says about the money comes from here.
/// </summary>
internal sealed class SaleWork
{
    /// <summary>The paper of the sale; null while no sale is written.</summary>
    public SalePaper? Paper { get; private set; }

    /// <summary>The receipt that got its number.</summary>
    public DocumentDto? Issued { get; private set; }

    /// <summary>Lets receipts be made until the result is disposed.</summary>
    public IDisposable Begin(SalePaper paper)
    {
        (Paper, Issued) = (paper, null);
        return new End(this);
    }

    /// <summary>Another paper for the same sale: the payments and the signature are known now.</summary>
    public void Put(SalePaper paper) => Paper = paper;

    /// <summary>Notes the receipt that got its number.</summary>
    public void Issue(DocumentDto receipt) => Issued = receipt;

    /// <summary>Stops when no sale is written.</summary>
    /// <exception cref="BizException"><c>only_at_the_till</c>.</exception>
    public void Demand()
    {
        if (Paper is null)
        {
            throw new BizException("only_at_the_till", "pos.Error.OnlyAtTheTill");
        }
    }

    private sealed class End(SaleWork work) : IDisposable
    {
        public void Dispose() => work.Paper = null;
    }
}

/// <summary>What a receipt says besides its lines.</summary>
internal sealed record SalePaper
{
    public required string Register { get; init; }

    /// <summary>When, in the time of the company.</summary>
    public required DateTime At { get; init; }

    public IReadOnlyList<PosPaymentDto> Payments { get; init; } = [];

    public decimal Change { get; init; }

    public bool IsTraining { get; init; }

    public IReadOnlyList<string> Signature { get; init; } = [];

    public string? Footer { get; init; }

    public string? Reason { get; init; }
}

/// <summary>Keeps receipts to the till: whatever makes or issues one outside a sale is refused.</summary>
internal sealed class PosReceiptHandler(SaleWork work) : IDocumentTypeHandler
{
    public Task OnSavedAsync(DocumentDraftContext context, CancellationToken ct)
    {
        work.Demand();
        return Task.CompletedTask;
    }

    public Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        work.Demand();
        if (context.Transition.Effect == DocumentEffect.Issue)
        {
            work.Issue(context.Document);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Draws the receipt on the roll of a till, with the money, the change and, without a signature where the law asks for one, the line that it is only practice.</summary>
internal sealed class PosReceiptPrint(SaleWork work) : IPrintCustomizer
{
    public string TypeId => PosNames.Receipt;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        var language = BizLanguages.Normalize(document.Language);
        string T(string key, params object[] args) => Text.In(language, key, args);
        var seller = document.Seller;
        var header = new[]
        {
            seller?.NameLine2,
            seller?.Street,
            string.Join(' ', new[] { seller?.PostalCode, seller?.City }.Where(v => !string.IsNullOrWhiteSpace(v))),
            seller?.VatId is { Length: > 0 } vat ? print.VatIdName is { } word ? word + " " + vat : T("pos.Receipt.VatId", vat) : seller?.TaxNumber is { Length: > 0 } tax ? T("pos.Receipt.TaxNumber", tax) : null,
        };
        if (work.Paper is not { } paper)
        {
            return print with { Receipt = new PrintReceipt { Header = [.. header.OfType<string>()] } };
        }

        string Money(decimal amount) => PosScope.Money(amount, document.Currency, language);
        var facts = print.Facts.ToList();
        facts.Add(new PrintFact(T("pos.Receipt.Time"), paper.At.ToString("t", HomeClock.CultureOf(language))));
        facts.Add(new PrintFact(T("pos.Receipt.Register"), paper.Register));
        if (paper.Reason is { } reason)
        {
            facts.Add(new PrintFact(T("pos.Receipt.Reason"), reason));
        }

        var payments = paper.Payments.Select(p => new PrintFact(p.Reference is { } reference ? p.Label + " " + reference : p.Label, Money(p.Given))).ToList();
        if (paper.Change != 0m)
        {
            payments.Add(new PrintFact(T("pos.Receipt.Change"), Money(paper.Change)));
        }

        return print with
        {
            Facts = facts,
            Receipt = new PrintReceipt
            {
                Header = [.. header.OfType<string>()],
                Payments = payments,
                Notice = paper.IsTraining ? T("pos.Receipt.Training") : null,
                Signature = paper.Signature,
                Footer = paper.Footer,
            },
        };
    }

    /// <summary>The payments of a receipt with their names.</summary>
    public static PosPaymentDto Payment(TenderKind kind, decimal amount, decimal given, string? reference, string language) =>
        new(kind, PosText.Tender(kind, language), amount, given, reference);
}
