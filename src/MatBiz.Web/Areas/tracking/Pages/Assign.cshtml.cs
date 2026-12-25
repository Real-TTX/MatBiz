using System.Globalization;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages;

/// <summary>Names the numbers of a movement that waits (<c>/tracking/Assign?id=</c>). Fewer than its quantity are fine: the rest waits on.</summary>
[RequireRight(TrackingRights.Write)]
public sealed class AssignModel(AssignmentService assignments, BatchService batches, IRecordLinks links, IBizHost host) : TrackingPage(host)
{
    /// <summary>The rows of batches the form begins with.</summary>
    private const int Rows = 3;

    /// <summary>The numbers in stock the hint names.</summary>
    private const int Named = 5;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The serial numbers, one in each line.</summary>
    [BindProperty]
    public string? Serials { get; set; }

    [BindProperty]
    public List<BatchRowForm> Batches { get; set; } = [];

    public OpenAssignmentDto Movement { get; private set; } = null!;

    /// <summary>What lies at the location, for a movement that takes out.</summary>
    public IReadOnlyList<Choice> Stock { get; private set; } = [];

    /// <summary>What to do with the field of the serial numbers.</summary>
    public string SerialHint { get; private set; } = string.Empty;

    public IRecordLinks Links => links;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(first: true, ct);

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await assignments.FindOpenAsync(Id, ct) is not { } movement)
        {
            return Redirect(TrackingModule.OpenPage);
        }

        // a row without a quantity takes what the others leave
        var rest = Math.Abs(movement.Quantity);
        var parts = new List<AssignmentPart>();
        var typed = Batches.Select((b, i) => (Row: b, Index: i, Quantity: Read(b.Quantity, i))).Where(b => !string.IsNullOrWhiteSpace(b.Row.Number) || b.Quantity is not null).ToList();
        rest -= typed.Sum(t => t.Quantity ?? 0m);
        foreach (var (row, _, quantity) in typed)
        {
            parts.Add(new AssignmentPart(row.Number ?? string.Empty, quantity ?? Math.Max(0m, rest), row.BestBefore));
            rest = quantity is null ? 0m : rest;
        }

        if (!ModelState.IsValid)
        {
            return await ShowAsync(first: false, ct);
        }

        return await RunAsync(
            async () =>
            {
                var left = await assignments.AssignAsync(Id, new AssignmentInput { Serials = TrackingRules.Lines(Serials), Batches = parts }, ct);
                Flash(left is null ? Text.T("tracking.Flash.Assigned") : Text.T("tracking.Flash.AssignedPart", TrackingView.Quantity(Math.Abs(left.Quantity), left.Unit)));
                return Redirect(left is null ? TrackingModule.OpenPage : TrackingView.Assign(Id));
            },
            () => ShowAsync(first: false, ct),
            FieldOf);

        // the service counts the rows that say something, the form all of them
        string? FieldOf(string? field)
        {
            if (field is null || !field.StartsWith(nameof(Batches), StringComparison.Ordinal))
            {
                return field;
            }

            var end = field.IndexOf("].", StringComparison.Ordinal);
            var part = end > 0 ? field[(end + 2)..] : nameof(BatchRowForm.Number);
            var at = end > 0 && int.TryParse(field[(nameof(Batches).Length + 1)..end], NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < typed.Count ? typed[index].Index : 0;
            return $"{nameof(Batches)}[{at}].{part}";
        }
    }

    private decimal? Read(string? text, int row)
    {
        var value = TrackingView.Read(text, out var valid);
        if (!valid)
        {
            AddError($"{nameof(Batches)}[{row}].Quantity", Text.T("tracking.Error.Number"));
        }

        return value;
    }

    private async Task<IActionResult> ShowAsync(bool first, CancellationToken ct)
    {
        if (await assignments.FindOpenAsync(Id, ct) is not { } movement)
        {
            return Redirect(TrackingModule.OpenPage);
        }

        Movement = movement;
        var goes = movement.Quantity < 0m;
        SerialHint = Text.T("tracking.Line.Serials.Hint");
        if (movement.Mode == TrackingMode.Serial)
        {
            var there = goes ? (await assignments.SuggestForAsync(movement, Named + 1, ct)).Serials : [];
            SerialHint = !goes ? SerialHint
                : there.Count == 0 ? Text.T("tracking.Line.Serials.None")
                : Text.T("tracking.Line.Serials.There", string.Join(", ", there.Take(Named)) + (there.Count > Named ? " \u2026" : string.Empty));
            Serials = first && movement.Wanted.Count > 0 ? string.Join('\n', movement.Wanted) : Serials;
            return Page();
        }

        if (goes)
        {
            Stock =
            [
                new Choice(string.Empty, "\u2013"),
                .. (await batches.AtAsync(movement.ItemId, movement.LocationId, ct)).Select(b => new Choice(b.Number, b.BestBefore is { } day
                    ? Text.T("tracking.Line.Option", b.Number, TrackingView.Day(day), TrackingView.Quantity(b.OnHand))
                    : Text.T("tracking.Line.Option.NoDate", b.Number, TrackingView.Quantity(b.OnHand)))),
            ];
        }

        if (first && goes)
        {
            var proposed = (await assignments.SuggestForAsync(movement, ct: ct)).Batches;
            Batches = [.. proposed.Select(p => new BatchRowForm { Number = p.Number, Quantity = TrackingView.Field(p.Quantity) })];
        }
        else if (first)
        {
            Batches = [.. movement.Wanted.Select(n => new BatchRowForm { Number = n })];
        }

        while (Batches.Count < Rows || (first && !string.IsNullOrEmpty(Batches[^1].Number)))
        {
            Batches.Add(new BatchRowForm());
        }

        return Page();
    }
}
