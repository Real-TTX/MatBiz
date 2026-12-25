using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Stock;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>
/// The numbers at a line that moves goods (K-13): a goods receipt names new ones, a delivery note chooses from the stock, a booking by hand may name them. A draft may be
/// incomplete, issuing is refused until every piece has its number. An invoice prints the numbers of the delivery note it was made from, as long as they fit its quantity.
/// </summary>
internal sealed class TrackingLineExtension(TrackingScope scope, AssignmentService assignments) : ILineExtension
{
    /// <summary>The scope of a booking by hand in the module stock.</summary>
    public const string BookingScope = "stock.movement";

    /// <summary>The empty rows of batches of a new line, and those below the last one that is filled.</summary>
    private const int MinRows = 3;

    private const int SpareRows = 1;

    /// <summary>The numbers in stock the hint of a delivery note names.</summary>
    private const int NamedInHint = 5;

    private static readonly string[] Printing = [InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote];

    public string Id => TrackingNames.Numbers;

    public bool AppliesTo(LineScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.MovesGoods || scope.DocumentType == BookingScope || Printing.Contains(scope.DocumentType);
    }

    // ------------------------------------------------------------------------------------------------------------- the form

    public async Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (Printing.Contains(line.DocumentType) || line.ItemId is not { } item || await scope.SetupAsync(item, ct) is not { Mode: not TrackingMode.None } setup)
        {
            return [];
        }

        var numbers = Of(data, item);
        var comesIn = ComesIn(line);
        return setup.Mode == TrackingMode.Serial ? [await SerialFieldAsync(line, item, numbers, comesIn, ct)] : await BatchFieldsAsync(line, item, setup, numbers, comesIn, ct);
    }

    private async Task<LineFieldDto> SerialFieldAsync(LineContext line, Guid item, TrackingNumbers numbers, bool? comesIn, CancellationToken ct)
    {
        var hint = T("tracking.Line.Serials.Hint");
        if (comesIn == false)
        {
            var there = await assignments.ProposeAsync(item, null, NamedInHint + 1, ct);
            hint = there.Serials.Count == 0
                ? T("tracking.Line.Serials.None")
                : T("tracking.Line.Serials.There", string.Join(", ", there.Serials.Take(NamedInHint)) + (there.Serials.Count > NamedInHint ? " \u2026" : string.Empty));
        }

        return new LineFieldDto(
            TrackingNumbers.SerialsKey, T("tracking.Line.Serials"), LineFieldType.Lines, numbers.Serials.Count == 0 ? null : string.Join('\n', numbers.Serials), [], line.DocumentType != BookingScope)
        {
            Hint = hint,
            Wide = true,
        };
    }

    private async Task<IReadOnlyList<LineFieldDto>> BatchFieldsAsync(LineContext line, Guid item, ItemTracking setup, TrackingNumbers numbers, bool? comesIn, CancellationToken ct)
    {
        var rows = numbers.Batches;
        IReadOnlyList<LineFieldOptionDto> options = [];
        if (comesIn == false)
        {
            var today = await scope.TodayAsync(ct);
            var stock = (await assignments.StockAsync(item, null, ct)).OrderBy(b => b.BestBefore ?? DateOnly.MaxValue).ThenBy(b => b.Number, StringComparer.Ordinal).ToList();
            options =
            [
                .. stock.Where(b => !b.IsBlocked && !(scope.BlockExpired && TrackingRules.IsExpired(b.BestBefore, today))).Select(b => new LineFieldOptionDto(b.Number, Label(b))),
                .. rows.Select(r => r.Number).OfType<string>().Distinct(StringComparer.Ordinal).Where(n => !stock.Exists(b => b.Number == n && !b.IsBlocked && !(scope.BlockExpired && TrackingRules.IsExpired(b.BestBefore, today))))
                    .Select(n => new LineFieldOptionDto(n, n)),
            ];

            // nothing chosen yet: what expires first stands there, saved with the line
            if (rows.Count == 0 && line.Quantity != 0m)
            {
                var parts = (await assignments.ProposeAsync(item, null, line.Quantity, ct)).Batches;
                rows = parts is [var only] && only.Quantity == StockRules.Round(Math.Abs(line.Quantity))
                    ? [new BatchRow(only.Number, null, null)]
                    : [.. parts.Select(p => new BatchRow(p.Number, p.Quantity, null))];
            }
        }

        var fields = new List<LineFieldDto>();
        var required = line.DocumentType != BookingScope;
        var count = Math.Min(TrackingNumbers.MaxRows, Math.Max(MinRows, rows.Count + SpareRows));
        for (var row = 0; row < count; row++)
        {
            var no = (row + 1).ToString(CultureInfo.InvariantCulture);
            var typed = row < rows.Count ? rows[row] : new BatchRow(null, null, null);
            var first = row == 0;
            fields.Add(new LineFieldDto(
                TrackingNumbers.BatchKey + no, first ? T("tracking.Line.Batch") : T("tracking.Line.Batch.More", no), comesIn == false ? LineFieldType.Select : LineFieldType.Text, typed.Number, options, first && required)
            {
                Wide = comesIn != false,
                Hint = first && comesIn == false && options.Count == 0 ? T("tracking.Line.Batch.None") : null,
            });
            fields.Add(new LineFieldDto(
                TrackingNumbers.QuantityKey + no, first ? T("tracking.Line.Quantity") : T("tracking.Line.Quantity.More", no), LineFieldType.Number,
                typed.Quantity is { } quantity ? TrackingScope.Number(quantity, scope.Actor.Language) : null, [])
            {
                Hint = first ? T("tracking.Line.Quantity.Hint") : null,
            });
            if (comesIn != false)
            {
                fields.Add(new LineFieldDto(
                    TrackingNumbers.BestBeforeKey + no, first ? T("tracking.Line.BestBefore") : T("tracking.Line.BestBefore.More", no), LineFieldType.Date,
                    typed.BestBefore?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), [], first && required && setup.BestBeforeRequired));
            }
        }

        return fields;
    }

    private string Label(BatchStock batch)
    {
        var language = scope.Actor.Language;
        return batch.BestBefore is { } day
            ? T("tracking.Line.Option", batch.Number, TrackingScope.Day(day, language), TrackingScope.Number(batch.OnHand, language))
            : T("tracking.Line.Option.NoDate", batch.Number, TrackingScope.Number(batch.OnHand, language));
    }

    // ------------------------------------------------------------------------------------------------------------- the check

    public async Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (Printing.Contains(line.DocumentType))
        {
            return LineExtensionResult.Ok(data);
        }

        if (line.ItemId is not { } item || await scope.SetupAsync(item, ct) is not { Mode: not TrackingMode.None } setup)
        {
            return LineExtensionResult.Ok(null);
        }

        var numbers = Of(data, item);
        var kept = numbers.Write(item, setup.Mode);
        if (stage == LineStage.Draft || line.Quantity == 0m)
        {
            return LineExtensionResult.Ok(kept);
        }

        var isBooking = line.DocumentType == BookingScope;
        if (isBooking && kept is null)
        {
            // the stock books without: the movement waits under "Offene Zuordnungen"
            return LineExtensionResult.Ok(null);
        }

        await scope.FreshAsync(item, ct);
        var (key, error) = setup.Mode == TrackingMode.Serial
            ? (TrackingNumbers.SerialsKey, await SerialErrorAsync(line, item, numbers, ct))
            : await BatchErrorAsync(line, item, setup, numbers, isBooking, ct);
        return error is null ? LineExtensionResult.Ok(kept) : new LineExtensionResult(null, new Dictionary<string, LineFieldError>(StringComparer.Ordinal) { [key] = error });
    }

    private async Task<LineFieldError?> SerialErrorAsync(LineContext line, Guid item, TrackingNumbers numbers, CancellationToken ct)
    {
        if (TrackingRules.CheckSerials(line.Quantity, numbers.Serials) is [var problem, ..])
        {
            return OfProblem(problem);
        }

        var named = numbers.Serials;
        var there = await scope.Db.Serial.AsNoTracking().Where(s => s.ItemAppId == item && s.Status == SerialStatus.InStock && named.Contains(s.Number)).Select(s => s.Number).ToListAsync(ct);
        return ComesIn(line) == true
            ? there is [var known, ..] ? Error("tracking_already_in_stock", "tracking.Error.AlreadyInStock", known) : null
            : named.FirstOrDefault(n => !there.Contains(n, StringComparer.Ordinal)) is { } missing ? Error("tracking_not_in_stock", "tracking.Error.SerialNotInStock", missing) : null;
    }

    private async Task<(string Key, LineFieldError? Error)> BatchErrorAsync(LineContext line, Guid item, ItemTracking setup, TrackingNumbers numbers, bool isBooking, CancellationToken ct)
    {
        var parts = numbers.Parts(line.Quantity);
        if (TrackingRules.CheckBatches(line.Quantity, parts) is [var problem, ..])
        {
            return (problem.Kind is TrackingProblemKind.NoNumber ? TrackingNumbers.BatchKey + "1" : TrackingNumbers.QuantityKey + "1", OfProblem(problem));
        }

        var named = parts.Select(p => p.Number).Distinct(StringComparer.Ordinal).ToList();
        var batches = await scope.Db.Batch.AsNoTracking().Where(b => b.ItemAppId == item && named.Contains(b.Number)).ToDictionaryAsync(b => b.Number, StringComparer.Ordinal, ct);
        var language = scope.Actor.Language;
        if (ComesIn(line) == true)
        {
            for (var row = 0; row < parts.Count; row++)
            {
                var part = parts[row];
                var key = TrackingNumbers.BestBeforeKey + (row + 1).ToString(CultureInfo.InvariantCulture);
                var known = batches.GetValueOrDefault(part.Number)?.BestBefore;
                if (setup.BestBeforeRequired && (known ?? parts.Where(p => p.Number == part.Number).Select(p => p.BestBefore).FirstOrDefault(d => d is not null)) is null)
                {
                    return (key, Error("tracking_best_before", "tracking.Error.BestBefore", part.Number));
                }

                if (known is { } day && part.BestBefore is { } typed && day != typed)
                {
                    return (key, Error("tracking_best_before_other", "tracking.Error.BestBeforeOther", part.Number, TrackingScope.Day(day, language)));
                }
            }

            return (string.Empty, null);
        }

        var today = await scope.TodayAsync(ct);
        var stock = (await assignments.StockAsync(item, null, ct)).ToDictionary(b => b.Number, StringComparer.Ordinal);
        for (var row = 0; row < parts.Count; row++)
        {
            var part = parts[row];
            var key = TrackingNumbers.BatchKey + (row + 1).ToString(CultureInfo.InvariantCulture);
            if (!batches.TryGetValue(part.Number, out var batch))
            {
                return (key, Error("tracking_not_in_stock", "tracking.Error.BatchUnknown", part.Number));
            }

            // a booking by hand may take out what may not be sold: that is how it leaves
            if (batch.IsBlocked && !isBooking)
            {
                return (key, Error("tracking_batch_blocked", "tracking.Error.BatchBlocked", part.Number, batch.BlockReason ?? string.Empty));
            }

            if (!isBooking && scope.BlockExpired && TrackingRules.IsExpired(batch.BestBefore, today))
            {
                return (key, Error("tracking_batch_expired", "tracking.Error.BatchExpired", part.Number, TrackingScope.Day(batch.BestBefore!.Value, language)));
            }

            var there = stock.GetValueOrDefault(part.Number)?.OnHand ?? 0m;
            if (there < parts.Where(p => p.Number == part.Number).Sum(p => p.Quantity))
            {
                return (key, Error("tracking_not_in_stock", "tracking.Error.BatchShort", part.Number, TrackingScope.Number(there, language)));
            }
        }

        return (string.Empty, null);
    }

    private LineFieldError OfProblem(TrackingProblem problem) => problem.Kind switch
    {
        TrackingProblemKind.Missing => Error("tracking_incomplete", "tracking.Error.Missing", TrackingScope.Number(problem.Quantity, scope.Actor.Language)),
        TrackingProblemKind.TooMany => Error("tracking_incomplete", "tracking.Error.TooManyBy", TrackingScope.Number(problem.Quantity, scope.Actor.Language)),
        TrackingProblemKind.Twice => Error("tracking_duplicate", "tracking.Error.Twice", problem.Number ?? string.Empty),
        TrackingProblemKind.NotWhole => Error("tracking_incomplete", "tracking.Error.NotWhole"),
        TrackingProblemKind.NoQuantity => Error("tracking_incomplete", "tracking.Error.NoQuantity", problem.Number ?? string.Empty),
        _ => Error("tracking_incomplete", "tracking.Error.NumberMissing"),
    };

    private static LineFieldError Error(string code, string key, params string[] args) => new(key, args) { Code = code };

    // ------------------------------------------------------------------------------------------------------------- the paper

    /// <summary>"SN: \u2026" or "Charge \u2026 \u00b7 MHD \u2026" in the language of the paper; nothing when the numbers do not fit the quantity of the line (a part of a delivery note was invoiced).</summary>
    public async Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.ItemId is not { } item || data is null)
        {
            return null;
        }

        var numbers = Of(data, item);
        var language = line.Language ?? scope.Actor.Language;
        if (numbers.Serials.Count > 0)
        {
            return TrackingRules.CheckSerials(line.Quantity, numbers.Serials).Count == 0 ? Text.In(language, "tracking.Print.Serials", string.Join(", ", numbers.Serials)) : null;
        }

        var parts = TrackingRules.Merge(numbers.Parts(line.Quantity));
        if (parts.Count == 0 || TrackingRules.CheckBatches(line.Quantity, parts).Count > 0)
        {
            return null;
        }

        var named = parts.Select(p => p.Number).ToList();
        var dates = await scope.Db.Batch.AsNoTracking().Where(b => b.ItemAppId == item && named.Contains(b.Number)).ToDictionaryAsync(b => b.Number, b => b.BestBefore, StringComparer.Ordinal, ct);
        return string.Join("; ", parts.Select(p =>
        {
            var text = (dates.GetValueOrDefault(p.Number) ?? p.BestBefore) is { } day
                ? Text.In(language, "tracking.Print.Batch", p.Number, TrackingScope.Day(day, language))
                : Text.In(language, "tracking.Print.Batch.NoDate", p.Number);
            return parts.Count == 1 ? text : text + " (" + TrackingScope.Number(p.Quantity, language) + ")";
        }));
    }

    /// <summary>A duplicate is another delivery: it names numbers of its own.</summary>
    public JsonElement? ForCopy(JsonElement data) => null;

    /// <summary>The numbers of a line; none when they were typed for another item.</summary>
    internal static TrackingNumbers Of(JsonElement? data, Guid item) => TrackingNumbers.Read(data) is var numbers && (numbers.Item is null || numbers.Item == item) ? numbers : TrackingNumbers.None;

    /// <summary>Whether the goods of the line come in; null while nobody knows (a booking by hand without a quantity).</summary>
    private bool? ComesIn(LineContext line) => line.DocumentType == BookingScope
        ? line.Quantity == 0m ? null : line.Quantity > 0m
        : (scope.Types.Find(line.DocumentType)?.Definition.Direction == TaxDirection.Input) == (line.Quantity >= 0m);

    private string T(string key, params object[] args) => Text.In(scope.Actor.Language, key, args);
}

/// <summary>What only shows with every line of a document that moves goods: a serial number on two lines, a batch that does not reach for all of them, one whose date is over.</summary>
internal sealed class TrackingDocumentValidator(TrackingScope scope, AssignmentService assignments) : IDocumentValidator
{
    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Type.MovesGoods)
        {
            return;
        }

        var lines = context.Document.Lines.Where(l => l.ItemId is not null && l.Extensions.ContainsKey(TrackingNames.Numbers))
            .Select(l => (l.Id, Item: l.ItemId!.Value, l.Quantity, Numbers: TrackingLineExtension.Of(l.Extensions[TrackingNames.Numbers], l.ItemId!.Value))).Where(l => !l.Numbers.IsEmpty).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        var field = LineExtensionsResult.Prefix + TrackingNames.Numbers + ".";
        var language = scope.Actor.Language;
        var today = await scope.TodayAsync(ct);
        foreach (var item in lines.GroupBy(l => l.Item))
        {
            // what comes back on the same delivery note may be what goes out again: each way counts alone
            foreach (var way in item.GroupBy(l => Math.Sign(l.Quantity)))
            {
                foreach (var twice in way.SelectMany(l => l.Numbers.Serials.Distinct(StringComparer.Ordinal).Select(n => (l.Id, Number: n))).GroupBy(n => n.Number, StringComparer.Ordinal).Where(g => g.Count() > 1))
                {
                    context.Add("tracking_duplicate", "tracking.Error.OnTwoLines", field + TrackingNumbers.SerialsKey, twice.Last().Id, true, twice.Key);
                }

                if ((context.Type.Direction == TaxDirection.Input) == (way.Key >= 0))
                {
                    continue;
                }

                var parts = way.SelectMany(l => l.Numbers.Parts(l.Quantity).Where(p => p.Number.Length > 0).Select(p => (l.Id, p.Number, p.Quantity))).GroupBy(p => p.Number, StringComparer.Ordinal).ToList();
                if (parts.Count == 0)
                {
                    continue;
                }

                var stock = (await assignments.StockAsync(item.Key, null, ct)).ToDictionary(b => b.Number, StringComparer.Ordinal);
                foreach (var batch in parts)
                {
                    var known = stock.GetValueOrDefault(batch.Key);
                    if (batch.Select(p => p.Id).Distinct().Count() > 1 && batch.Sum(p => p.Quantity) > (known?.OnHand ?? 0m))
                    {
                        context.Add("tracking_not_in_stock", "tracking.Error.BatchShort", field + TrackingNumbers.BatchKey + "1", batch.Last().Id, true, batch.Key, TrackingScope.Number(known?.OnHand ?? 0m, language));
                    }

                    if (known is not null && !scope.BlockExpired && TrackingRules.IsExpired(known.BestBefore, today))
                    {
                        context.Add("tracking_batch_expired", "tracking.Error.BatchExpired", field + TrackingNumbers.BatchKey + "1", batch.First().Id, false, batch.Key, TrackingScope.Day(known.BestBefore!.Value, language));
                    }
                }
            }
        }
    }
}
