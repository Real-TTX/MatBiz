using MatBiz.Contracts;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking.Pages.Batches;

/// <summary>A batch to change (<c>/tracking/Batches/Edit?id=</c>) or to make before its goods come (<c>?item=</c> chooses the item).</summary>
[RequireRight(TrackingRights.Write)]
public sealed class EditModel(BatchService batches, IBizHost host) : TrackingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id of a new batch: the form sent twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Number { get; set; }

    [BindProperty]
    public DateOnly? BestBefore { get; set; }

    [BindProperty]
    public DateOnly? ProducedOn { get; set; }

    [BindProperty]
    public string? SupplierBatch { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>The batch as it is stored; null for a new one.</summary>
    public BatchDto? Stored { get; private set; }

    /// <summary>The items a new one can be of.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync([FromQuery(Name = "item")] Guid? item, CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } b)
        {
            (Revision, Number, BestBefore, ProducedOn, SupplierBatch, Note) = (b.Revision, b.Number, b.BestBefore, b.ProducedOn, b.SupplierBatch, b.Note);
        }
        else
        {
            (Key, ItemId) = (Guid.CreateVersion7(), item);
        }

        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var input = new BatchInput
            {
                Id = Id is null && Key != Guid.Empty ? Key : null, ItemId = ItemId, Number = Number, BestBefore = BestBefore, ProducedOn = ProducedOn, SupplierBatch = SupplierBatch, Note = Note, Revision = Revision,
            };
            try
            {
                var saved = await batches.SaveAsync(input, Id, ct);
                Flash(Text.T("tracking.Flash.Saved"));
                return Redirect(TrackingView.Batch(saved.Id));
            }
            catch (BizException ex) when (ex.Code == "duplicate_id")
            {
                return Redirect(TrackingView.Batch(Key));
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("tracking.Error.Conflict"));
                return await LoadAsync(ct) ? Page() : NotFound();
            }
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Stored = await batches.GetAsync(id, ct);
            return Stored is not null;
        }

        Items = [.. (await batches.ItemsAsync(ct)).Select(i => new Choice(i.AppId.ToString("D"), i.Number + " \u00b7 " + i.Name))];
        return true;
    }
}
