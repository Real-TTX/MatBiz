using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tracking;
using MatBiz.Contracts.Used;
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
internal sealed class TrackingLineExtension(TrackingScope scope, AssignmentService assignments, LineClaims claims) : ILineExtension
{
    /// <summary>The scope of a booking by hand in the module stock.</summary>
    public const string BookingScope = "stock.movement";

    /// <summary>The rows of batches of a new line; goods that come in have as many empty ones below the last that is filled.</summary>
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
        if (Printing.Contains(line.DocumentType) || line.ItemId is not { } item || await scope.TrackedAsync(item, ct) is not { } setup)
        {
            return [];
        }

        var numbers = Of(data, item);
        var comesIn = ComesIn(line);
        var taken = comesIn != false ? Taken.Nothing : line.DocumentType == BookingScope ? await claims.ForBookingAsync(item, ct) : await claims.ForAsync(item, line.DocumentId, ct);
        return setup.Mode == TrackingMode.Serial ? [await SerialFieldAsync(line, item, numbers, comesIn, taken, ct)] : await BatchFieldsAsync(line, item, setup, numbers, comesIn, taken, ct);
    }

    private async Task<LineFieldDto> SerialFieldAsync(LineContext line, Guid item, TrackingNumbers numbers, bool? comesIn, Taken taken, CancellationToken ct)
    {
        var hint = T("tracking.Line.Serials.Hint");
        if (comesIn == false)
        {
            var there = await assignments.ProposeAsync(item, line.LocationId, NamedInHint + 1, line.DocumentType == BookingScope ? Taken.Nothing : taken, ct);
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

    private async Task<IReadOnlyList<LineFieldDto>> BatchFieldsAsync(LineContext line, Guid item, ItemTracking setup, TrackingNumbers numbers, bool? comesIn, Taken taken, CancellationToken ct)
    {
        var rows = numbers.Batches;
        var isBooking = line.DocumentType == BookingScope;
        IReadOnlyList<LineFieldOptionDto> options = [];
        if (comesIn == false)
        {
            var today = await scope.TodayAsync(ct);

            // by hand everything that lies there may be booked out, also what may not be sold: that is how it leaves
            var stock = (await assignments.StockAsync(item, line.LocationId, isBooking ? Taken.Nothing : taken, ct))
                .Where(b => isBooking || (!b.IsBlocked && !(scope.BlockExpired && TrackingRules.IsExpired(b.BestBefore, today))))
                .OrderBy(b => b.BestBefore ?? DateOnly.MaxValue).ThenBy(b => b.Number, StringComparer.Ordinal).ToList();
            options =
            [
                .. stock.Select(b => new LineFieldOptionDto(b.Number, Label(b))),
                .. rows.Select(r => r.Number).OfType<string>().Distinct(StringComparer.Ordinal).Where(n => !stock.Exists(b => b.Number == n)).Select(n => new LineFieldOptionDto(n, n)),
            ];

            // nothing chosen yet: what expires first stands there, saved with the line
            if (rows.Count == 0 && line.Quantity != 0m)
            {
                var parts = (await assignments.ProposeAsync(item, line.LocationId, line.Quantity, taken, ct)).Batches;
                rows = parts is [var only] && only.Quantity == StockRules.Round(Math.Abs(line.Quantity))
                    ? [new BatchRow(only.Number, null, null)]
                    : [.. parts.Select(p => new BatchRow(p.Number, p.Quantity, null))];
            }
        }

        var fields = new List<LineFieldDto>();
        var required = !isBooking;

        // as many as were typed into: a row that was left empty before them counts too
        var count = Math.Min(TrackingNumbers.MaxRows, Math.Max(Math.Max(MinRows, rows.Count + (comesIn == false ? SpareRows : MinRows)), rows.Select(r => r.Row).DefaultIfEmpty().Max()));
        for (var row = 0; row < count; row++)
        {
            var no = (row + 1).ToString(CultureInfo.InvariantCulture);
            var typed = row < rows.Count ? rows[row] : new BatchRow(null, null, null);
            var first = row == 0;
            fields.Add(new LineFieldDto(
                TrackingNumbers.BatchKey + no, first ? T("tracking.Line.Batch") : T("tracking.Line.Batch.More", no), comesIn == false ? LineFieldType.Select : LineFieldType.Text, typed.Number, options, first && required)
            {
                Wide = comesIn != false,
                Hint = first && comesIn == false && options.Count == 0 ? T("tracking.Line.Batch.None")
                    : row == count - 1 && count < TrackingNumbers.MaxRows && required && comesIn != false ? T("tracking.Line.Batch.Further") : null,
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
        if (stage == LineStage.Draft || line.Quantity == 0m || await scope.TrackedAsync(item, ct) is null)
        {
            return LineExtensionResult.Ok(kept);
        }

        if (numbers.UnreadableOf(setup.Mode) is { } unreadable)
        {
            return Refused(unreadable, Error("tracking_number", "tracking.Error.Unreadable"));
        }

        var isBooking = line.DocumentType == BookingScope;
        if (isBooking && kept is null)
        {
            // no number will ever fit a part of a piece
            if (setup.Mode == TrackingMode.Serial && decimal.Truncate(line.Quantity) != line.Quantity)
            {
                return Refused(TrackingNumbers.SerialsKey, OfProblem(new TrackingProblem(TrackingProblemKind.NotWhole), TrackingMode.Serial));
            }

            // the stock books without: the movement waits under "Offene Zuordnungen"
            return LineExtensionResult.Ok(null);
        }

        await scope.FreshAsync(item, ct);
        var (key, error) = setup.Mode == TrackingMode.Serial
            ? (TrackingNumbers.SerialsKey, await SerialErrorAsync(line, item, numbers, ct))
            : await BatchErrorAsync(line, item, setup, numbers, isBooking, ct);
        return error is null ? LineExtensionResult.Ok(setup.Mode == TrackingMode.Batch ? numbers.Settled(line.Quantity).Write(item, setup.Mode) : kept) : Refused(key, error);

        static LineExtensionResult Refused(string key, LineFieldError error) => new(null, new Dictionary<string, LineFieldError>(StringComparer.Ordinal) { [key] = error });
    }

    private async Task<LineFieldError?> SerialErrorAsync(LineContext line, Guid item, TrackingNumbers numbers, CancellationToken ct)
    {
        if (TrackingRules.CheckSerials(line.Quantity, numbers.Serials) is [var problem, ..])
        {
            return OfProblem(problem, TrackingMode.Serial);
        }

        var named = numbers.Serials;
        var there = await scope.Db.Serial.AsNoTracking().Where(s => s.ItemAppId == item && s.Status == SerialStatus.InStock && named.Contains(s.Number))
            .ToDictionaryAsync(s => s.Number, s => s.LocationAppId, StringComparer.Ordinal, ct);
        if (ComesIn(line) == true)
        {
            return named.FirstOrDefault(there.ContainsKey) is { } known ? Error("tracking_already_in_stock", "tracking.Error.AlreadyInStock", known) : null;
        }

        if (line.DocumentType == BookingScope)
        {
            if (named.FirstOrDefault(n => !there.ContainsKey(n)) is { } gone)
            {
                return Error("tracking_not_in_stock", "tracking.Error.SerialNotInStock", gone);
            }

            return await ElsewhereAsync();
        }

        var taken = await claims.ForAsync(item, line.DocumentId, ct);
        if (named.FirstOrDefault(n => !there.ContainsKey(n) && !taken.WithOrder.ContainsKey(n)) is { } missing)
        {
            return Error("tracking_not_in_stock", "tracking.Error.SerialNotInStock", missing);
        }

        return taken.Claims.FirstOrDefault(c => named.Contains(c.Number, StringComparer.Ordinal)) is not { } claim ? await ElsewhereAsync()
            : scope.Sees(SalesDocuments.Delivery) && claim.DocumentNumber is { } note ? Error("tracking_not_in_stock", "tracking.Error.Claimed", claim.Number, note)
            : Error("tracking_not_in_stock", "tracking.Error.Claimed.Hidden", claim.Number);

        // where the location is known already (a booking by hand, a production order), the piece has to lie there
        async Task<LineFieldError?> ElsewhereAsync() =>
            line.LocationId is { } from && named.FirstOrDefault(n => there.TryGetValue(n, out var at) && at != from) is { } elsewhere
                ? Error("tracking_not_in_stock", "tracking.Error.SerialElsewhere", elsewhere, there[elsewhere] is { } other && (await scope.PlacesAsync(ct)).TryGetValue(other, out var place) ? place : "\u2013")
                : null;
    }

    private async Task<(string Key, LineFieldError? Error)> BatchErrorAsync(LineContext line, Guid item, ItemTracking setup, TrackingNumbers numbers, bool isBooking, CancellationToken ct)
    {
        var parts = numbers.Parts(line.Quantity);
        if (TrackingRules.CheckBatches(line.Quantity, parts) is [var problem, ..])
        {
            var part = problem.Row is { } at ? numbers.Batches[at].Row : 1;
            return (Key(problem.Kind is TrackingProblemKind.NoNumber or TrackingProblemKind.TooLong ? TrackingNumbers.BatchKey : TrackingNumbers.QuantityKey, part), OfProblem(problem, TrackingMode.Batch));
        }

        var named = parts.Select(p => p.Number).Distinct(StringComparer.Ordinal).ToList();
        var batches = await scope.Db.Batch.AsNoTracking().Where(b => b.ItemAppId == item && named.Contains(b.Number)).ToDictionaryAsync(b => b.Number, StringComparer.Ordinal, ct);
        var language = scope.Actor.Language;
        if (ComesIn(line) == true)
        {
            for (var row = 0; row < parts.Count; row++)
            {
                // a new batch has the date that is typed first
                var part = parts[row];
                var key = Key(TrackingNumbers.BestBeforeKey, numbers.Batches[row].Row);
                var known = batches.GetValueOrDefault(part.Number)?.BestBefore ?? parts.Where(p => p.Number == part.Number).Select(p => p.BestBefore).FirstOrDefault(d => d is not null);
                if (setup.BestBeforeRequired && known is null)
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
        var stock = (await assignments.StockAsync(item, line.LocationId, isBooking ? Taken.Nothing : await claims.ForAsync(item, line.DocumentId, ct), ct)).ToDictionary(b => b.Number, StringComparer.Ordinal);
        for (var row = 0; row < parts.Count; row++)
        {
            var part = parts[row];
            var key = Key(TrackingNumbers.BatchKey, numbers.Batches[row].Row);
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
                if (line.LocationId is { } at)
                {
                    return (key, Error("tracking_not_in_stock", "tracking.Error.BatchNotEnough", part.Number, TrackingScope.Number(there, language), (await scope.PlacesAsync(ct)).GetValueOrDefault(at) ?? "\u2013"));
                }

                return (key, Error("tracking_not_in_stock", "tracking.Error.BatchShort", part.Number, TrackingScope.Number(there, language)));
            }
        }

        return (string.Empty, null);
    }

    private static string Key(string field, int row) => field + row.ToString(CultureInfo.InvariantCulture);

    private LineFieldError OfProblem(TrackingProblem problem, TrackingMode mode) => problem.Kind switch
    {
        TrackingProblemKind.Missing => Error("tracking_incomplete", "tracking.Error.Missing", TrackingScope.Number(problem.Quantity, scope.Actor.Language)),
        TrackingProblemKind.TooMany => Error("tracking_incomplete", "tracking.Error.TooManyBy", TrackingScope.Number(problem.Quantity, scope.Actor.Language)),
        TrackingProblemKind.Twice => Error("tracking_duplicate", "tracking.Error.Twice", problem.Number ?? string.Empty),
        TrackingProblemKind.NotWhole => Error("tracking_incomplete", "tracking.Error.NotWhole"),
        TrackingProblemKind.NoQuantity => Error("tracking_incomplete", "tracking.Error.NoQuantity", problem.Number ?? string.Empty),
        TrackingProblemKind.TooLong => Error("tracking_number", "tracking.Error.NumberLength", TrackingScope.LengthOf(mode)),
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
            // the number of a used piece stands there already (E-01)
            var said = line.Printed?.GetValueOrDefault(UsedNames.PieceExtension) is { ValueKind: JsonValueKind.Object } piece && piece.TryGetProperty(UsedNames.PieceSerial, out var serial)
                && serial.ValueKind == JsonValueKind.String ? TrackingRules.Clean(serial.GetString()) : null;
            var named = numbers.Serials.Where(n => n != said).ToList();
            return named.Count > 0 && TrackingRules.CheckSerials(line.Quantity, numbers.Serials).Count == 0 ? Text.In(language, "tracking.Print.Serials", string.Join(", ", named)) : null;
        }

        var parts = TrackingRules.Merge(numbers.Parts(line.Quantity));
        if (parts.Count == 0 || TrackingRules.CheckBatches(line.Quantity, parts).Count > 0)
        {
            return null;
        }

        var batches = parts.Select(p => p.Number).ToList();
        var dates = await scope.Db.Batch.AsNoTracking().Where(b => b.ItemAppId == item && batches.Contains(b.Number)).ToDictionaryAsync(b => b.Number, b => b.BestBefore, StringComparer.Ordinal, ct);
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

    /// <summary>The numbers of a line of a document.</summary>
    internal static TrackingNumbers Of(DocumentLineDto? line, Guid item) =>
        line is not null && line.Extensions.TryGetValue(TrackingNames.Numbers, out var data) ? Of(data, item) : TrackingNumbers.None;

    /// <summary>Whether the goods of the line come in; null while nobody knows (a booking by hand without a quantity).</summary>
    private bool? ComesIn(LineContext line) => line.DocumentType == BookingScope
        ? line.Quantity == 0m ? null : line.Quantity > 0m
        : (scope.Types.Find(line.DocumentType)?.Definition.Direction == TaxDirection.Input) == (line.Quantity >= 0m);

    private string T(string key, params object[] args) => Text.In(scope.Actor.Language, key, args);
}

/// <summary>What only shows with every line of a document that moves goods: a serial number on two lines, a batch that does not reach for all of them, one whose date is over.</summary>
internal sealed class TrackingDocumentValidator(TrackingScope scope, AssignmentService assignments, LineClaims claims) : IDocumentValidator
{
    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Type.MovesGoods)
        {
            return;
        }

        var lines = context.Document.Lines.Where(l => l.ItemId is not null && l.Extensions.ContainsKey(TrackingNames.Numbers))
            .Select(l => (l.Id, Item: l.ItemId!.Value, l.Quantity, Numbers: TrackingLineExtension.Of(l, l.ItemId!.Value))).Where(l => !l.Numbers.IsEmpty).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        var field = LineExtensionsResult.Prefix + TrackingNames.Numbers + ".";
        string BatchOf(int row) => field + TrackingNumbers.BatchKey + row.ToString(CultureInfo.InvariantCulture);
        var language = scope.Actor.Language;
        var today = await scope.TodayAsync(ct);
        foreach (var item in lines.GroupBy(l => l.Item))
        {
            if (await scope.TrackedAsync(item.Key, ct) is null)
            {
                continue;
            }

            // what comes back on the same delivery note may be what goes out again: each way counts alone
            foreach (var way in item.GroupBy(l => Math.Sign(l.Quantity)))
            {
                foreach (var twice in way.SelectMany(l => l.Numbers.Serials.Distinct(StringComparer.Ordinal).Select(n => (l.Id, Number: n))).GroupBy(n => n.Number, StringComparer.Ordinal).Where(g => g.Count() > 1))
                {
                    context.Add("tracking_duplicate", "tracking.Error.OnTwoLines", field + TrackingNumbers.SerialsKey, twice.Last().Id, true, twice.Key);
                }

                if ((context.Type.Direction == TaxDirection.Input) == (way.Key >= 0))
                {
                    // a batch has one date: within a line the line itself says so
                    var dated = way.SelectMany(l => l.Numbers.Batches.Where(b => b is { Number: not null, BestBefore: not null }).Select(b => (l.Id, b.Row, Number: b.Number!, Day: b.BestBefore!.Value)));
                    foreach (var batch in dated.GroupBy(b => b.Number, StringComparer.Ordinal))
                    {
                        var first = batch.First();
                        if (batch.FirstOrDefault(b => b.Id != first.Id && b.Day != first.Day) is { Number: not null } other)
                        {
                            context.Add(
                                "tracking_best_before_other", "tracking.Error.BestBeforeOther", field + TrackingNumbers.BestBeforeKey + other.Row.ToString(CultureInfo.InvariantCulture), other.Id, true,
                                batch.Key, TrackingScope.Day(first.Day, language));
                        }
                    }

                    continue;
                }

                var parts = way.SelectMany(l => l.Numbers.Parts(l.Quantity).Select((p, at) => (l.Id, p.Number, p.Quantity, l.Numbers.Batches[at].Row))).Where(p => p.Number.Length > 0).GroupBy(p => p.Number, StringComparer.Ordinal).ToList();
                if (parts.Count == 0)
                {
                    continue;
                }

                var stock = (await assignments.StockAsync(item.Key, null, await claims.ForAsync(item.Key, context.Document.Id, ct), ct)).ToDictionary(b => b.Number, StringComparer.Ordinal);
                foreach (var batch in parts)
                {
                    var known = stock.GetValueOrDefault(batch.Key);
                    if (batch.Select(p => p.Id).Distinct().Count() > 1 && batch.Sum(p => p.Quantity) > (known?.OnHand ?? 0m))
                    {
                        context.Add("tracking_not_in_stock", "tracking.Error.BatchShort", BatchOf(batch.Last().Row), batch.Last().Id, true, batch.Key, TrackingScope.Number(known?.OnHand ?? 0m, language));
                    }

                    if (known is not null && !scope.BlockExpired && TrackingRules.IsExpired(known.BestBefore, today))
                    {
                        context.Add("tracking_batch_expired", "tracking.Error.BatchExpired", BatchOf(batch.First().Row), batch.First().Id, false, batch.Key, TrackingScope.Day(known.BestBefore!.Value, language));
                    }
                }
            }
        }
    }
}
