using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// Condition and serial number at the lines of sales documents and purchase vouchers (<see cref="UsedNames.PieceExtension"/>), as they stood when the document was written last: nobody types
/// them there. A credit note keeps those of its invoice. Nothing here names a price: the data of a line are part of the document everybody reads.
/// </summary>
internal sealed class UsedLineExtension(UsedScope scope, IUsedItemReader pieces) : ILineExtension
{
    private const string Condition = "condition";

    private const string Serial = UsedNames.PieceSerial;

    public string Id => UsedNames.PieceExtension;

    public bool AppliesTo(LineScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return UsedScope.IsSale(scope.DocumentType) || scope.DocumentType is InvoicingDocuments.CreditNote or UsedDocuments.Voucher;
    }

    public async Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        var (condition, serial) = Read(await KnownAsync(line, data, ct));
        return condition is null && serial is null ? [] :
        [
            new LineFieldDto(Condition, Text.In(scope.Actor.Language, "used.Field.Condition"), LineFieldType.Info, condition, []),
            new LineFieldDto(Serial, Text.In(scope.Actor.Language, "used.Field.SerialNumber"), LineFieldType.Info, serial, []),
        ];
    }

    public async Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        return LineExtensionResult.Ok(await KnownAsync(line, data, ct));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        var language = line.Language ?? scope.Actor.Language;
        var (condition, serial) = Read(data);
        var parts = new[] { condition is null ? null : Text.In(language, "used.Paper.Condition", condition), serial is null ? null : Text.In(language, "used.Paper.SerialNumber", serial) }
            .Where(p => p is not null).ToList();
        return Task.FromResult(parts.Count == 0 ? null : string.Join(" \u00b7 ", parts));
    }

    /// <summary>What is known of the piece now; for a credit note what its invoice said.</summary>
    private async Task<JsonElement?> KnownAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        if (line.DocumentType == InvoicingDocuments.CreditNote)
        {
            return data;
        }

        if (line.ItemId is not { } item || await pieces.FindAsync(item, ct) is not { } piece || (piece.ConditionName is null && piece.SerialNumber is null))
        {
            return null;
        }

        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        if (piece.ConditionName is { } condition)
        {
            known[Condition] = condition;
        }

        if (piece.SerialNumber is { } serial)
        {
            known[Serial] = serial;
        }

        return JsonSerializer.SerializeToElement(known);
    }

    private static (string? Condition, string? Serial) Read(JsonElement? data) => (TextOf(data, Condition), TextOf(data, Serial));

    private static string? TextOf(JsonElement? data, string key) =>
        data is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}

/// <summary>
/// An item marked for the margin scheme gets the tax case <c>margin</c> when it is put on a sales document in the currency of the company. An export stays one: it is free
/// of tax as any other (§ 25a Abs. 5 UStG excludes only the intra-community supply; to be checked by a tax adviser).
/// </summary>
internal sealed class MarginCaseSource(UsedScope scope, IUsedItemReader pieces) : ILineTaxCaseSource
{
    public async Task<string?> ProposeAsync(DocumentTypeDefinition type, DocumentInput input, Guid itemId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        return UsedScope.IsSale(type.Id) && await pieces.FindAsync(itemId, ct) is { MarginScheme: true }
            && (string.IsNullOrEmpty(input.Currency) || input.Currency == await scope.CurrencyAsync(ct)) && !await scope.IsSmallBusinessAsync(ct)
            && await CaseAsync(input, ct) != TaxCaseKeys.Export
            ? TaxCaseKeys.Margin
            : null;
    }

    /// <summary>The tax case of the document: the one it names, else the one it will get.</summary>
    private async Task<string> CaseAsync(DocumentInput input, CancellationToken ct) => input.TaxCase is { Length: > 0 } named
        ? named
        : TaxEngine.Suggest(await scope.Taxes.ForCompanyAsync(ct), await scope.Taxes.SituationAsync(TaxDirection.Output, input.Contact, ct: ct));
}

/// <summary>
/// The rules of used goods on documents: a single piece is sold once and with quantity 1, a line under the margin scheme needs an item sold under it with a purchase
/// price and (<see cref="UsedModule.RequireVoucherKey"/>) a voucher. A quote or an order may be written before the purchase is complete; the invoice may not.
/// </summary>
internal sealed class UsedDocumentValidator(UsedScope scope) : IDocumentValidator
{
    private const string Lines = nameof(DocumentInput.Lines);

    private const string LineQuantity = "Lines.Quantity";

    private const string LineTax = "Lines.TaxCase";

    private const string LinePrice = "Lines.UnitPrice";

    public Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Type.Id == UsedDocuments.Voucher ? VoucherAsync(context, ct)
            : context.Type.Id == InvoicingDocuments.CreditNote ? CreditNoteAsync(context, ct)
            : UsedScope.IsSale(context.Type.Id) && context.Document.Kind == DocumentKind.Regular ? SaleAsync(context, ct)
            : Task.CompletedTask;
    }

    private async Task SaleAsync(DocumentValidationContext context, CancellationToken ct)
    {
        var lines = MarginBook.Items(context.Document).ToList();
        var pieces = await PiecesAsync(lines, ct);
        if (pieces.Count == 0 && lines.All(l => l.TaxCase != TaxCaseKeys.Margin))
        {
            return;
        }

        // what a quote or an order lacks can still be added; the invoice needs it
        var invoice = context.Type.Id == InvoicingDocuments.Invoice;
        var voucher = scope.Settings.GetBool(UsedModule.RequireVoucherKey);
        var foreign = context.Document.Currency != await scope.CurrencyAsync(ct);
        var expects = pieces.Values.Any(p => p.MarginScheme) && !foreign && !await scope.IsSmallBusinessAsync(ct);
        var seen = new HashSet<Guid>();
        foreach (var line in lines)
        {
            var piece = line.ItemId is { } id ? pieces.GetValueOrDefault(id) : null;
            if (piece is { IsUnique: true })
            {
                if (line.Quantity != 1m || !seen.Add(piece.AppId))
                {
                    context.Add(UsedError.UniqueQuantity, "used.Problem.UniqueQuantity", LineQuantity, line.Id);
                }

                if (piece.Status == UsedItemStatus.Sold)
                {
                    context.Add(UsedError.PieceSold, "used.Problem.PieceSold", Lines, line.Id);
                }
            }

            if (line.TaxCase != TaxCaseKeys.Margin)
            {
                if (expects && piece is { MarginScheme: true } && line.TaxCase != TaxCaseKeys.Export)
                {
                    context.Add(UsedError.MarginExpected, "used.Problem.MarginExpected", LineTax, line.Id, blocking: false);
                }

                continue;
            }

            if (context.Document.TaxCase == TaxCaseKeys.Export)
            {
                context.Add(UsedError.MarginExport, "used.Problem.MarginExport", LineTax, line.Id, blocking: false);
            }

            if (foreign)
            {
                context.Add(UsedError.MarginCurrency, "used.Problem.MarginCurrency", LineTax, line.Id, invoice);
            }

            if (line.Quantity < 0m)
            {
                context.Add(UsedError.MarginNegative, "used.Problem.MarginNegative", LineQuantity, line.Id, invoice);
            }

            if (piece is not { MarginScheme: true })
            {
                context.Add(UsedError.NotMarginItem, "used.Problem.NotMarginItem", LineTax, line.Id);
                continue;
            }

            if (piece.PurchasePrice is null)
            {
                context.Add(UsedError.PurchasePriceMissing, "used.Problem.PurchasePriceMissing", Lines, line.Id, invoice);
            }

            if (voucher && piece.VoucherAppId is null)
            {
                context.Add(UsedError.VoucherMissing, "used.Problem.VoucherMissing", Lines, line.Id, invoice);
            }
        }
    }

    /// <summary>A single piece comes back whole or not at all: a lower price needs a new invoice.</summary>
    private async Task CreditNoteAsync(DocumentValidationContext context, CancellationToken ct)
    {
        var lines = MarginBook.Items(context.Document).Where(l => l.Quantity % 1m != 0m).ToList();
        if (context.Document.Kind == DocumentKind.Cancellation || lines.Count == 0)
        {
            return;
        }

        var pieces = await PiecesAsync(lines, ct);
        foreach (var line in lines.Where(l => l.ItemId is { } id && pieces.GetValueOrDefault(id) is { IsUnique: true }))
        {
            context.Add(UsedError.PartOfPiece, "used.Problem.PartOfPiece", LineQuantity, line.Id);
        }
    }

    private async Task VoucherAsync(DocumentValidationContext context, CancellationToken ct)
    {
        var document = context.Document;
        if (document.Currency != await scope.CurrencyAsync(ct))
        {
            context.Add("used_voucher_currency", "used.Problem.VoucherCurrency", nameof(DocumentInput.Currency));
        }

        var lines = MarginBook.Items(document).ToList();
        var pieces = await PiecesAsync(lines, ct);
        var goods = (await scope.Items.FindManyAsync([.. lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct()], ct))
            .Where(i => i.Kind == ItemKind.Goods).Select(i => i.AppId).ToHashSet();
        PricesOf(context, lines, pieces, goods);
        var seen = new HashSet<Guid>();
        foreach (var line in lines)
        {
            if (line.TaxCase is not (null or TaxCaseKeys.InputNone))
            {
                context.Add("used_voucher_tax", "used.Problem.VoucherTax", LineTax, line.Id);
            }

            if (line.Quantity <= 0m)
            {
                context.Add("used_voucher_quantity", "used.Problem.VoucherQuantity", LineQuantity, line.Id);
            }

            if (line.ItemId is not { } id || !goods.Contains(id))
            {
                context.Add("used_voucher_without_item", "used.Problem.VoucherWithoutItem", Lines, line.Id, blocking: false);
                continue;
            }

            if (pieces.GetValueOrDefault(id) is not { IsUnique: true } piece)
            {
                continue;
            }

            if (line.Quantity != 1m || !seen.Add(id))
            {
                context.Add(UsedError.UniqueQuantity, "used.Problem.UniqueQuantity", LineQuantity, line.Id);
            }

            if (piece is { Status: UsedItemStatus.Available, VoucherAppId: not null })
            {
                context.Add(UsedError.PieceInStock, "used.Problem.PieceInStock", Lines, line.Id, args: piece.VoucherNumber ?? string.Empty);
            }
        }
    }

    /// <summary>What one piece of each item cost: an amount the item takes, and for several of a kind under the margin scheme the one it has already.</summary>
    private static void PricesOf(DocumentValidationContext context, List<DocumentLineDto> lines, Dictionary<Guid, UsedItem> pieces, HashSet<Guid> goods)
    {
        foreach (var (item, bought) in VoucherHandler.Items(context.Document).Where(p => goods.Contains(p.Key)))
        {
            var line = lines.First(l => l.ItemId == item).Id;
            if (bought.Price is < 0m or > UsedItemService.MaxPrice)
            {
                context.Add(UsedError.VoucherPrice, "used.Problem.VoucherPrice", LinePrice, line);
            }
            else if (VoucherHandler.IsOtherPrice(pieces.GetValueOrDefault(item), bought))
            {
                context.Add(UsedError.OtherPrice, "used.Problem.OtherPrice", LinePrice, line);
            }
            else if (bought.Price == 0m)
            {
                context.Add(UsedError.VoucherWithoutPrice, "used.Problem.VoucherWithoutPrice", LinePrice, line, blocking: false);
            }
        }
    }

    private async Task<Dictionary<Guid, UsedItem>> PiecesAsync(IEnumerable<DocumentLineDto> lines, CancellationToken ct)
    {
        var ids = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        return ids.Count == 0 ? [] : await scope.Db.UsedItem.AsNoTracking().Where(i => ids.Contains(i.AppId)).ToDictionaryAsync(i => i.AppId, ct);
    }
}

/// <summary>
/// What a new purchase voucher starts with: a private seller and the declaration of the settings. The standard text follows the language of the seller
/// (<see cref="DocumentFieldDefinition.TextKey"/>).
/// </summary>
public sealed class VoucherDefaults(IModuleSettings<UsedModule> settings, IBizHost host)
{
    /// <summary>The defaults, in the prices a private person names.</summary>
    public DocumentDefaults Voucher => new(PriceMode.Gross, null, null, null)
    {
        Fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [UsedDocuments.SellerIsPrivate] = JsonSerializer.SerializeToElement(true),
            [UsedDocuments.Declaration] = JsonSerializer.SerializeToElement(settings.Get(UsedModule.VoucherTextKey) is { Length: > 0 } text ? text : Text.In(host.Actor.Language, UsedModule.DeclarationText)),
        },
    };
}

/// <summary>Writes a purchase voucher for pieces in one step: the seller, the day and what each piece cost.</summary>
public sealed class VoucherDrafts(IDocuments documents, IDocumentEditor editor, VoucherDefaults defaults)
{
    /// <summary>A draft over one piece of each item. A price that is null is that of the item (its purchase price), for a person to check.</summary>
    /// <exception cref="Contracts.BizException">What the documents refuse: <c>forbidden</c>, <c>not_found</c>, a problem of a line.</exception>
    public async Task<DocumentDto> CreateAsync(Guid seller, DateOnly? date, IReadOnlyList<(Guid Item, decimal? Price)> bought, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bought);
        var input = await editor.PrepareAsync(UsedDocuments.Voucher, new PrepareInput(seller), defaults.Voucher, ct);
        input = input with { DocumentDate = date ?? input.DocumentDate };
        var lines = new List<DocumentLineInput>();
        foreach (var (item, price) in bought)
        {
            var line = await editor.ResolveLineAsync(UsedDocuments.Voucher, input, item, 1m, ct: ct);
            lines.Add(price is { } paid ? line with { UnitPrice = paid } : line);
        }

        return await documents.CreateAsync(UsedDocuments.Voucher, input with { Lines = lines }, ct);
    }
}

/// <summary>
/// The paper of a purchase voucher: the numbers of the items, what was paid, what the seller declares, and the place to sign. The seller states no tax, so nothing is net or
/// gross, and input tax is a matter of the books.
/// </summary>
internal sealed class VoucherPaper : IPrintCustomizer
{
    public string TypeId => UsedDocuments.Voucher;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        var language = BizLanguages.Normalize(document.Language);
        var declaration = document.Fields.TryGetValue(UsedDocuments.Declaration, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return print with
        {
            ShowItemNumbers = true,
            PricesGross = false,
            Totals = print.Totals with { TaxLines = [], HasUnstatedTax = true },
            ClosingText = string.Join("\n\n", new[] { print.ClosingText, declaration }.Where(t => !string.IsNullOrWhiteSpace(t))),
            SignatureTitle = Text.In(language, "used.Paper.Paid"),
            SignatureFields = [Text.In(language, "used.Paper.Date"), Text.In(language, "used.Paper.Seller")],
        };
    }
}
